using Microsoft.Data.Sqlite;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DotDesk;

public partial class DotWindow {
    internal static int StorageTest(string output){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        Directory.CreateDirectory(output);
        var root=Directory.CreateDirectory(Path.Combine(output,Guid.NewGuid().ToString("N"))).FullName;
        string log=Path.Combine(output,"storage.txt");
        File.WriteAllText(log,"");
        void Log(string msg)=>File.AppendAllText(log,msg+Environment.NewLine);
        void Check(bool value,string name){if(!value)throw new Exception(name);Log("PASS "+name);}
        static bool Equal<T>(T a,T b)=>JsonSerializer.SerializeToUtf8Bytes(a).SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(b));
        bool Throws(Action action){try{action();return false;}catch{return true;}}
        try{
            // Optional fixture from a previous Live --self-test. Only operate on a fresh copy.
            var fixture=Path.Combine(output,"previous-live.dat");
            if(File.Exists(fixture)){
                var copied=Path.Combine(root,"previous.dat");
                File.Copy(fixture,copied);
                var prior=DotBook.Load(copied);
                LocalStore.Migrate(copied,prior);
                var next=DotBook.Load(copied);
                Check(Equal(prior,next)&&File.ReadAllBytes(fixture).SequenceEqual(File.ReadAllBytes(copied))&&
                    Equal(next,LocalStore.ReadDb(LocalStore.Copies(copied).Single())),
                    $"previous Live app migration and backup, rows {next.Lines.Count}, topics {next.Topics.Count}, requests {next.Requests.Count}, checkpoints {next.KnownRevisions.Count}");
            }
            var legacy=Path.Combine(root,"upgrade.dat");
            var original=ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(new {
                AutoProjectCarry=true,AutoCarry=false,Active=1,
                Drafts=new Dictionary<string,string>{{"topic:one","旧草稿"}},
                Lines=new[]{new {Key="old",Body="旧消息",Slot=1,Folder="topic:one",Locked=true}},
                Topics=new Dictionary<string,string>{{"topic:one","旧项目"}},FutureField=42
            }),null,DataProtectionScope.CurrentUser);
            File.WriteAllBytes(legacy,original);
            var old=DotBook.Load(legacy);
            LocalStore.Migrate(legacy,old);
            var migrated=DotBook.Load(legacy);
            Check(Equal(old,migrated)&&migrated.AutoProjectCarry&&!migrated.AutoCarry&&migrated.Active==1&&
                migrated.Drafts["topic:one"]=="旧草稿"&&migrated.Lines.Single().Manual&&migrated.ExtraData!["FutureField"].GetInt32()==42&&
                File.ReadAllBytes(legacy).SequenceEqual(original),"legacy migration preserves settings, drafts, labels, future fields and original");
            string path=Path.Combine(root,"fixture.dat"),db=LocalStore.Db(path);
            var b1=new DotBook();
            Check(!b1.AutoCarry&&!b1.AutoProjectCarry&&!b1.FollowCodex,"safe defaults");
            b1.Drafts["demo"]="pending";
            b1.Lines.Add(new(){Key="1",Body="private-unit-test",Thumbnails=["abc","def","xyz"],Slot=0});
            b1.Apply(0,[new(){Key="1",Body="private-unit-test",Thumbnails=["abc","",""]}]);
            Check(b1.Lines[0].Thumbnails.SequenceEqual(["abc","def","xyz"]),"partial image refresh");
            b1.Save(path);
            var first=LocalStore.Copies(path).Single();
            b1.Drafts["demo"]="second";
            b1.Save(path);
            Check(!System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(db)).Contains("private-unit-test"),"no plaintext in database");
            Check(LocalStore.ReadDb(first).Drafts["demo"]=="pending","daily snapshot kept");
            using(var block=File.Open(db,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
                b1.Drafts["demo"]="not committed";
                Check(Throws(()=>b1.Save(path)),"locked store reports write failure");
            }
            Check(DotBook.Load(path).Drafts["demo"]=="second","prior commit remains readable");
            using(var conn=new SqliteConnection("Data Source="+db+";Pooling=false")){
                conn.Open();
                using var tx=conn.BeginTransaction();
                using var cmd=conn.CreateCommand();cmd.Transaction=tx;cmd.CommandText="delete from records";cmd.ExecuteNonQuery();
            }
            Check(DotBook.Load(path).Drafts["demo"]=="second","interrupted transaction rolls back");
            File.WriteAllBytes(db,[1,2,3]);
            Check(Throws(()=>DotBook.Load(path)),"damaged store rejected");
            Recovery.Restore(path,LocalStore.ReadDb(first),true);
            Check(DotBook.Load(path).Drafts["demo"]=="pending"&&Directory.GetFiles(LocalStore.BackupDir(path),"*.original").Length>0,"verified restore preserves damaged file");
            File.Move(db,db+".missing");
            Check(Throws(()=>DotBook.Load(path))&&Throws(()=>b1.Save(path)),"missing store never reseeded");
            File.Move(db+".missing",db);
            using(var conn=new SqliteConnection("Data Source="+db+";Pooling=false")){
                conn.Open();using var cmd=conn.CreateCommand();cmd.CommandText="PRAGMA user_version=200";cmd.ExecuteNonQuery();
            }
            Check(Throws(()=>DotBook.Load(path))&&Throws(()=>b1.Save(path)),"future schema blocked");
            var backup=LocalStore.Copies(legacy).Single();
            Recovery.Restore(legacy,LocalStore.ReadDb(backup));
            var reset=DotBook.Load(legacy);
            Check(!reset.AutoProjectCarry&&!reset.AutoCarry&&reset.AiRunning.Count==0&&reset.Drafts["topic:one"]=="旧草稿"&&LocalStore.Copies(legacy).Count()==2,"restore makes safety copy and disarms sending");
            var encrypted=Portable.Encode(new(1,b1,new()),"example-key-123");
            Check(Equal(b1,Portable.Decode(encrypted,"example-key-123").Book),"portable export round trip");
            Check(Throws(()=>Portable.Decode(encrypted,"wrong-password")),"bad password rejected");
            encrypted[^1]^=1;
            Check(Throws(()=>Portable.Decode(encrypted,"example-key-123")),"damaged export rejected");
            var restricted=new DotBook{Rules=[new(){Title="书屋",Aliases="书廊",Keywords="借阅清单",LocalOnly=true}],AiRunning=[0],AiScopes={{0,"room"}}};
            FocusProjects.Configure(restricted.Rules);
            string key=restricted.Rules.Single().Key;
            restricted.Lines.Add(new(){Key="book",Origin="room",Body="书廊 借阅清单",Folder=key});
            restricted.Lines.Add(new(){Key="note",Origin="room",Body=new string('文',3000),Folder="manual",Manual=true,Locked=true});
            Check(FocusProjects.Canonical("书廊")==key&&DotOrganizer.Pending(restricted,0,"room").Count==0&&IncrementalMemory.PlanNotes(restricted,0,"room")==null&&
                IncrementalMemory.Build(restricted,restricted.Lines,key,1)==null&&HistoryReview.Create(restricted,0,"room").Total==1,"custom aliases, private project and manual summary exclusion");
            FocusProjects.Configure([]);
            var large=new DotBook();
            var rand=new Random(47);
            foreach(int count in new[]{20,200,500}){
                while(large.Lines.Count<count){
                    var bytes=new byte[75000];rand.NextBytes(bytes);
                    var picture=Convert.ToBase64String(bytes);
                    large.Lines.Add(new(){Key="m"+large.Lines.Count,Body="这是一条模拟消息",Thumbnails=[picture]});
                }
                var temp=Path.Combine(root,"load-"+count+".dat");
                large.Save(temp);
                List<double> times=[];
                for(int i=0;i<5;i++){
                    large.Drafts["demo"]=new string('字',i+1);
                    var t=Stopwatch.StartNew();LocalStore.Save(temp,Snapshot.Drafts(large.Drafts),drafts:true);t.Stop();
                    times.Add(t.Elapsed.TotalMilliseconds);
                }
                Check(Equal(large,DotBook.Load(temp)),"separate draft & image restore "+count);
                Log($"images={count}, db={new FileInfo(LocalStore.Db(temp)).Length/1048576.0:F2} MiB, median={times.Order().ElementAt(2):F1} ms, max={times.Max():F1} ms");
            }
            var dir=Path.Combine(root,"ui");
            var w=new DotWindow(new Library(),null,dir){WindowStartupLocation=WindowStartupLocation.Manual,Left=-4000,Top=-4000,ShowInTaskbar=false,ShowActivated=false};
            w.Show();
            w.book.Topics["topic:one"]="海岸手记";w.book.Topics["topic:two"]="校园日历";w.Reconfigure();w.book.Lines.Add(new(){Key="d1",Folder="topic:one",Body="海岸手记",Locked=true});w.book.Lines.Add(new(){Key="d2",Folder="topic:two",Body="校园日历",Locked=true});w.Rebuild();w.ChangePage("topic:one");w.MessageInput.Text="最后一版";
            w.ChangePage("topic:two");w.MessageInput.Text="第二个项目";
            var run=HistoryReview.Create(w.book,0,"room");
            run.Pages.Add([new ReviewItem(0,"mock","我","测试")]);
            var req=run.Next(w.book)!.Value.Request;
            w.book.Review=run;w.book.Requests.Add(req);run.Sent.Add(req.Code);
            Check(run.Next(w.book)==null,"pending review cannot replay");
            w.StopReview(true);
            Check(!w.reviewing&&req.Stopped&&run.Next(w.book)!=null,"manual review reset permits explicit retry");
            w.StopReview(false);
            var dialog=w.SettingsWindow();dialog.WindowStartupLocation=WindowStartupLocation.Manual;dialog.Left=-5000;dialog.Top=-4000;dialog.ShowActivated=false;
            dialog.Show();dialog.UpdateLayout();
            var surface=(DockPanel)dialog.Content;
            var buttons=((StackPanel)((Border)surface.Children[0]).Child).Children.OfType<Button>().ToArray();
            Check(buttons.Length==5,"five settings sections");
            int section=0;
            foreach(var button in buttons){
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));dialog.UpdateLayout();
                var bmp=new RenderTargetBitmap((int)surface.ActualWidth,(int)surface.ActualHeight,96,96,PixelFormats.Pbgra32);bmp.Render(surface);
                var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
                using var f=File.Create(Path.Combine(output,"settings-"+section+++".png"));png.Save(f);
            }
            IEnumerable<T> Controls<T>(DependencyObject parent) where T:DependencyObject {
                for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
                    var child=VisualTreeHelper.GetChild(parent,i);
                    if(child is T found)yield return found;
                    foreach(var descendant in Controls<T>(child))yield return descendant;
                }
            }
            void Click(string name){
                dialog.UpdateLayout();
                Controls<Button>(surface).First(b=>b.Content as string==name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                dialog.UpdateLayout();
            }
            Click("通用");Controls<ComboBox>(surface).First().SelectedItem=18;Click("保存偏好");
            Click("登录与备注");Controls<TextBox>(surface).First().Text="测试备注";Click("保存备注");
            Click("项目管理");
            Controls<TextBox>(surface).First().Text="校园手账";Click("保存项目");
            Check(w.memory.Labels["topic:two"]=="校园手账"&&w.book.Drafts["topic:two"]=="第二个项目"&&FocusProjects.Canonical("校园日历")=="topic:two","rename existing project keeps draft and old alias");
            Click("新增项目");
            var fields=Controls<TextBox>(surface).ToArray();fields[0].Text="旅行日志";fields[1].Text="周末游";Click("保存项目");
            Check(FocusProjects.Canonical("周末游").StartsWith("focus:")&&w.Tasks.Items.Cast<TaskRow>().Any(r=>r.Title=="旅行日志"),"settings create custom project");
            Click("AI 与隐私");
            Controls<CheckBox>(surface).First(b=>b.Content as string=="带入背景前预览并确认发送").IsChecked=true;
            Click("保存隐私设置");
            Click("数据与备份");Click("立即备份");
            Check(LocalStore.Copies(w.FileName).Count()==2,"back up Live from UI");
            dialog.Close();
            w.ChangePage("topic:one");w.MessageInput.Text="高速输入";
            w.SaveSoon();w.MessageInput.Text="最后一版";w.Close();
            var final=DotBook.Load(w.FileName);
            Check(final.Drafts.GetValueOrDefault("topic:one")=="最后一版"&&final.Drafts.GetValueOrDefault("topic:two")=="第二个项目","draft switch and immediate close");
            var reopened=new DotWindow(new(),null,dir);
            Check(reopened.prefs.Font==18&&final.Nicknames[0]=="测试备注"&&final.ConfirmTransfer&&final.Rules.Any(r=>r.Title=="旅行日志"),"restart keeps preferences, accounts, rules and confirmation");
            reopened.Close();
            Log("PASS COMPLETE");return 0;
        }catch(Exception e){Log(e.GetType().Name+" "+(e.GetType()==typeof(Exception)?e.Message:"")+"\n"+e.StackTrace);return 1;}
    }
}
