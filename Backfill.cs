using Microsoft.Web.WebView2.Wpf;
using System.Text.Json;
using System.Windows;

namespace DotDesk;
public partial class DotWindow {
    readonly HashSet<int> attempted=[];
    CancellationTokenSource? backfill;
    // Use a second renderer in this slot's already logged-in WebView2 profile.
    // Never move the user's cursor or scroll the page they are reading.
    const string EarlierPage="""
        (() => {
          if(location.origin!=='https://chatgpt.com'||!/^\/dots(\/|$)/.test(location.pathname))return 'off';
          const row=[...document.querySelectorAll('.message-row,[data-message-id]')].find(e=>!e.closest('.reply-chain-transcript,aside,nav,[role=dialog]')&&e.getClientRects().length);
          if(!row)return 'empty';
          let sc=row.closest('.messages-scroll');
          if(!sc){
            sc=row.parentElement;
            while(sc&&!(sc.scrollHeight>sc.clientHeight+1&&/auto|scroll/.test(getComputedStyle(sc).overflowY)))sc=sc.parentElement;
          }
          if(!sc||sc.clientHeight===0)return 'missing';
          const before=sc.scrollTop;
          sc.scrollBy({top:-Math.max(160,Math.floor(sc.clientHeight*.8)),behavior:'instant'});
          // A non-foreground WebView may defer scroll notifications until it paints again.
          if(Math.abs(sc.scrollTop-before)>=1)sc.dispatchEvent(new Event('scroll'));
          return Math.abs(sc.scrollTop-before)<1?'edge':'moved';
        })()
        """;
    void ToggleBackfill(object sender,RoutedEventArgs e){
        if(backfill!=null){backfill.Cancel();return;}
        if(Browser?.CoreWebView2==null||!DotPage.Allowed(Browser.Source)||!book.Lines.Any(m=>m.Slot==slot)){
            Label("请先登录，等主对话出现后会自动补收。");return;
        }
        BeginBackfill();
    }
    void BeginBackfill(){
        if(backfill!=null||Browser?.Source is not Uri url||!DotPage.Allowed(url))return;
        attempted.Add(slot);
        backfill=new CancellationTokenSource();
        _=CollectOlder(slot,url,backfill);
    }
    async Task CollectOlder(int index,Uri url,CancellationTokenSource source,string? mock=null){
        bool fixture=testing&&mock!=null;
        string Script(string js)=>fixture?js.Replace("location.origin!=='https://chatgpt.com'||!/^\\/dots(\\/|$)/.test(location.pathname)","location.href!=='about:blank'"):js;
        var token=source.Token;
        int added=0;
        bool updated=false;
        var helper=new WebView2{CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=views[index]!.CreationProperties.UserDataFolder},
            Visibility=Visibility.Hidden,IsHitTestVisible=false,Focusable=false};
        void Flush(){
            if(!updated||closed)return;
            Rebuild();RenderRows(false);
            if(Persist()&&index==slot&&last.StartsWith("已自动保存"))
                Label($"已自动保存 · 共 {book.Lines.Count(x=>!x.Service)} 条消息");
            updated=false;
        }
        try{
            Past.Text="正在加载旧消息…";HistoryButton.Content="停止补收";
            BrowserArea.Children.Add(helper);
            await helper.EnsureCoreWebView2Async();
            token.ThrowIfCancellationRequested();
            var core=helper.CoreWebView2;
            core.Settings.IsWebMessageEnabled=false;
            core.Settings.AreHostObjectsAllowed=false;
            core.IsMuted=true;
            core.NewWindowRequested+=(_,e)=>e.Handled=true;
            core.NavigationStarting+=(_,e)=>{if(!fixture&&(!Uri.TryCreate(e.Uri,UriKind.Absolute,out var u)||!DotPage.Allowed(u)))e.Cancel=true;};
            var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            core.NavigationCompleted+=(_,e)=>loaded.TrySetResult(e.IsSuccess);
            if(fixture)core.NavigateToString(mock);else core.Navigate(url.GetLeftPart(UriPartial.Path));
            if(!await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30),token))throw new InvalidOperationException();
            int idle=0,empty=0;
            bool linked=false;
            string? anchor=null;
            var scope=pageScope;
            var ids=book.Lines.Where(m=>m.Slot==index&&m.Origin==scope).Select(m=>m.Key).ToHashSet();
            var seen=new HashSet<string>();
            for(int step=0;step<400;step++){
                await Task.Delay(fixture?100:idle>0?1350:650,token);
                if(index!=slot||closed||!fixture&&(!DotPage.Allowed(helper.Source)||scope==""||scope!=pageScope))return;
                var text=await helper.ExecuteScriptAsync(Script(DotPage.Scan));
                token.ThrowIfCancellationRequested();
                var block=JsonSerializer.Deserialize<List<DotLine>>(text);
                if(block==null||block.Count==0||!linked&&!block.Any(m=>ids.Contains(m.Key))){
                    if(++empty>=16)throw new InvalidOperationException();
                    continue;
                }
                empty=0;linked=true;
                int n=seen.Count;
                foreach(var m in block)seen.Add(m.Key);
                // Only import older, unseen rows. Never replace a newer live response with an older render.
                if(block.Any(m=>!ids.Contains(m.Key))){
                    if(!fixture&&!block.Any(m=>ids.Contains(m.Key)))throw new InvalidOperationException();
                    var known=book.Lines.Where(m=>m.Slot==index).ToDictionary(m=>m.Key);
                    bool verified=false;
                    foreach(var m in block){
                        if(!known.TryGetValue(m.Key,out var old))continue;
                        if(old.Origin!=""&&old.Origin!=scope)throw new InvalidOperationException();
                        if(old.Origin==""){old.Origin=scope;verified=true;}
                    }
                    foreach(var line in block){line.Origin=scope;line.Service=DotOrganizer.IsService(line);}
                    var batch=block.Select(m=>known.GetValueOrDefault(m.Key,m)).ToList();
                    var imported=book.Apply(index,batch,anchor);
                    if(RouteProjectPosts(index,batch)||imported||verified){
                        DotOrganizer.Receive(book,index,scope);
                        updated=true;dirty=true;
                        foreach(var m in block)if(ids.Add(m.Key))added++;
                        if(step%5==0)Flush();
                    }
                }
                anchor=block[0].Key;
                Past.Text=$"已检查 {seen.Count} 条 · 新增 {added} 条";
                var status=await helper.ExecuteScriptAsync(Script(EarlierPage));
                token.ThrowIfCancellationRequested();
                idle=seen.Count==n&&status!="\"moved\""?idle+1:0;
                if(idle>=4){
                    Past.Text=$"已补收 {added} 条 · 未发现更早消息";
                    return;
                }
            }
            Past.Text=$"已补收 {added} 条 · 可再补收";
        }catch(OperationCanceledException){
            if(!closed&&slot==index)Past.Text=$"补收暂停 · 新增 {added} 条";
        }catch(Exception){
            if(fixture)throw;
            if(!closed&&slot==index)Past.Text="补收未完成，可重试或上翻";
        }finally{
            if(!closed){
                Flush();HistoryButton.Content="补收历史";
                BrowserArea.Children.Remove(helper);
            }
            helper.Dispose();source.Dispose();backfill=null;
        }
    }
}
