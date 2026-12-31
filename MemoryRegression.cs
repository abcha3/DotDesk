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
        await web.ExecuteScriptAsync("""
            appendRow('picture',false,'');
            const cv=document.createElement('canvas');cv.width=cv.height=96;
            const pic=new Image(96,96);pic.src=cv.toDataURL();
            document.querySelector('[data-message-id="picture"]').append(pic);
            """);
        for(int i=0;i<30;i++){
            await Task.Delay(50);
            await Capture();
            if(book.Lines.Any(m=>m.Key=="picture"&&m.Pictures.Any()))break;
        }
        check(book.Lines.Any(m=>m.Key=="picture"&&m.Body=="[图片]"&&m.Pictures.Any()),"image-only message decoded");
        var turn=new ProjectPost{Slot=1,Folder=folder,Echo="lateQ"};
        book.Posts.Add(turn);
        check(MergeLateReplies(1,[new(){Key="lateQ",Body=turn.Build("Demo","","go"),Mine=true},
            new(){Key="lateA",Body="late answer"},new(){Key="unrelated",Mine=true,Body="private"}])
            &&turn.Finished&&!book.Lines.Any(m=>m.Key=="unrelated")&&
            IncrementalMemory.Build(book,book.Lines,folder,0)!.Text.Contains("late answer"),"late reply added to next handoff");
    }
}

internal static class MemoryRegression {
    public static void Run(Action<bool,string> check,string dir){
        var routes=new DotBook();
        var routeMemory=new ProjectMemory(routes,new Library());
        DotLine Step(string text,bool mine=true,int slot=0){
            var line=new DotLine{Slot=slot,Mine=mine,Origin="session",Key="s"+routes.Lines.Count,
                Sent=10000+routes.Lines.Count*2000,Body=text};
            routes.Lines.Add(line);return line;
        }
        var start=Step("演示记录");start.Folder="demo";start.Locked=true;
        var taskLine=Step("继续上次的任务");var reply=Step("已完成调整",false);
        var separate=Step("继续任务",true,1);
        routes.Requests.Add(new DotRequest{Origin="session",Slot=0,Keys=[taskLine.Key,reply.Key],Groups=[new AiGroup("未分类","",[1,2])]});
        routeMemory.Refresh();routeMemory.Refresh();
        check(taskLine.Folder=="demo"&&reply.Folder=="demo"&&separate.Folder=="","context restores missed instructions within account");
        var archive=new DotBook();
        DotLine Message(string key,string text,int slot=0,string origin="room",string folder=""){
            var m=new DotLine{Slot=slot,Origin=origin,Key=key,Body=text,Folder=folder,Mine=true,Locked=folder!=""};
            archive.Lines.Add(m);return m;
        }
        Message("start","before sample",folder:"demo");
        Message("foreign","other profile",1);Message("old","other room",origin:"old");
        Message("pending","需要再调整 token=private_value");
        Message("end","after sample",folder:"demo");
        Message("held","unchanged").Locked=true;
        var missing=HistoryReview.Missing(archive,0,"room",archive.Lines);
        var review=missing.Next(archive)!.Value;
        check(missing.Total==1&&review.Request.Keys.Single()=="pending"&&review.Prompt.Contains("before sample")&&
              review.Prompt.Contains("after sample")&&!review.Prompt.Contains("other profile")&&!review.Prompt.Contains("other room")&&
              !review.Prompt.Contains("private_value"),"review isolates account, origin and target IDs with masked context");
        var promptLine=Message("query",review.Prompt);
        var result=Message("response",JsonSerializer.Serialize(new{batch=review.Request.Code,
            groups=new[]{new{project="春游笔记",ids=new[]{1},summary="检查调整结果"}}}));
        result.Mine=false;
        archive.Requests.Add(review.Request);missing.Sent.Add(review.Request.Code);
        var routed=new ProjectMemory(archive,new Library());

        DotOrganizer.Receive(archive,0,"room");
        routed.Refresh();
        var target=archive.Lines.Single(m=>m.Key=="pending");
        check(missing.Done(archive)==1&&missing.Next(archive)==null&&promptLine.Service&&result.Service&&
            routed.Labels.GetValueOrDefault(target.Folder)=="春游笔记"&&archive.Lines[0].Folder=="demo",
            "review answer applied once without changing reference rows");
        target.Folder="manual";target.Locked=true;routed.Refresh();
        check(target.Folder=="manual","manual change wins after review");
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
