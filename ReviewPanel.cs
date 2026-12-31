using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DotDesk;

public partial class DotWindow {
    int filter;
    readonly Dictionary<DotLine,int> categories=new();
    readonly string[] filterNames=["全部","AI 已归类","本地归类","未归类","重复记录"];
    void IndexRecords(){
        categories.Clear();
        foreach(var row in book.Lines.Where(m=>!m.Service))categories[row]=4;
        foreach(var row in memory.Display)categories[row.Source??row]=row.Folder==""?3:row.Analyzed?1:2;
        AllButton.Content="全部记录   "+categories.Count;
        Unsorted.Content="未归类   "+categories.Values.Count(n=>n==3);
        UpdateReviewPanel();
    }
    void ShowUnsorted(object sender,RoutedEventArgs e){filter=3;FindText.Clear();ChangePage(AllRecords);}
    void UpdateFilters(){
        StatsBar.Visibility=Visible(selected==AllRecords);
        if(selected!=AllRecords)return;
        if(filter==3&&(book.Review==null||book.Review.Done(book)==book.Review.Total))
            ReviewButton.Content="复查未归类";
        RecordFilters.Children.Clear();
        for(int i=0;i<filterNames.Length;i++){
            int n=i==0?categories.Count:categories.Values.Count(t=>t==i);
            var button=new Button{Tag=i,Content=filterNames[i]+"  "+n,Margin=new Thickness(0,0,6,3),
                Padding=new Thickness(11,6,11,6),FontSize=12,Style=(Style)FindResource(i==filter?"Green":"Soft")};
            button.Click+=(sender,_)=>{filter=(int)((Button)sender!).Tag;if(prefs.KeepFilter){prefs.Filter=filter;SavePrefs();}RenderRows(true);};
            RecordFilters.Children.Add(button);
        }
        StatsDetail.Text=filter switch{
            3=>"点「复查未归类」让当前 Dot 参考上下文判断。只处理当前对话，保留手动归属。",
            4=>"这些原文在短时间内重复出现，项目中只显示一次。",
            2=>"根据项目名称、上下文或手动选择归类。",
            _=>"每条原文只统计一次。涉及多个项目的消息，会在各项目里分别显示。"
        };
    }
    void UpdateReviewPanel(){
        var run=book.Review;
        ReviewCard.Visibility=Visible(run!=null);
        if(run==null)return;
        int n=run.Done(book),total=run.Total;
        int batches=book.Requests.Count(r=>r.Groups!=null&&run.Sent.Contains(r.Code));
        bool complete=n==total;
        ReviewTitle.Text=complete?(run.MissingOnly?"未归类复查完成":"历史整理完成"):reviewing?"Dot AI 正在整理":"历史整理已暂停";
        ReviewAmount.Text=$"{n} / {total} 条";
        ReviewFill.ScaleX=total>0?Math.Min(1,(double)n/total):0;
        ReviewCaption.Text=complete?$"已核对 {batches} 批":slot!=run.Target?$"请切回登录 {SlotName(run.Target)}":
            selected!=null&&reviewing?"回聊天页继续":$"完成 {batches} / {run.Pages.Count} 批";
        ReviewAction.Content=complete?"查看结果":reviewing?selected!=null?"返回聊天":"暂停":"继续整理";
        if(!complete&&InFlight is {} waiting&&run.Sent.Contains(waiting.Code)){
            bool seen=book.Lines.Any(m=>m.Slot==slot&&m.Mine&&m.Body.StartsWith(waiting.Header,StringComparison.Ordinal));
            ReviewCaption.Text=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-waiting.Started>=150?"偏好设置 → AI 与隐私可核对":seen?$"第 {batches+1} 批 · {waiting.Keys.Count} 条":"检查输入框";
            ReviewTitle.Text=seen?"等待 Dot 回复":"本批尚未确认";
            if(!reviewing)ReviewAction.Content="接收后继续";
        }
        ReviewAction.IsEnabled=!dispatching;
        ReviewButton.Content=complete?(selected==AllRecords&&filter==3?"复查未归类":"重新分析"):reviewing?"暂停整理":run.MissingOnly?"继续复查":"继续整理";
        ReviewCard.ToolTip=complete?"本次整理完成。点「查看结果」核对各项目的消息归属。":"已完成的进度会自动保存。回到聊天页，保持输入框空闲即可继续。";
    }
    void CardAction(object sender,RoutedEventArgs e){
        if(book.Review is {} r&&r.Done(book)==r.Total){if(r.MissingOnly)ShowUnsorted(sender,e);else ShowAll(sender,e);}
        else if(reviewing&&selected!=null)ChangePage(null);
        else ReviewAll(sender,e);
    }
}
