using System.Windows;

namespace DotDesk;

public partial class DotWindow {
    async Task CheckAccountCarry(Action<bool,string> check){
        var web=Browser!;
        MemoryRegression.Run(check,root);
        if(!testing||web.Source.AbsoluteUri!="about:blank")throw new InvalidOperationException();
        string Folder(string title)=>Tasks.Items.Cast<TaskRow>().Single(t=>t.Title==title).Folder;
        var x=Folder("海岸手记");
        var y=Folder("咖啡工坊");
        void Add(string folder,string text)=>book.Lines.Add(new DotLine{
            Slot=1,Body=text,Key=Guid.NewGuid().ToString(),Folder=folder,Locked=true});
        void Enable(bool value){
            ProjectCarryToggle.IsChecked=value;
            ToggleProjectCarry(this,new RoutedEventArgs());
        }
        Add(x,"渡轮改到早班");Add(y,"只用浅烘焙");Add(x,"码头改在东岸");
        Rebuild();ChangePage(x);
        check(book.PendingCarry==null,"new install does not transfer implicitly");
        ChangePage(null);Enable(true);
        await Open(1);await Open(0);
        ChangePage(x);
        var plan=CarryFor(x);
        check(plan?.Sources=="B"&&plan.Text.Contains("码头改在东岸"),"select after B to A");
        ChangePage(y);
        check(CarryFor(y)?.Text.Contains("只用浅烘焙")==true,"other project has its own transfer");
        ChangePage(x);
        check(CarryFor(x)?.Id==plan!.Id&&Persist()&&DotBook.Load(FileName).ParkedTransfers.Count==1,"restore and persist both plans");
        MessageInput.Text="继续行程";await SendProject();
        check(await web.ExecuteScriptAsync("outbox.length===4&&outbox[3].includes('渡轮改到早班')&&outbox[3].includes('码头改在东岸')&&!outbox[3].includes('只用浅烘焙')&&outbox[3].endsWith('继续行程')")=="true","only selected history on first turn "+Delivery.Text);
        await web.ExecuteScriptAsync("appendRow('answer4',false,'好')");await Capture();
        ChangePage(y);ChangePage(x);
        check(CarryFor(x)==null&&book.DeliveredHistory.Count==1,"delivery recorded");
        MessageInput.Text="继续";await SendProject();
        check(await web.ExecuteScriptAsync("outbox.length===5&&!outbox[4].includes('码头改在东岸')")=="true","no duplicate");
        await web.ExecuteScriptAsync("appendRow('answer5',false,'好')");await Capture();
        Add(x,"改为中午");Rebuild();
        check(CarryFor(x) is {Count:1} delta&&delta.Text.Contains("改为中午")&&!delta.Text.Contains("码头改在东岸"),"only the new B row is queued");
        MessageInput.Text="再确认";await SendProject();
        check(await web.ExecuteScriptAsync("outbox.length===6&&outbox[5].includes('改为中午')&&!outbox[5].includes('码头改在东岸')&&!outbox[5].includes('只用浅烘焙')")=="true","only delta reached simulated A");
        await web.ExecuteScriptAsync("appendRow('answer6',false,'好的')");await Capture();
        Add(x,"改为下午");Rebuild();
        RemoveAttachment(this,new RoutedEventArgs());Rebuild();
        check(CarryFor(x)==null,"skip persists");
        RetryHistory(this,new RoutedEventArgs());
        check(CarryFor(x) is {Full:true} full&&full.Text.Contains("码头改在东岸")&&await web.ExecuteScriptAsync("outbox.length===6")=="true","retry only prepares");
        Enable(false);ChangePage(y);
        check(book.PendingCarry==null&&book.ParkedTransfers.Count==0,"disable clears pending");
        ChangePage(x);
        await TestSummaryCycle(check);
    }
}
