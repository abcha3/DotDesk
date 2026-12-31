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
        var delayed=new ProjectPost{Slot=1,Folder=folder};
        book.Posts.Add(delayed);
        var msg=delayed.Build("Demo","之前的约定","就按第二个");
        delayed.PayloadHash=ProjectPost.Fingerprint(msg);
        DotLine Echo(string id,string text)=>new(){Key=id,Mine=true,Body=text,Slot=1,Origin="render1"};
        delayed.PendingText="就按第二个";dirty=true;
        RefreshComposer();
        check(PendingPost.Visibility==System.Windows.Visibility.Visible&&PendingPost.Text.Contains("就按第二个")&&
            Persist()&&DotBook.Load(FileName).Posts.Last().PendingText=="就按第二个","unconfirmed send is visible and persisted without being a delivered row");
        var temp=Echo("client-id",msg);
        check(!MergeLateReplies(1,[Echo("bad",msg+"x")])&&!MergeLateReplies(2,[Echo("wrong-slot",msg)])&&delayed.Echo=="","wrong account or changed payload never confirms delivery");
        book.Drafts[folder]="新账号的草稿";
        check(MergeLateReplies(1,[temp])&&temp.Locked&&temp.Folder==folder&&delayed.Echo==temp.Key&&book.Drafts[folder]=="新账号的草稿","switch before first echo binds original project without clearing new draft");
        RefreshComposer();
        check(PendingPost.Visibility==System.Windows.Visibility.Collapsed&&delayed.PendingText=="","late echo removes pending status");
        var initial=IncrementalMemory.Build(book,[temp],folder,0)!;
        book.KnownRevisions["0|"+folder]=initial.Included;
        var server=Echo("server-id",msg.Replace("\n","  "));
        server.Origin="render2";
        var answer=new DotLine{Key="later-reply",Body="已采用第二个方案",Slot=1,Origin="render2"};
        check(MergeLateReplies(1,[server,answer])&&answer.Locked&&answer.Folder==folder&&
            delayed.Echo==server.Key&&delayed.Finished,"server ID and whitespace changes still route late reply");
        Rebuild();
        var pair=memory.Display.Where(m=>m.Key==temp.Key||m.Key==server.Key||m.Key==answer.Key).ToList();
        var delta=IncrementalMemory.Build(book,pair,folder,0);
        check(pair.Count==2&&pair.Count(m=>m.Mine)==1&&delta is {Count:1}&&delta.Text.Contains(answer.Body)&&
            !delta.Text.Contains("就按第二个"),"two render segments show one question and carry only its new answer");
        check(!RouteProjectPosts(1,[temp,server,answer]),"repeated client and server echoes are idempotent");
        answer.Folder="manual";answer.Manual=true;
        RouteProjectPosts(1,[server,answer]);
        check(answer.Folder=="manual","manual correction survives another capture");
        await web.ExecuteScriptAsync("""
            const wrapper=document.createElement('article');wrapper.className='message-row';
            wrapper.innerHTML='<div class="message-body" data-message-author-role="user" data-message-id="nested"><div class="message-text">继续</div></div>';
            document.body.appendChild(wrapper);
            """);
        await Capture();
        check(book.Lines.Any(m=>m.Key=="nested"&&m.Mine),"nested web author role still recognized as user");
        ProjectCarryToggle.IsChecked=true;
        ToggleProjectCarry(this,new System.Windows.RoutedEventArgs());
        var beforePreview=CarryFor(folder)!;
        check(beforePreview!=null&&Attachment.Visibility==System.Windows.Visibility.Visible&&RemoveBackground.Visibility==Attachment.Visibility,"preview and remove actions visible");
        previewed=(folder,slot,beforePreview!.Remaining());
        var count=await web.ExecuteScriptAsync("outbox.length");
        book.Lines.Add(new(){Key="changed-after-preview",Slot=1,Folder=folder,Locked=true,Body="新进展"});
        Rebuild();MessageInput.Text="继续";await SendProject();
        check(await web.ExecuteScriptAsync("outbox.length")==count&&MessageInput.Text=="继续"&&Delivery.Text.Contains("预览后"),"changed preview pauses send and retains draft");
        var source=views[1]!;
        var loaded=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        source.NavigationCompleted+=(_,args)=>loaded.TrySetResult(args.IsSuccess);
        source.NavigateToString("""
            <html><body>
            <article class="message-row self" data-message-id="server-id"><div class="message-text"></div></article>
            <article class="message-row" data-message-id="web-late"><div class="message-text">行程再推迟一天</div></article>
            <article class="message-row self" data-message-id="web-unrelated"><div class="message-text">另一项任务</div></article>
            </body></html>
            """);
        check(await loaded.Task.WaitAsync(TimeSpan.FromSeconds(12))&&source.Source.AbsoluteUri=="about:blank","offline late source B");
        await source.ExecuteScriptAsync("document.querySelector('.message-text').innerText="+JsonSerializer.Serialize(msg));
        await SendProject();
        check(await web.ExecuteScriptAsync("outbox.length==="+count+"+1&&outbox.at(-1).includes('行程再推迟一天')&&!outbox.at(-1).includes('另一项任务')&&outbox.at(-1).endsWith('继续')")=="true"&&
            !book.Lines.Any(m=>m.Key=="web-unrelated")&&CarryFor(folder)==null,"B webview late reply reaches A exactly once and excludes unrelated text "+Delivery.Text);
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
        var option=Add("一是渡轮，二是火车。token=hidden_sample");
        b.KnownRevisions["0|trip"].UnionWith([IncrementalMemory.Revision(change),IncrementalMemory.Revision(option)]);
        Add("临时无关任务",folder:"study");
        var decision=Add("就按第二个",mine:true);
        var shortPlan=IncrementalMemory.Build(b,b.Lines,"trip",0)!;
        check(shortPlan.Count==1&&shortPlan.Text.Contains("二是火车")&&!shortPlan.Text.Contains("hidden_sample")&&
            !shortPlan.Text.Contains("临时无关任务"),"ambiguous follow-up gets a short masked same-thread reference");
        decision.Origin="other";
        check(!IncrementalMemory.Build(b,b.Lines,"trip",0)!.Text.Contains("二是火车"),"reference never crosses conversations");
        for(int i=0;i<5;i++)Add(new string('长',900));
        var large=IncrementalMemory.Build(b,b.Lines,"trip",0)!;
        check(large.Compressed&&large.Text.Contains("最新用户要求：就按第二个")&&large.Text.Length<2200,"last user instruction survives long replies");
    }
}
