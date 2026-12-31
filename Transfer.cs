using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace DotDesk;

public partial class DotWindow {
    string SlotName(int index)=>((char)('A'+index)).ToString()+(book.Nicknames.TryGetValue(index,out var name)?" · "+name:"");
    string Destination(int target){
        int count=book.Lines.Count(m=>m.Slot==target&&!m.Service);
        return count==0?$"登录 {SlotName(target)}":$"网页 {SlotName(target)} · {count} 条";
    }
    void ProfilesMenu(object sender,RoutedEventArgs e){
        if(slot<0||dispatching||!Accounts.IsEnabled)return;
        var menu=new ContextMenu{PlacementTarget=(Button)sender,Placement=PlacementMode.Bottom};
        menu.Items.Add(new MenuItem{Header=ProjectOpen&&book.AutoProjectCarry?"下条消息将带上当前项目历史":ProjectOpen?"切换发送账号，保留当前项目和草稿":"只切换网页，保留各自的登录和草稿",IsEnabled=false});
        foreach(int i in Enumerable.Range(0,3).Where(i=>i!=slot)){
            var item=new MenuItem{Header=Destination(i)};
            item.Click+=async (_,_)=>await ManualOpen(i,false);
            menu.Items.Add(item);
        }
        menu.IsOpen=true;
    }
    void ResetTransfer(){
        Targets.Visibility=Visibility.Collapsed;Insert.Visibility=Visibility.Visible;
        PreviewTitle.Text="任务摘要";PreviewHelp.Text="可以编辑，填入后由你发送。";
    }
    string TransferText(){
        if(selected is {Length:>0})return book.Summaries.GetValueOrDefault(selected,"");
        if(pageScope=="")return "";
        var rows=book.Lines.Where(m=>m.Slot==slot&&m.Origin==pageScope&&!m.Service&&!FocusProjects.Notice(m.Body)).ToList();
        if(rows.Count==0)return "";
        if(selected==null&&rows[^1].Folder!="")return book.Summaries.GetValueOrDefault(rows[^1].Folder,"");
        // Unclassified text stays in a local preview until the user chooses its destination.
        var recent=rows.AsEnumerable().Reverse().SkipWhile(m=>m.Folder!="").TakeWhile(m=>m.Folder=="").Reverse().ToList();
        if(recent.Count==0)return "";
        var safe=recent.Select(m=>new DotLine{Mine=m.Mine,Body=ProjectMemory.Safe(ProjectMemory.Original(m.Body))});
        var draft=DotBook.Build(safe);
        if(draft.Length<=29000)return draft;
        return draft[..8500]+"\n[较长的对话省略中段，原文保存在本机]\n"+draft[^19500..];
    }
    async void ShowTransfer(object sender,RoutedEventArgs e){
        if(slot<0||dispatching||!Accounts.IsEnabled)return;
        if(book.HasPrivate){Label("设有仅本机项目，请从可共享项目页选择要带入的内容。");return;}
        int source=slot;
        PauseForInput();
        if(selected==null)await Capture();
        if(closed||source!=slot||!Accounts.IsEnabled||dispatching)return;
        var draft=PreviewPanel.Visibility==Visibility.Visible?ContextText.Text:TransferText();
        if(string.IsNullOrWhiteSpace(draft)){
            Label("先选左侧项目，或点左下角「切换账号」登录有原对话的账号。");return;
        }
        ContextText.Text=draft;
        PreviewPanel.Visibility=Targets.Visibility=Visibility.Visible;
        Insert.Visibility=Visibility.Collapsed;
        PreviewTitle.Text=draft.StartsWith("【Dot 对话摘录】")?"最近一段待识别的对话 · 请检查是否包含其他任务":"换号续聊 · 核对要带过去的任务背景";
        PreviewHelp.Text="选目标网页，登录后核对并填入。";
        foreach(Button b in Targets.Children){
            int i=int.Parse((string)b.Tag);
            b.Visibility=Visible(i!=slot);b.Content=Destination(i);
        }
        ContextText.ScrollToEnd();
        Label("这是本机预览。只选择可以共享这些内容的账号。不会自动发送。");
    }
    async void OpenTarget(object sender,RoutedEventArgs e)=>await ManualOpen(int.Parse((string)((Button)sender).Tag),true);
    async Task ManualOpen(int target,bool transfer){
        if(target==slot||slot<0||dispatching||!Accounts.IsEnabled)return;
        string draft=transfer?ContextText.Text:"";
        if(transfer&&string.IsNullOrWhiteSpace(draft)){Label("续聊内容为空。");return;}
        Accounts.IsEnabled=false;
        PauseForInput();
        try{
            await Capture();
            if(closed||!Persist())return;
            bool stay=ProjectOpen&&!transfer;
            if(!stay){ChangePage(null);ContextText.Text=draft;}
            if(transfer)PreviewPanel.Visibility=Visibility.Visible;
            await Open(target);
            if(closed)return;
            RefreshLink();
            if(stay){Label(ProjectHint());MessageInput.Focus();return;}
            if(transfer){
                PreviewTitle.Text=$"已切到网页 {SlotName(target)} · 核对右侧登录后点「带到 Dot」";
                Label("续聊内容已准备好，原账号的输入框保留不变。");
            }else Label("已切换网页。原网页输入框不自动共享项目历史，请点左侧项目，在下方查看待带入条数后发送。");
        }finally{Accounts.IsEnabled=true;RefreshComposer();}
    }
}
