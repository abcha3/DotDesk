using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Microsoft.Data.Sqlite;

namespace DotDesk;

// SQLite only sees opaque row IDs and DPAPI ciphertext. The encrypted index
// binds each logical record (including the image references) to its content.
internal sealed class Snapshot {
    internal readonly Dictionary<string,byte[]> Parts=new();
    internal readonly Dictionary<string,string> Images=new();
    static readonly ConditionalWeakTable<string,string> imageIds=new();
    static readonly JsonSerializerOptions partitioned=Options();
    static JsonSerializerOptions Options(){
        var resolver=new DefaultJsonTypeInfoResolver();
        resolver.Modifiers.Add(info=>{
            foreach(var p in info.Properties){
                if(info.Type==typeof(DotBook)&&p.Name is "Drafts" or "Lines" or "Requests" or "Posts" ||
                   info.Type==typeof(DotLine)&&p.Name=="Thumbnails")
                    p.ShouldSerialize=(_,_)=>false;
            }
        });
        return new(){TypeInfoResolver=resolver};
    }
    void Put<T>(string key,T item)=>Parts.Add(key,JsonSerializer.SerializeToUtf8Bytes(item,partitioned));
    T Get<T>(string key)=>JsonSerializer.Deserialize<T>(Parts[key])??throw new InvalidDataException();
    void Partition<T>(string key,List<T> items,int size){
        int i=0;
        foreach(var group in items.Chunk(size))Put(key+i++,group);
    }
    List<T> Join<T>(string key){
        List<T> result=[];
        for(int i=0;Parts.ContainsKey(key+i);i++)result.AddRange(Get<List<T>>(key+i));
        return result;
    }
    internal static Snapshot Drafts(Dictionary<string,string> drafts){
        var s=new Snapshot();
        foreach(var pair in drafts)s.Put("draft/"+pair.Key,pair.Value);
        return s;
    }
    internal static Snapshot Capture(DotBook b){
        var s=Drafts(b.Drafts);
        s.Put("book",b);
        s.Partition("line/",b.Lines,32);
        s.Partition("request/",b.Requests,32);
        s.Partition("post/",b.Posts,64);
        var refs=new Dictionary<int,string[]>();
        string Image(string image){
            if(image.Length==0)return "";
            string id=imageIds.GetValue(image,x=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(x))));
            s.Images.TryAdd("image/"+id,image);
            return id;
        }
        for(int i=0;i<b.Lines.Count;i++)
            if(b.Lines[i].Thumbnails.Length!=0)refs.Add(i,b.Lines[i].Thumbnails.Select(Image).ToArray());
        if(refs.Count>0)s.Put("previews",refs);
        return s;
    }
    internal DotBook Materialize() {
        var b=Get<DotBook>("book");
        b.Lines=Join<DotLine>("line/");
        b.Requests=Join<DotRequest>("request/");
        b.Posts=Join<ProjectPost>("post/");
        foreach(string k in Parts.Keys.Where(x=>x.StartsWith("draft/")))b.Drafts.Add(k[6..],Get<string>(k));
        if(Parts.ContainsKey("previews"))
            foreach(var (i,ids) in Get<Dictionary<int,string[]>>("previews"))
                b.Lines[i].Thumbnails=ids.Select(id=>id==""?"":Encoding.UTF8.GetString(Parts["image/"+id])).ToArray();
        return b;
    }
}
internal sealed class NewerFormatException():IOException("存档由较新版本创建，请升级 DotDesk。已禁止回写。");
internal static class LocalStore {
    const int Version=1;
    static readonly object gate=new();
    record Entry(string Id,string Hash);
    record Catalog(int Version,string Kind,Dictionary<string,Entry> Entries);
    internal static string Db(string file)=>Path.ChangeExtension(file,".db");
    internal static string BackupDir(string file)=>Path.Combine(Path.GetDirectoryName(file)!,"backups");
    static string Name(string file)=>Path.GetFileNameWithoutExtension(file);
    static byte[] Protect(byte[] bytes)=>ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser);
    static byte[] Unprotect(byte[] bytes)=>ProtectedData.Unprotect(bytes,null,DataProtectionScope.CurrentUser);
    static string Hash(byte[] b)=>Convert.ToHexString(SHA256.HashData(b));
    internal static bool Exists(string file){
        try{File.GetAttributes(file);return true;}
        catch(FileNotFoundException){return false;}
        catch(DirectoryNotFoundException){return false;}
    }
    internal static void WriteFile(string file,byte[] bytes){
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp=file+"."+Guid.NewGuid().ToString("N")+".writing";
        try{
            using(var f=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                f.Write(bytes);f.Flush(true);
            }
            File.Move(tmp,file,true);
        }finally{if(File.Exists(tmp))File.Delete(tmp);}
    }
    static SqliteConnection Open(string file,SqliteOpenMode mode){
        var db=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=file,Mode=mode,Pooling=false,DefaultTimeout=3}.ToString());
        try{db.Open();return db;}catch{db.Dispose();throw;}
    }
    static SqliteCommand Query(SqliteConnection db,string sql,SqliteTransaction? tx=null){
        var cmd=db.CreateCommand();cmd.CommandText=sql;cmd.Transaction=tx;return cmd;
    }
    static byte[] Blob(SqliteConnection db,string id,SqliteTransaction? tx=null){
        using var cmd=Query(db,"SELECT payload FROM records WHERE id=$id",tx);
        cmd.Parameters.AddWithValue("$id",id);
        return Unprotect(cmd.ExecuteScalar() as byte[]??throw new InvalidDataException("存档缺少记录"));
    }
    static Catalog Index(SqliteConnection db,string kind,SqliteTransaction? tx=null){
        using var check=Query(db,"PRAGMA user_version",tx);
        if(Convert.ToInt32(check.ExecuteScalar())>Version)throw new NewerFormatException();
        var index=JsonSerializer.Deserialize<Catalog>(Blob(db,"index",tx))??throw new InvalidDataException();
        if(index.Version>Version)throw new NewerFormatException();
        if(index.Version!=Version||index.Kind!=kind)throw new InvalidDataException("存档类型不匹配");
        return index;
    }
    static void Set(SqliteConnection db,SqliteTransaction tx,string id,byte[] bytes){
        using var cmd=Query(db,"INSERT OR REPLACE INTO records(id,payload) VALUES($id,$data)",tx);
        cmd.Parameters.AddWithValue("$id",id);
        cmd.Parameters.AddWithValue("$data",Protect(bytes));
        cmd.ExecuteNonQuery();
    }
    internal static void Validate(DotBook b){
        if(b.Format>Version)throw new NewerFormatException();
        if(b.Format!=Version||b.Lines.Any(l=>l.Slot is <0 or >2||l.Body==null||string.IsNullOrEmpty(l.Key)||l.Thumbnails==null)||
           b.Lines.DistinctBy(l=>(l.Slot,l.Key)).Count()!=b.Lines.Count||b.Drafts==null||b.Profiles==null||
           b.AiRunning==null||b.Rules==null||b.Requests==null||b.Posts==null||b.Topics==null||
           b.KnownRevisions==null||b.AiScopes==null||b.ParkedTransfers==null||b.Nicknames==null||
           b.Rules.DistinctBy(r=>r.Key).Count()!=b.Rules.Count||b.Rules.Any(r=>!r.Valid))
            throw new InvalidDataException("聊天存档字段不完整");
    }
    internal static DotBook ReadDb(string dbPath){
        lock(gate){
            // SQLite may need to roll back a hot journal after a process crash.
            using var db=Open(dbPath,Exists(dbPath+"-journal")?SqliteOpenMode.ReadWrite:SqliteOpenMode.ReadOnly);
            var index=Index(db,"DotDesk.Live");
            var s=new Snapshot();
            foreach(var (key,entry) in index.Entries){
                var bytes=Blob(db,entry.Id);
                if(Hash(bytes)!=entry.Hash)throw new InvalidDataException("存档校验失败");
                s.Parts.Add(key,bytes);
            }
            var value=s.Materialize();Validate(value);return value;
        }
    }
    internal static DotBook Legacy(string path){
        var b=JsonSerializer.Deserialize<DotBook>(Unprotect(File.ReadAllBytes(path)))??throw new InvalidDataException();
        Validate(b);
        // Legacy Locked cannot distinguish manual corrections from routed replies.
        foreach(var line in b.Lines.Where(l=>l.Locked||!l.Automatic&&l.Folder!=""))line.Manual=true;
        return b;
    }
    internal static DotBook Load(string file){
        lock(gate){
            if(Exists(Db(file)))return ReadDb(Db(file));
            if(Exists(Db(file)+".created")||Copies(file).Any())throw new IOException("数据库缺失，已保护旧数据。");
            if(Exists(file))return Legacy(file);
            if(Exists(file+".tmp")||Exists(file+".new"))throw new IOException("仅找到未完成的存档，请先恢复。");
            return new DotBook();
        }
    }
    internal static IEnumerable<string> Copies(string file){
        string dir=BackupDir(file);
        return Directory.Exists(dir)?Directory.EnumerateFiles(dir,Name(file)+"-*.db").OrderByDescending(File.GetLastWriteTimeUtc):[];
    }
    internal static string Backup(string file,string label="manual"){
        lock(gate){
            var dir=BackupDir(file);
            Directory.CreateDirectory(dir);
            var target=Path.Combine(dir,$"{Name(file)}-{label}-{DateTime.Now:yyyyMMdd-HHmmss-fffffff}.db");
            var staging=target+".pending";
            try{
                using(var source=Open(Db(file),SqliteOpenMode.ReadOnly))
                using(var dest=Open(staging,SqliteOpenMode.ReadWriteCreate))source.BackupDatabase(dest);
                ReadDb(staging);
                File.Move(staging,target);
                var prefs=Path.Combine(Path.GetDirectoryName(file)!,"settings.json");
                if(File.Exists(prefs))File.Copy(prefs,target+".json");
            }finally{if(File.Exists(staging))File.Delete(staging);}
            if(label=="daily")
                foreach(var old in Directory.EnumerateFiles(dir,Name(file)+"-daily-*.db").OrderDescending().Skip(7))
                    try{File.Delete(old);File.Delete(old+".json");}catch(IOException){}
            return target;
        }
    }
    internal static void Daily(string file){
        lock(gate){
            string prefix=Name(file)+"-daily-"+DateTime.Now.ToString("yyyyMMdd")+"-";
            if(!Copies(file).Any(x=>Path.GetFileName(x).StartsWith(prefix,StringComparison.Ordinal)))Backup(file,"daily");
        }
    }
    static void Commit(string path,Snapshot s,bool create,bool drafts){
        using var db=Open(path,create?SqliteOpenMode.ReadWriteCreate:SqliteOpenMode.ReadWrite);
        using(var sync=Query(db,"PRAGMA synchronous=FULL; PRAGMA secure_delete=ON;"))sync.ExecuteNonQuery();
        using var tx=db.BeginTransaction();
        string kind="DotDesk.Live";
        if(create){
            using var schema=Query(db,"CREATE TABLE records(id TEXT PRIMARY KEY,payload BLOB NOT NULL); PRAGMA user_version=1;",tx);
            schema.ExecuteNonQuery();
        }
        Catalog catalog=create?new(Version,kind,new()):Index(db,kind,tx);
        var entries=catalog.Entries;
        bool changed=false;
        foreach(var k in entries.Keys.Where(k=>(!drafts||k.StartsWith("draft/"))&&!s.Parts.ContainsKey(k)&&!s.Images.ContainsKey(k)).ToList()){
            using var remove=Query(db,"DELETE FROM records WHERE id=$id",tx);
            remove.Parameters.AddWithValue("$id",entries[k].Id);
            remove.ExecuteNonQuery();entries.Remove(k);changed=true;
        }
        void Put(string key,byte[] data){
            string digest=Hash(data);
            if(entries.TryGetValue(key,out var old)&&digest==old.Hash)return;
            string id=old?.Id??Guid.NewGuid().ToString("N");
            Set(db,tx,id,data);
            entries[key]=new(id,digest);changed=true;
        }
        foreach(var (key,bytes) in s.Parts)Put(key,bytes);
        foreach(var (key,image) in s.Images)if(!entries.ContainsKey(key))Put(key,Encoding.UTF8.GetBytes(image));
        if(changed)Set(db,tx,"index",JsonSerializer.SerializeToUtf8Bytes(catalog));
        tx.Commit();
    }
    static DotBook Build(string path,Snapshot s){
        Commit(path,s,true,false);
        return ReadDb(path);
    }
    internal static void Migrate(string file,DotBook value) {
        lock(gate){
            if(Exists(Db(file)))return;
            Validate(value);
            Save(file,Snapshot.Capture(value),expected:value);
        }
    }
    internal static void Save(string file,Snapshot s,bool drafts=false,DotBook? expected=null){
        lock(gate){
            var db=Db(file);
            if(Exists(db)){
                Daily(file);
                Commit(db,s,false,drafts);
            }else{
                if(drafts||Exists(db+".created")||Copies(file).Any())throw new IOException("存档缺失，禁止覆盖。");
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                var tmp=db+".building-"+Guid.NewGuid().ToString("N");
                try{
                    var verified=Build(tmp,s);
                    if(expected!=null&&!JsonSerializer.SerializeToUtf8Bytes(expected).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(verified)))
                        throw new InvalidDataException("迁移核对未通过。");
                    File.Move(tmp,db);
                }
                finally{if(File.Exists(tmp))File.Delete(tmp);}
                Daily(file);
            }
            if(!Exists(db+".created"))WriteFile(db+".created",[Version]);
        }
    }
    internal static void Replace(string file,DotBook data,bool damaged=false){
        lock(gate){
            Validate(data);
            string db=Db(file),tmp=db+".restore-"+Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(BackupDir(file));
            try{
                Build(tmp,Snapshot.Capture(data));
                if(Exists(db)){
                    if(!damaged)Backup(file,"before");
                    var original=Path.Combine(BackupDir(file),Name(file)+"-"+Guid.NewGuid().ToString("N")+".original");
                    if(damaged){
                        // A journal attached to a damaged database must not be replayed over a replacement.
                        foreach(string suffix in new[]{"-journal","-wal","-shm"})
                            if(Exists(db+suffix))File.Move(db+suffix,original+suffix);
                    }
                    File.Replace(tmp,db,damaged?original:null);
                }else File.Move(tmp,db);
                if(!Exists(db+".created"))WriteFile(db+".created",[Version]);
            }finally{if(File.Exists(tmp))File.Delete(tmp);}
        }
    }
}
