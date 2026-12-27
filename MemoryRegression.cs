using System.IO;
using System.Text.Json;

namespace DotDesk;

public partial class DotWindow {
    async Task TestSummaryCycle(Action<bool,string> check){
        var web=Browser!;
        if(!testing||web.Source.AbsoluteUri!="about:blank"||slot!=0||pageScope=="")throw new InvalidOperationException();
        var folder=selected!;
        var lines=book.Lines.Where(m=>m.Slot==slot&&m.Origin==pageScope).ToList();
        var last=lines.Last();
        // Synthetic source messages and a simulated Dot answer, never a signed-in page.
        book.Lines.Insert(book.Lines.IndexOf(last),new DotLine{Folder=folder,Key="fixtureAI",Origin=pageScope,
            Body="新批次决定：必须保留收据。"+new string('例',3400),Slot=slot,Locked=true});
        book.AiScopes[slot]=pageScope;book.AiRunning.Add(slot);
        Rebuild();
        await web.ExecuteScriptAsync("window.dotDeskInputAt=0");
        var before=book.Requests.Count;
        MessageInput.Text="未发送草稿";readyAt=0;
        await TickAi(lines);
        check(book.Requests.Count==before,"draft prevents background summary");
        MessageInput.Clear();
        readyAt=0;
        await TickAi(lines);
        var req=InFlight;
        check(req!=null&&req.NoteFolder!=""&&req.Keys.Count>0,"idle summary posted to simulated Dot "+AiStatus.Text);
        var response=JsonSerializer.Serialize(new{batch=req!.Code,groups=new[]{new{project="本批进度",ids=Enumerable.Range(1,req.Keys.Count),summary="本轮保留原始凭据"}}});
        await web.ExecuteScriptAsync("appendRow('summaryReply',false,"+JsonSerializer.Serialize(response)+")");
        await Capture();
        check(req.Groups!=null&&InFlight==null&&book.Lines.Last().Service,"received summary excluded from chat");
        var prepared=IncrementalMemory.Build(book,memory.Display,req.NoteFolder,2);
        check(prepared!=null&&prepared.HasNotes&&prepared.Text.Contains("本轮保留原始凭据")&&prepared.Text.Contains("必须保留收据"),"next target gets Dot summary and key evidence");
        book.AiRunning.Remove(slot);
    }
}

internal static class MemoryRegression {
    public static void Run(Action<bool,string> check,string dir){
        var b=new DotBook();
        DotLine Add(string text,int slot=1,string folder="trip",bool mine=false){
            var row=new DotLine{Slot=slot,Origin="room",Key="k"+b.Lines.Count,Body=text,Folder=folder,Locked=true,Mine=mine};
            b.Lines.Add(row);
            return row;
        }
        Add("旅行目标：节省开支，必须保留原票。",mine:true);
        for(int i=0;i<15;i++)Add("调研"+i+new string('文',460));
        Add("已确认预算 3500 元，密码：secret_sample。");
        Add("下一步：核实船期。");
        Add("书房资料",folder:"study");Add("目标账号已有内容",0);
        var first=IncrementalMemory.Build(b,b.Lines,"trip",0)!;
        check(first.Compressed&&!first.HasNotes&&first.Text.Contains("原票")&&first.Text.Contains("3500")&&first.Text.Contains("船期")&&!first.Text.Contains("secret_sample"),"offline fallback keeps key facts and masks secret");
        check(IncrementalMemory.PlanNotes(b,1,"room")==null,"no AI without activation");
        b.AiRunning.Add(1);b.AiScopes[1]="room";
        var batch=IncrementalMemory.PlanNotes(b,1,"room")!.Value;
        var req=batch.Request;
        check(req.Keys.Count==18&&!batch.Prompt.Contains("目标账号")&&!batch.Prompt.Contains("书房")&&!batch.Prompt.Contains("secret_sample"),"summary input isolated by source, conversation and project");
        check(DotOrganizer.Decode(req,"{}")==null&&IncrementalMemory.Build(b,b.Lines,"trip",0)!.Text==first.Text,"invalid reply keeps fallback");
        var answer=JsonSerializer.Serialize(new{batch=req.Code,groups=new[]{new{project="本批进度",ids=Enumerable.Range(1,18),summary="模拟摘要：船票待核实。"}}});
        req.Groups=DotOrganizer.Decode(req,answer);
        b.Requests.Add(req);
        check(IncrementalMemory.PlanNotes(b,1,"room")==null,"no extra request for small changes");
        var brief=IncrementalMemory.Build(b,b.Lines,"trip",0)!;
        check(brief.HasNotes&&brief.Text.Contains("模拟摘要")&&brief.Text.Length<1500,"AI summary plus evidence, characters "+first.Count+" rows -> "+brief.Text.Length);
        check(IncrementalMemory.PendingNotes(b,1,"room").Count==1,"completed source batch not queued twice");
        b.KnownRevisions["0|trip"]=brief.Included;
        var path=Path.Combine(dir,"memory-test.dat");
        Directory.CreateDirectory(dir);b.Save(path);b=DotBook.Load(path);
        check(IncrementalMemory.Build(b,b.Lines,"trip",0)==null,"restart remembers confirmed A revisions");
        check(IncrementalMemory.Build(b,b.Lines,"trip",2) is {Count:19} third&&third.Included.Count==19,"fresh C receives 18 B and one A revisions");
        var change=Add("更正：预约取消");
        var next=IncrementalMemory.Build(b,b.Lines,"trip",0)!;
        check(next.Count==1&&next.Text.Contains("预约取消")&&!next.Text.Contains("模拟摘要"),"delta excludes old summary");
        b.KnownRevisions["0|trip"].UnionWith(next.Included);
        change.Body="更正：预约延期";
        check(IncrementalMemory.Build(b,b.Lines,"trip",0)?.Count==1,"same ID with edited body counts as new");
        check(IncrementalMemory.Build(b,b.Lines,"trip",1)?.Count==1,"reverse direction excludes local source");
    }
}
