using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DotDesk;
public partial class DotWindow {
    [STAThread]
    public static int Main(string[] args){
        var app=new Application();
        if(args.Length==2&&args[0]=="--storage-test")return StorageTest(args[1]);
        if(args.Length==2&&args[0]=="--theme-test")return ThemeTest(args[1]);
        if(args.Length==2&&args[0]=="--self-test")return VerifyLive(app,args[1]);
        try{return app.Run(new DotWindow(new Library(),null));}
        catch(OperationCanceledException){return 1;}
        catch(Exception e){MessageBox.Show(e.Message,"无法启动 DotDesk Live");return 1;}
    }
    static int VerifyLive(Application app,string output){
        Directory.CreateDirectory(output);
        var root=Path.Combine(output,Guid.NewGuid().ToString("N"));
        var w=new DotWindow(new Library(),null,root){ShowInTaskbar=false,ShowActivated=false,Left=-6000,Top=-5000,WindowStartupLocation=WindowStartupLocation.Manual,Width=1120,Height=720};
        void Check(bool pass,string description){
            if(!pass)throw new Exception(description);
            File.AppendAllText(Path.Combine(output,"result.txt"),description+Environment.NewLine);
        }
        w.Loaded+=async(_,_)=>{
            try{
                Check(app.MainWindow==w&&app.Windows.Count==1,"direct launch without consent dialog");
                Check(w.Tasks.Items.Count==0&&!w.book.AutoCarry&&!w.book.AutoProjectCarry&&!w.book.FollowCodex,"empty profile");
                await w.Open(0);
                var web=w.Browser!;
                var done=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                web.NavigationCompleted+=(_,e)=>done.TrySetResult(e.IsSuccess);
                string[] rows=["继续海岸手记项目","先确认渡轮时间。","帮我做「咖啡工坊」项目","准备春季豆单。","校园日历项目的进展如何？","排期已完成。"];
                web.NavigateToString("<html><body>"+string.Concat(rows.Select((text,i)=>$"<article class='message-row {(i%2==0?"self":"")}'><div class='message-body' data-message-id='{i+1}'><div class='message-text'>{text}</div></div></article>"))+"</body></html>");
                Check(await done.Task.WaitAsync(TimeSpan.FromSeconds(12))&&web.Source.AbsoluteUri=="about:blank","offline WebView2");
                w.testProjectChat=true;
                await w.Capture();
                Check(w.book.Lines.Count==6,"captured 6 messages");
                var tasks=w.Tasks.Items.Cast<TaskRow>().ToArray();
                Check(tasks.Length==3&&tasks.All(t=>t.Count==2)&&tasks.Select(t=>t.Title).ToHashSet().SetEquals(["海岸手记","咖啡工坊","校园日历"]),"three independent sidebar projects");
                await w.Capture();
                Check(w.book.Lines.Count==6,"duplicate capture ignored");
                var task=tasks.Single(t=>t.Title=="咖啡工坊");
                w.ChangePage(task.Folder);
                Check(w.VisibleLines().Count==2&&w.ToCarry().Contains("豆单")&&!w.ToCarry().Contains("渡轮"),"scoped context");
                await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                var view=(FrameworkElement)w.Content;
                var bmp=new RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
                bmp.Render(view);
                var enc=new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                using(var f=File.Create(Path.Combine(output,"demo.png")))enc.Save(f);
                w.book.Apply(1,[new(){Key="other",Body="另一个账号的私有信息"}]);
                var review=HistoryReview.Create(w.book,0,w.pageScope);
                var batch=review.Next(w.book)!.Value;
                Check(review.Total==6&&!batch.Prompt.Contains("私有信息"),"review restricted to current slot");
                var req=batch.Request;
                req.Groups=DotOrganizer.Decode(req,JsonSerializer.Serialize(new{batch=req.Code,groups=new[]{new{project="海岸手记",summary="渡轮待定",ids=new[]{1,2}},new{project="咖啡工坊",summary="豆单",ids=new[]{3,4}},new{project="校园日历",summary="排期",ids=new[]{5,6}}}}));
                Check(req.Groups?.Count==3,"dynamic simulated AI categories");
                w.book.Requests.Add(req);w.Rebuild();w.dirty=true;
                Check(w.Persist()&&DotBook.Load(w.FileName).Lines.Count==7&&w.memory.HasAi(task.Folder),"encrypted save and AI summary");
                await w.CheckConversations(Check);
                await w.CheckAccountCarry(Check);
                app.Shutdown(0);
            }catch(Exception ex){File.AppendAllText(Path.Combine(output,"result.txt"),ex.ToString());app.Shutdown(1);}
        };
        return app.Run(w);
    }
    async Task CheckConversations(Action<bool,string> check){
        var web=Browser!;
        if(!testing||web.Source.AbsoluteUri!="about:blank")throw new InvalidOperationException();
        await web.ExecuteScriptAsync("""
            document.body.insertAdjacentHTML('beforeend','<div class="conversation-footer"><div class="composer-wrap"><div class="ProseMirror" contenteditable="true"></div><button aria-label="发送消息">Send</button></div></div>');
            window.input=document.querySelector('.ProseMirror');
            window.outbox=[];
            window.appendRow=(id,mine,text)=>{
                const row=document.createElement('article');
                row.className='message-row'+(mine?' self':'');row.dataset.messageId=id;
                row.innerHTML='<div class="message-text"></div>';
                document.body.appendChild(row);row.firstChild.innerText=text;
            };
            document.querySelector('button').onclick=()=>{outbox.push(input.innerText);input.innerText='';appendRow('q'+outbox.length,true,outbox.at(-1))};
            """);
        RenderRows(true);
        string[] names=["校园日历","咖啡工坊","海岸手记"];
        void Pick(int i)=>Tasks.SelectedItem=Tasks.Items.Cast<TaskRow>().Single(x=>x.Title==names[i]);
        for(int i=0;i<3;i++){
            Pick(i);
            check(Composer.IsVisible&&Topic.Text==names[i],"open project "+i);
            MessageInput.Text="待发草稿 "+i;
        }
        for(int i=0;i<3;i++){
            Pick(i);
            var sender=selected;
            check(MessageInput.Text=="待发草稿 "+i,"independent draft "+i);
            await SendProject();
            var sent=JsonSerializer.Deserialize<string[]>(await web.ExecuteScriptAsync("outbox"))!;
            check(sent.Length==i+1&&sent[i].Contains(names[i])&&sent[i].EndsWith("待发草稿 "+i)&&Waiting!=null&&MessageInput.Text=="","sent once "+i+" "+Delivery.Text);
            Pick((i+1)%3);
            await SendProject();
            check(await web.ExecuteScriptAsync("outbox.length")== (i+1).ToString(),"no overlapping sends "+i);
            await web.ExecuteScriptAsync($"appendRow('reply{i}',false,'确认回复 {i}')");
            await Capture();
            check(Waiting==null&&book.Lines.Last().Folder==sender&&!Feed.Items.Cast<DotLine>().Any(m=>m.Key=="reply"+i),"late reply went to sender "+i);
            Pick(i);
            check(Feed.Items.Cast<DotLine>().Any(m=>m.Content=="确认回复 "+i),"reply visible in project "+i);
        }
    }
}
