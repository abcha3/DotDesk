using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace DotDesk;

internal static class Recovery {
    internal static void Restore(string file,DotBook b,bool damaged=false){
        b.AiRunning.Clear();b.AutoProjectCarry=b.AutoCarry=b.FollowCodex=false;
        b.ConfirmTransfer=true;b.PendingCarry=null;b.ParkedTransfers.Clear();
        LocalStore.Replace(file,b,damaged);
    }
    internal static string Describe(DotBook b)=>$"主对话 {b.Lines.Count} 条，草稿 {b.Drafts.Count} 份，缩略图 {b.Lines.Sum(l=>l.Thumbnails.Count(t=>t.Length>0))} 张";
    internal static DotBook? Start(string file){
        string name="DotDesk Live";
        DotBook value;
        try{
            value=LocalStore.Load(file);

        }catch(NewerFormatException ex){MessageBox.Show(name+" · "+ex.Message);return null;}
        catch(Exception ex){
            var reason=ex is CryptographicException?"当前用户无法解密存档":"读取或备份失败，请检查磁盘和权限";
            IEnumerable<string> options;
            try{options=LocalStore.Copies(file).Concat([file+".tmp",file+".new",file]).Where(File.Exists).ToArray();}
            catch{options=[];}
            foreach(var candidate in options){
                DotBook data;
                try{data=candidate.EndsWith(".db")?LocalStore.ReadDb(candidate):LocalStore.Legacy(candidate);}
                catch{continue;}
                var answer=MessageBox.Show($"{name} · {reason}。\n\n可用副本  {File.GetLastWriteTime(candidate):yyyy-MM-dd HH:mm:ss}\n{Path.GetFileName(candidate)}\n{Describe(data)}\n\n恢复将保留原件，暂停自动发送和跨号功能。选择“否”查看下一份，取消将退出。","恢复本机数据",MessageBoxButton.YesNoCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel);
                if(answer==MessageBoxResult.Cancel)return null;
                if(answer==MessageBoxResult.No)continue;
                try{Restore(file,data,true);return data;}
                catch{MessageBox.Show("未能完成恢复，本次未启动。请检查磁盘空间、文件和权限。","DotDesk");return null;}
            }
            MessageBox.Show($"{name} · {reason}，未找到可用备份。本次未启动并保留原件。\n{Path.GetDirectoryName(file)}","DotDesk");
            return null;
        }
        try{
            if(!LocalStore.Exists(LocalStore.Db(file)))LocalStore.Migrate(file,value);
            else LocalStore.Daily(file);
            return value;
        }catch(Exception){
            MessageBox.Show(name+"的迁移或每日备份校验未完成。本次未启动，已保留原存档，请检查磁盘、权限与当前 Windows 用户。","DotDesk");
            return null;
        }
    }
}
// Portable exports never contain browser profiles. Authentication is verified
// before deserialization. File structure: magic | random salt | nonce | tag | ciphertext.
internal static class Portable {
    internal sealed record Bundle(int Version,DotBook Book,Preferences Settings);
    static readonly byte[] Magic="DDLV01"u8.ToArray();
    static byte[] Derive(string password,ReadOnlySpan<byte> salt)=>Rfc2898DeriveBytes.Pbkdf2(password,salt,600000,HashAlgorithmName.SHA256,32);
    internal static byte[] Encode(Bundle value,string password){
        if(password.Length<12)throw new ArgumentException("备份口令至少需要 12 个字符。");
        byte[] clear=JsonSerializer.SerializeToUtf8Bytes(value);
        var bytes=new byte[50+clear.Length];
        Magic.CopyTo(bytes,0);
        RandomNumberGenerator.Fill(bytes.AsSpan(6,28));
        var key=Derive(password,bytes.AsSpan(6,16));
        try{
            using var aes=new AesGcm(key,16);
            aes.Encrypt(bytes.AsSpan(22,12),clear,bytes.AsSpan(50),bytes.AsSpan(34,16),Magic);
            return bytes;
        }finally{CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(clear);}
    }
    internal static Bundle Decode(byte[] bytes,string password){
        if(bytes.Length<51||!bytes.AsSpan(0,6).SequenceEqual(Magic))throw new InvalidDataException("无法识别备份格式");
        var key=Derive(password,bytes.AsSpan(6,16));
        var clear=new byte[bytes.Length-50];
        try{
            using var aes=new AesGcm(key,16);
            aes.Decrypt(bytes.AsSpan(22,12),bytes.AsSpan(50),bytes.AsSpan(34,16),clear,Magic);
            var result=JsonSerializer.Deserialize<Bundle>(clear)??throw new InvalidDataException();
            if(result.Version!=1||result.Settings.Version!=1)throw new NewerFormatException();
            LocalStore.Validate(result.Book);
            return result;
        }finally{CryptographicOperations.ZeroMemory(key);CryptographicOperations.ZeroMemory(clear);}
    }
}
