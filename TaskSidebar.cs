
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;

namespace DotDesk;

public sealed record TaskRow(string Folder,string Title,string Last,int Count){
    FocusProject? Spec=>FocusProjects.Get(Folder);
    public string Icon=>Spec?.Glyph??(Title.Length==0?"·":System.Globalization.StringInfo.GetNextTextElement(Title));
    public string Ink=>Spec?.Ink??"#536979";
    public string Tint=>Spec?.Tint??"#E5EBEF";
    public string Kind=>Spec?.Subtitle??"";
    public string Description=>Title+"  ·  "+Count+" 条\n"+Last;
}

public partial class DotWindow {
    const string AllRecords=":all";
    string? selected;
    bool updatingTasks,following,more;
    string? observedOwner;
    long lastOwnerCheck;
    static Visibility Visible(bool show)=>show?Visibility.Visible:Visibility.Collapsed;
    string ActiveFolder()=>selected??memory.Current(slot);
    List<DotLine> VisibleLines(){
        string q=FindText.Text.Trim();
        if(selected==AllRecords)return book.Lines.Where(m=>!m.Service&&(filter==0||categories.GetValueOrDefault(m)==filter)&&m.Content.Contains(q,StringComparison.OrdinalIgnoreCase)).ToList();
        return memory.Display.Where(m=>selected==null||TextUtil.Same(m.Folder,selected)).ToList();
    }
    void ShowAll(object sender,RoutedEventArgs e){filter=0;ChangePage(AllRecords);}
    void MoreProjects(object sender,RoutedEventArgs e){more=!more;ListTasks();}
    void ListTasks(){
        var q=FindText.Text.Trim();
        bool Match(string s)=>s.Contains(q,StringComparison.OrdinalIgnoreCase);
        var groups=memory.Display.GroupBy(m=>m.Folder,StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g=>g.Key,g=>g.Reverse().ToList(),StringComparer.OrdinalIgnoreCase);
        var items=new List<TaskRow>();
        if(memory.FocusMode)foreach(var p in FocusProjects.All)groups.TryAdd(p.Key,[]);
        var keys=(memory.FocusMode?FocusProjects.All.Select(p=>p.Key):Enumerable.Empty<string>())
            .Concat(memory.Display.AsEnumerable().Reverse().Select(m=>m.Folder).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(k=>!memory.FocusMode||FocusProjects.Get(k)==null).OrderBy(k=>k==""));
        foreach(var k in keys){
            var spec=FocusProjects.Get(k);
            if(memory.FocusMode&&spec==null&&!more&&q=="")continue;
            var rows=groups[k];
            if(rows.All(m=>m.Sent>0))rows=rows.OrderByDescending(m=>m.Sent).ToList();
            var title=k==""?"未归类":memory.Labels.GetValueOrDefault(k,Path.GetFileName(k));
            var byName=Match(title)||Match(spec?.Subtitle??"");
            var hit=byName?rows.FirstOrDefault(m=>!FocusProjects.Notice(m.Body)&&m.Content.Length>5&&m.Content!="这条消息涉及多个项目。")??rows.FirstOrDefault():
                rows.FirstOrDefault(m=>Match(m.Content));
            if(!byName&&hit==null)continue;
          var snippet=hit==null?"点开项目，给 Dot 发第一条消息":FocusProjects.Snippet(hit);
            items.Add(new TaskRow(k,title,snippet,rows.Count));
        }
        updatingTasks=true;
        Tasks.ItemsSource=items;
        Tasks.SelectedItem=items.FirstOrDefault(m=>m.Folder==selected);
        TaskCount.Content=more?"收起":"更多";
        TaskCount.Visibility=Visible(q==""&&memory.FocusMode&&groups.Keys.Any(k=>FocusProjects.Get(k)==null));
        TasksEmpty.Text=q!=""?"项目里没有匹配项，点「全部记录」查原文。":"登录自己的 Dot 后，已识别的项目会显示在这里。可在「设置与帮助」启用 Dot AI。";
        TasksEmpty.Visibility=Visible(items.Count==0);
        updatingTasks=false;
        if(selected!=null&&selected!=AllRecords&&!groups.ContainsKey(selected))selected=null;
    }
    void UpdateTopic(){
        bool local=selected!=null,all=selected==AllRecords;
        string folder=ActiveFolder();
        bool found=folder!=""&&book.Summaries.ContainsKey(folder);
        string title=memory.Labels.GetValueOrDefault(folder,"未归类");
        Topic.Text=all?"全部记录":local?title:"与 Dot 聊天";
        Topic.ToolTip=Topic.Text;
        int n=local?VisibleLines().Count:0;
        SummaryInfo.Text=all?$"{n} 条原文   ·   可在左侧搜索":local?
            $"{n} 条记录   ·   "+(found?memory.HasAi(folder)?"含 Dot AI 摘要":"本机整理":n==0?"在聊天中提到项目名即可收录":"保存在本机"):
            pageScope==""?"在下方登录 Dot，打开主对话即可自动保存":
            folder==""?"选左侧项目查看进度，或直接在下方聊天":"正在记录   /   "+title;
        SummaryButton.Visibility=Visible(found&&local);
        if(!local&&book.AutoProjectCarry)SummaryInfo.Text="跨账号续聊请点左侧项目。直接在网页发消息不会自动附上项目历史。";
        ReviewButton.Visibility=Visible(all);
        ReviewButton.Content=reviewing?"暂停整理":"用 Dot AI 重新分析";
        UpdateReviewPanel();UpdateFilters();
        if(all){
            SummaryInfo.Text=book.Review?.Status(book)??"按原文计数，项目片段可重复出现";
            SummaryInfo.ToolTip=memory.Coverage();
        }
        SummaryButton.IsEnabled=found;
        ManageButton.Visibility=Visible(local);
        TransferButton.Visibility=Visible(!local);
        HomeButton.Visibility=Visible(!local&&pageScope=="");
        Transcript.Visibility=Visible(local);
        // Hidden WebView2 suspends rendering. Keep the signed-in view live outside
        // the client area so Dot can paint incoming messages while a project is open.
        BrowserArea.RenderTransform=local?Parked:System.Windows.Media.Transform.Identity;
        BrowserArea.IsHitTestVisible=!local;
        System.Windows.Input.KeyboardNavigation.SetTabNavigation(BrowserArea,local?
            System.Windows.Input.KeyboardNavigationMode.None:System.Windows.Input.KeyboardNavigationMode.Continue);
        RefreshComposer();
        if(all)AllButton.SetResourceReference(BackgroundProperty,"Selected");
        else AllButton.Background=System.Windows.Media.Brushes.Transparent;
    }
    readonly System.Windows.Media.TranslateTransform Parked=new(-32000,0);
    void ChangePage(string? path){
        ResetTransfer();
        selected=path;
        PrepareCarry(slot);
        if(ProjectOpen){book.LastProject=path;dirty=true;}
        ManageTray.Visibility=Visibility.Collapsed;
        PreviewPanel.Visibility=Visibility.Collapsed;
        ManageBar.Visibility=Visibility.Collapsed;TotalRows.Visibility=Visibility.Visible;
        ManageButton.Content="整理消息";
        foreach(var m in book.Lines.Concat(memory.Display))m.Picked=false;
        RenderRows(true);
        if(ProjectOpen)MessageInput.Focus();
        Label(path==null?"聊天时自动保存，左侧项目会同步更新。":ProjectOpen?ProjectHint():"点「整理消息」可调整分类。");
        if(path==AllRecords)Label("按原文统计，所有记录均保存在本机。");
    }
    void ChooseTask(object sender,SelectionChangedEventArgs e){
        if(!ready||updatingTasks||Tasks.SelectedItem is not TaskRow item)return;
        ChangePage(item.Folder);
    }
    void ShowLive(object sender,RoutedEventArgs e){
        ChangePage(null);
        if(Browser!=null&&!DotPage.Allowed(Browser.Source)&&Browser.Source?.Host=="chatgpt.com")GoHome(sender,e);
    }
    async void ResumeTask(object sender,RoutedEventArgs e)=>await ContinueTask();
    async Task ContinueTask(){
        var folder=ActiveFolder();
        if(folder=="")return;
        var draft=PreviewPanel.Visibility==Visibility.Visible?ContextText.Text:book.Summaries.GetValueOrDefault(folder,"");
        if(draft=="")draft="请继续「"+memory.Labels[folder]+"」这项任务。\n";
        ChangePage(null);
        ContextText.Text=draft;PreviewPanel.Visibility=Visibility.Visible;
        if(!HasDestination(Browser)||(!testing&&pageScope=="")){
            Label("请先登录对应的 Dot，登录后点「带到 Dot」。");return;
        }
        await PutDraft();
    }
    void ManageItems(object sender,RoutedEventArgs e){
        bool on=ManageBar.Visibility!=Visibility.Visible;
        ManageBar.Visibility=Visible(on);TotalRows.Visibility=Visible(!on);
        ManageTray.Visibility=Visible(on);
        RefreshComposer();
        ManageButton.Content=on?"完成":"整理消息";
        if(!on)Clear(sender,e);
    }
    static string? ReadCodexOwner()=>null;
    static int Locate(DotBook data,string owner){
        if(data.Profiles.TryGetValue(owner,out var saved)&&saved is >=0 and <3)return saved;
        // Only allocate an unused profile. Existing numbered profiles with messages need an explicit choice.
        foreach(int pos in new[]{Math.Clamp(data.Active,0,2),0,1,2}.Distinct()){
            if(data.Profiles.ContainsValue(pos)||data.Lines.Any(x=>x.Slot==pos)||data.AiScopes.ContainsKey(pos))continue;
            data.Profiles[owner]=pos;return pos;
        }
        return -1;
    }
    async Task StartView(){
        observedOwner=await Task.Run(ReadCodexOwner);
        if(closed)return;
        int pos=book.FollowCodex&&observedOwner!=null?Locate(book,observedOwner):book.Active;
        if(pos<0)pos=book.Active;
        await Open(Math.Clamp(pos,0,2));RefreshLink();
        if(!closed&&selected==null&&book.LastProject is string folder&&memory.Labels.ContainsKey(folder))ChangePage(folder);
        if(!closed)timer.Start();
    }
    void RefreshLink(){
        Connection.Text=!book.FollowCodex?"已改为手动切换网页。":observedOwner==null?"暂未识别 Codex 登录，保留当前网页。":
            book.Profiles.TryGetValue(observedOwner,out int pos)?(pos==slot?"已跟随 Codex 切换网页。网页账号可不同，请在发送前核对。":"已临时切换网页。下次 Codex 换号或重启工具时将重新跟随。"):"尚未配对，请选择对应的网页登录。";
        Accounts.Visibility=Visible(!book.FollowCodex||observedOwner==null||!book.Profiles.ContainsKey(observedOwner));
    }
    async void FollowChanged(object sender,RoutedEventArgs e){
        book.FollowCodex=Follow.IsChecked==true;
        observedOwner=null;lastOwnerCheck=0;dirty=true;Persist();RefreshLink();
        if(!testing)await FollowOwner();
    }
    async Task FollowOwner(){
        if(closed||!book.FollowCodex||dispatching||following||!Accounts.IsEnabled||Environment.TickCount64-lastOwnerCheck<3500)return;
        lastOwnerCheck=Environment.TickCount64;
        following=true;
        try{
            var owner=await Task.Run(ReadCodexOwner);
            if(closed||!book.FollowCodex||!Accounts.IsEnabled||owner==observedOwner)return;
            observedOwner=owner;
            if(owner==null)return;
            int dest=Locate(book,owner);
            dirty=true;Persist();
            if(dest>=0&&dest!=slot){
                var current=selected;
                if(current!=null){
                    Accounts.IsEnabled=false;
                    try{await Capture();await Open(dest);}finally{Accounts.IsEnabled=true;RefreshComposer();}
                    Label(ProjectOpen?ProjectHint():"已跟随 Codex 切换。");
                }else await SwitchTo(dest);
            }
        }finally{following=false;RefreshLink();}
    }
    async Task Poll(){
        if(closed||following||!Accounts.IsEnabled)return;
        await FollowOwner();
        if(!closed&&!following&&Accounts.IsEnabled){
            await Capture();
            if(!closed&&Accounts.IsEnabled&&!dispatching&&Environment.TickCount64>=nextSourceRead){
                nextSourceRead=Environment.TickCount64+12000;
                await RefreshSources();
            }
            if(!closed){Persist();RefreshComposer();}
        }
    }
}
