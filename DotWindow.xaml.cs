using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace DotDesk;
public partial class DotWindow:Window {
    readonly DotBook book;
    readonly Mutex? exclusive;
    readonly string root;
    string FileName=>Path.Combine(root,"dots.dat");
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly List<Project> choices;
    readonly ProjectMemory memory;
    readonly WebView2?[] views=new WebView2?[3];
    readonly bool testing;
    int slot=-1;
    bool closed,dirty,ready;
    Task? pending;
    string last="";
    WebView2? Browser=>slot<0?null:views[slot];
    public DotWindow(Library lib,Project? project,string? testRoot=null){
        testing=testRoot!=null;
        if(!testing){
            exclusive=new Mutex(true,@"Local\DotDesk.Live",out var first);
            if(!first){exclusive.Dispose();throw new InvalidOperationException("Dot 主对话窗口已经打开，请从任务栏切回。");}
        }
        root=testRoot??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"DotDeskLive");
        try{book=DotBook.Load(FileName);}catch{exclusive?.Dispose();throw;}
        InitializeComponent();
        SetColor(ReadTheme(themePath),false);
        Width=Math.Min(Width,SystemParameters.WorkArea.Width-38);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height-38);
        if(!testing&&SystemParameters.WorkArea.Width<1460)WindowState=WindowState.Maximized;
        choices=lib.Projects.OrderByDescending(p=>p.Pinned).ThenBy(p=>p.Name).ToList();
        memory=new ProjectMemory(book,lib);
        // A long outbound post and its matching JSON response can start a new
        // rendered segment. Bind this review only to that verified segment.
        if(book.Review is {} saved){
            foreach(var req in book.Requests.Where(r=>r.Slot==saved.Target&&saved.Sent.Contains(r.Code)&&r.Groups==null&&!r.Stopped)){
                var q=book.Lines.LastOrDefault(m=>m.Slot==req.Slot&&m.Mine&&m.Body.StartsWith(req.Header,StringComparison.Ordinal));
                if(q!=null&&q.Origin!=""&&book.Lines.Any(m=>!m.Mine&&m.Slot==q.Slot&&m.Origin==q.Origin&&m.Body.Contains(req.Code)&&DotOrganizer.Decode(req,m.Body)!=null))
                    saved.Room=req.Origin=q.Origin;
            }
        }
        foreach(var pair in book.Requests.Where(r=>r.Groups==null&&!r.Stopped).Select(r=>(r.Slot,r.Origin)).Distinct().ToList())
            DotOrganizer.Receive(book,pair.Slot,pair.Origin);

        Carry.IsChecked=book.AutoCarry;
        ProjectCarryToggle.IsChecked=book.AutoProjectCarry;
        Follow.IsChecked=book.FollowCodex;
        ProjectTarget.Items.Add("未分类");
        Rebuild();
        
        ProjectTarget.SelectedIndex=project==null?0:choices.IndexOf(project)+1;
        ready=true;RenderRows(true);
        if(!testing)Loaded+=async (_,_)=>await StartView();
        timer.Tick+=async (_,_)=>await Poll();
        Closing+=(_,e)=>{
            if(!Persist()&&MessageBox.Show(this,"本机对话保存失败，仍要退出吗？","DotDesk",MessageBoxButton.YesNo)!=MessageBoxResult.Yes)e.Cancel=true;
        };
        Closed+=(_,_)=>{closed=true;timer.Stop();backfill?.Cancel();foreach(var v in views)v?.Dispose();exclusive?.Dispose();};
    }
    void Rebuild(){
        memory.Refresh();
        // A newly opened profile may load older, previously unseen project rows.
        // Never change a handoff already started, even if a receipt arrives late.
        if(!dispatching&&book.AutoProjectCarry&&book.PendingCarry is {Confirmed:0,Receipt:""} plan&&
            !book.Posts.Any(p=>p.CarryId==plan.Id)){
            var refreshed=ProjectCarry.Create(memory.Display,plan.Folder,plan.Slot);
            if(refreshed?.Text!=plan.Text)book.PendingCarry=refreshed;
        }
        IndexRecords();
        foreach(var (key,name) in memory.Labels){
            if(!choices.Any(p=>TextUtil.Same(p.Folder,key)))choices.Add(new Project{Folder=key,Label=name});
        }
        foreach(var p in choices.Skip(ProjectTarget.Items.Count-1)){
            var hint=p.Folder.StartsWith("topic:")?"从对话识别的项目":p.Folder;
            
            ProjectTarget.Items.Add(new ComboBoxItem{Content=p.Name,ToolTip=hint});
        }
        dirty=true;
    }
    void ToggleCarry(object s,RoutedEventArgs e){book.AutoCarry=Carry.IsChecked==true;dirty=true;Persist();}
    void ShowSummary(object s,RoutedEventArgs e){
        var draft=book.Summaries.GetValueOrDefault(ActiveFolder(),"");
        if(draft=="")return;
        ContextText.Text=draft;
        ContextText.ScrollToHome();
        PreviewPanel.Visibility=Visibility.Visible;
        Label(memory.HasAi(ActiveFolder())?"包含 Dot AI 整理结果，请核对最新进度。":"这是本机按项目整理的摘录，可以编辑后再带入。");
    }
    bool Persist(){
        if(!dirty)return true;
        try{book.Save(FileName);dirty=false;return true;}
        catch{Note.Text="记录未写入磁盘，请检查本机空间与写入权限。";return false;}
    }
    void Label(string msg){last=msg;Note.Text=msg;}
    async Task Open(int index){
        if(slot==index&&Browser?.CoreWebView2!=null)return;
        reviewing=false;
        backfill?.Cancel();
        if(slot>=0)Persist();
        if(closed)return;
        PrepareCarry(index);
        slot=index;
        attached.Clear();
        deliveryNotes.Clear();
        if(ProjectOpen)CancelDraft(this,new RoutedEventArgs());
        ProfileButton.Content=$"当前登录 {SlotName(index)}   ·   切换账号  ▾";
        pageScope="";RefreshAI();PauseForInput();
        Past.Text="等待 Dot 页面加载";UpdateTopic();
        book.Active=index;dirty=true;
        foreach(Button b in Accounts.Children){
            bool active=int.Parse((string)b.Tag)==index;
            b.Background=active?new SolidColorBrush(Color.FromRgb(130,228,193)):new SolidColorBrush(Color.FromRgb(41,69,82));
            b.Foreground=active?new SolidColorBrush(Color.FromRgb(21,50,59)):Brushes.White;
        }
        foreach(var v in views)if(v!=null)v.Visibility=Visibility.Collapsed;
        Insert.Content=ProjectOpen?"附到消息":"带到 Dot";
        Address.Text="";Label("正在打开 Dot…");
        var view=views[index];
        try{
            if(view==null){
                var dir=Path.Combine(root,"Profile"+(index+1));
                view=new WebView2{CreationProperties=new CoreWebView2CreationProperties{UserDataFolder=dir}};
                views[index]=view;BrowserArea.Children.Add(view);
                await view.EnsureCoreWebView2Async();
                if(closed)return;
                view.CoreWebView2.Settings.IsWebMessageEnabled=false;
                view.CoreWebView2.Settings.AreHostObjectsAllowed=false;
                view.CoreWebView2.Settings.IsPasswordAutosaveEnabled=false;
                view.CoreWebView2.Settings.IsGeneralAutofillEnabled=false;
                view.CoreWebView2.SourceChanged+=(_,_)=>{if(view==Browser)Origin();};
                view.CoreWebView2.NavigationCompleted+=(_,args)=>{
                    if(view!=Browser)return;
                    Origin();
                    if(!args.IsSuccess)Label("网页加载失败 · "+args.WebErrorStatus+"。请检查网络后点击「回到 Dot 首页」。");
                };
                if(!testing)view.Source=new Uri(DotPage.Home);
            }else{
                view.Visibility=Visibility.Visible;
                Origin();
            }
            Persist();
        }catch(Exception e){
            if(closed)return;
            if(view!=null){BrowserArea.Children.Remove(view);view.Dispose();views[index]=null;}
            Label("无法打开 WebView2，请检查 Edge WebView2 Runtime。"+e.Message);
            if(testing)throw;
        }
    }
    void Origin(){
        pageScope="";RefreshAI();PauseForInput();
        var url=Browser?.Source;
        Address.Text=url?.Host??"";
        Label(DotPage.Allowed(url)?"等待加载 Dot 主对话文字…":"请在右侧登录 Dot，可以和 Codex 使用不同账号。");
    }
    Task Capture()=>pending is {IsCompleted:false}?pending:pending=ReadCurrent();
    async Task ReadCurrent(){
        var v=Browser;
        if(closed||v==null||!HasDestination(v)||testing&&!testProjectChat)return;
        var id=slot;
        try{
            var result=await v.ExecuteScriptAsync(ChatScript(DotPage.Scan));
            if(closed||!HasDestination(v))return;
            var items=JsonSerializer.Deserialize<List<DotLine>>(result);
            if(items==null||items.Count==0){
                if(id==slot&&last.StartsWith("等待"))Label("还没识别到正文。请先登录，打开 Dot 主对话。页面没有文字时不会收录。");
                return;
            }
            var changed=book.Apply(id,items);
            if(id!=slot)return;
            var origin=DotOrganizer.Observe(book,id,items);
            if(book.PendingCarry?.Accept(id,items)==true){
                deliveryNotes.Remove(book.PendingCarry.Folder);
                changed=true;
            }
            if(RouteProjectPosts(id,items))changed=true;
            if(pageScope!=origin){pageScope=origin;dirty=true;PauseForInput();UpdateTopic();}
            if(origin!=""&&DotOrganizer.Receive(book,id,origin))changed=true;
            if(changed){
                if(ReviewHere&&items[^1].Service&&!items[^1].Mine)readyAt=Environment.TickCount64+5000;
                else PauseForInput();
            }
            if(changed){Rebuild();RenderRows(false);}
            if(!Persist())return;
            if(id==slot&&!testing&&pageScope!=""&&!attempted.Contains(id)&&backfill==null)BeginBackfill();
            if(id==slot&&(changed||last.StartsWith("等待")||last.StartsWith("还没")||last.StartsWith("正在打开")))
                Label($"已自动保存 · 共 {book.Lines.Count(x=>!x.Service)} 条消息");
            if(selected==null&&!following&&!testing)await TickAi(items);
        }catch(JsonException ex){
            if(testing)throw;
            if(!closed&&id==slot)Label("有消息字段无法读取，请重试。位置 "+ex.Path);
        }catch(Exception ex){
            if(testing)throw;
            if(!closed&&id==slot)Label("本次更新失败，已保留存档。错误类型 "+ex.GetType().Name);
        }
    }
    void RenderRows(bool bottom){
        if(!ready)return;
        ListTasks();UpdateTopic();
        var lines=VisibleLines();
        if(lines.All(x=>x.Sent>0))lines=lines.OrderBy(x=>x.Sent).ToList();
        var viewer=Scroll(Feed);
        double offset=viewer?.VerticalOffset??0;
        bool end=bottom||viewer==null||viewer.ScrollableHeight-offset<24;
        Feed.ItemsSource=lines;
        TotalRows.Text="自动保存在本机";
        Count();
        if(lines.Count!=0)Dispatcher.BeginInvoke(DispatcherPriority.Loaded,()=>{var s=Scroll(Feed);if(end)s?.ScrollToEnd();else s?.ScrollToVerticalOffset(offset);});
    }
    static ScrollViewer? Scroll(DependencyObject parent){
        for(int i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++){
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is ScrollViewer sc)return sc;
            if(Scroll(child) is ScrollViewer sub)return sub;
        }
        return null;
    }
    void Search(object s,TextChangedEventArgs e){
        if(!ready)return;
        Placeholder.Visibility=FindText.Text==""?Visibility.Visible:Visibility.Hidden;
        if(selected==AllRecords)RenderRows(true);else ListTasks();
    }
    void Count(){
        int n=Feed.Items.Cast<DotLine>().Count(m=>m.Picked);
        CheckedCount.Text=$"已选 {n} 条";ContinueButton.IsEnabled=n>0;
    }
    void Pick(object s,RoutedEventArgs e){
        if(s is CheckBox cb&&cb.DataContext is DotLine l)l.Picked=cb.IsChecked==true;
        Count();
    }
    void Recent(object s,RoutedEventArgs e){
        foreach(var m in book.Lines)m.Picked=false;
        var folder=ActiveFolder();
        if(folder!="")foreach(var m in Feed.Items.Cast<DotLine>().Where(x=>TextUtil.Same(x.Folder,folder)))m.Picked=true;
        Feed.Items.Refresh();Count();
        if(!book.Lines.Any(m=>m.Picked))Label("尚未确定项目，或当前筛选没有匹配记录。");
    }
    void Clear(object s,RoutedEventArgs e){foreach(var m in book.Lines.Concat(memory.Display))m.Picked=false;RenderRows(true);}
    void Assign(object s,RoutedEventArgs e){
        var picked=Feed.Items.Cast<DotLine>().Where(m=>m.Picked).ToList();
        if(picked.Count==0){Label("请先勾选要归类的消息。");return;}
        if(picked.Any(m=>m.Source!=null)){Label("这是一条多项目消息的片段。需要移动整条原文时，请在「全部记录」里操作。");return;}
        string folder=ProjectTarget.SelectedIndex<=0?"":choices[ProjectTarget.SelectedIndex-1].Folder;
        foreach(var m in picked){m.Folder=folder;m.Locked=true;m.Automatic=false;}
        Rebuild();Clear(s,e);if(Persist())Label("已纠正分类并更新本机摘要。");
    }
    void Prepare(object s,RoutedEventArgs e){
        var items=Feed.Items.Cast<DotLine>().Where(m=>m.Picked).ToList();
        if(items.Count==0)return;
        ContextText.Text=DotBook.Build(items);
        if(ContextText.Text.Length>30000&&items.All(m=>m.Folder==items[0].Folder)&&book.Summaries.TryGetValue(items[0].Folder,out var brief)){
            ContextText.Text=brief;
            Label("所选原文太长，已改为整个项目的摘要。请核对后再填入。");
        }else Label("可删除不需要的内容，切换目标账号后点「填入」。");
        PreviewPanel.Visibility=Visibility.Visible;
    }
    void CancelDraft(object s,RoutedEventArgs e){PreviewPanel.Visibility=Visibility.Collapsed;ContextText.Clear();ResetTransfer();}
    async void Fill(object s,RoutedEventArgs e){
        if(ProjectOpen){
            if(string.IsNullOrWhiteSpace(ContextText.Text)){Label("请先填写项目背景。");return;}
            if(dispatching)return;
            if(CarryFor(selected!)!=null){book.PendingCarry=null;dirty=true;}
            attached[selected!]=ContextText.Text;
            CancelDraft(s,e);
            if(ManageBar.IsVisible)ManageItems(s,e);
            RefreshComposer();MessageInput.Focus();
            Label("背景将随下一条消息发给当前账号。点击「已附背景 ×」可移除。");return;
        }
        if(selected!=null){
            var text=ContextText.Text;ChangePage(null);ContextText.Text=text;PreviewPanel.Visibility=Visibility.Visible;
        }
        await PutDraft();
    }
    bool HasDestination(WebView2? view)=>view?.CoreWebView2!=null&&(DotPage.Allowed(view.Source)||testing&&view.Source?.AbsoluteUri=="about:blank");
    async Task PutDraft(){
        var view=Browser;
        if(view==null||!HasDestination(view)){Label("请先打开目标账号的 Dot 页面。");return;}
        if(string.IsNullOrWhiteSpace(ContextText.Text)){Label("草稿为空。");return;}
        if(ContextText.Text.Length>30000){Label("草稿超过 3 万字，请缩短后再填入。");return;}
        Insert.IsEnabled=false;Accounts.IsEnabled=false;
        try{
            view.Focus();
            var script=DotPage.Fill(ContextText.Text);
            if(testing)script=script.Replace("location.origin!=='https://chatgpt.com'||!/^\\/dots(\\/|$)/.test(location.pathname)","location.href!=='about:blank'");
            var status=JsonSerializer.Deserialize<string>(await view.ExecuteScriptAsync(script));
            if(status=="ok"){
                Label("已带入任务背景。请在末尾补充新问题，再发送给 Dot。");
                CancelDraft(this,new RoutedEventArgs());Clear(this,new RoutedEventArgs());
            }else Label(status=="busy"?"输入框已有内容，未覆盖。请先处理原草稿。":"未确认填入。请检查当前 Dot 主输入框，预览仍保留。");
        }catch{Label("未确认填入。请先检查输入框，避免重复。");}
        finally{Insert.IsEnabled=true;Accounts.IsEnabled=true;}
    }
    string ToCarry()=>book.AiScopes.TryGetValue(slot,out var scope)&&(scope!=pageScope||!memory.HasAi(ActiveFolder()))?"":book.Summaries.GetValueOrDefault(ActiveFolder(),"");
    async void Switch(object s,RoutedEventArgs e){
        int target=int.Parse((string)((Button)s).Tag);
        if(book.FollowCodex&&observedOwner!=null&&!book.Profiles.ContainsKey(observedOwner)){
            if(book.Profiles.ContainsValue(target)){Label("这个登录已关联其他 Codex 账号。");return;}
            book.Profiles[observedOwner]=target;dirty=true;Persist();
        }
        if(ProjectOpen){await ManualOpen(target,false);RefreshLink();return;}
        ChangePage(null);await SwitchTo(target);RefreshLink();
    }
    async Task SwitchTo(int target){
        if(target==slot)return;
        PauseForInput();
        Accounts.IsEnabled=false;
        try{
            bool auto=Carry.IsChecked==true&&PreviewPanel.Visibility!=Visibility.Visible;
            await Capture();
            var draft=auto?ToCarry():"";
            if(draft!=""){
                ContextText.Text=draft;
                PreviewPanel.Visibility=Visibility.Visible;
            }
            await Open(target);
            if(closed)return;
            if(draft!=""){
                for(int attempt=0;attempt<12;attempt++){
                    if(closed||slot!=target||PreviewPanel.Visibility!=Visibility.Visible||!Insert.IsEnabled||Carry.IsChecked!=true)return;
                    if(HasDestination(Browser)&&
                        await Browser!.ExecuteScriptAsync("!!document.querySelector('.messages-scroll,.message-row')")=="true"){
                        if(!closed&&PreviewPanel.Visibility==Visibility.Visible&&Insert.IsEnabled&&Carry.IsChecked==true)await PutDraft();
                        return;
                    }
                    await Task.Delay(400);
                }
                Label("已保留续聊草稿。首次登录或页面加载后，请点「填入」确认目标账号。");
            }else if(auto)Label("没有明确的当前项目，未带入历史。记录继续保存在本机。");
        }catch{Label("没有确认填入，请检查目标输入框和上方预览。");}
        finally{Accounts.IsEnabled=true;}
    }
    async void GoHome(object s,RoutedEventArgs e){
        if(Browser?.CoreWebView2==null){await Open(slot<0?0:slot);return;}
        Browser.CoreWebView2.Navigate(DotPage.Home);
    }
    void ShowNewest(object s,RoutedEventArgs e)=>Scroll(Feed)?.ScrollToEnd();
    void Explain(object s,RoutedEventArgs e)=>MessageBox.Show(this,
        "点左侧项目，按 Enter 发送，Shift + Enter 换行。项目分别保存草稿，共用本账号的 Dot 主对话。\n\n在项目页换号后直接继续聊。「自动带入」表示下条消息会带上本机这个项目已保存的历史文字，可能来自多个账号。长对话会分段并使用额外额度。点 × 可取消本次带入，也可在设置中关闭。\n\n「打开 Dot 网页」用于登录或核对发送结果。「全部记录」可查原文。「整理消息」可改分类。","DotDesk 使用说明");
}
