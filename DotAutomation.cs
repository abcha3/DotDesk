using System.Text.Json;
using System.Windows;
namespace DotDesk;

public partial class DotWindow {
    string pageScope="";
    long readyAt;
    bool dispatching;
    void PauseForInput()=>readyAt=Environment.TickCount64+20000;
    bool EnabledHere=>slot>=0&&pageScope!=""&&book.AiRunning.Contains(slot)&&book.AiScopes.GetValueOrDefault(slot)==pageScope;
    DotRequest? InFlight=>book.Requests.LastOrDefault(r=>r.Origin==pageScope&&r.Slot==slot&&!r.Stopped&&r.Groups==null);
    void RefreshAI(string? note=null){
        UpdateReviewPanel();
        bool run=EnabledHere||ReviewHere;
        AiToggle.Content=run?"暂停整理":"启用 Dot AI";
        AiToggle.IsEnabled=!dispatching&&slot>=0;
        AiStatus.Text=note??(run?"Dot AI 正在等候":book.AiScopes.ContainsKey(slot)?"Dot AI 暂停或等待核对对话":"默认在本机归类，登录后可让 Dot 整理。");
        PauseAI.Visibility=Visible(run&&!ReviewHere&&(book.Review==null||book.Review.Done(book)>=book.Review.Total));
        PauseAI.Content=ReviewHere?book.Review!.Status(book)+" · 停止":AiStatus.Text+"  ·  暂停";
        PauseAI.IsEnabled=!dispatching;
    }
    void ToggleAi(object sender,RoutedEventArgs args){
        if(dispatching)return;
        if(reviewing){reviewing=false;RefreshAI();Label("本次重整已停止，原账号的自动整理设置不变。");return;}
        int owner=slot;
        string origin=pageScope;
        if(EnabledHere){
            book.AiRunning.Remove(owner);
            dirty=true;Persist();RefreshAI("已暂停 · 已发出的请求仍可返回");return;
        }
        if(origin==""||Browser==null||!DotPage.Allowed(Browser.Source)){
            Label("请先在右侧登录此账号，等主对话出现至少一条可识别的文字后再启用。");return;
        }
        var outstanding=InFlight;
        var warning=outstanding==null?"":"\n上一批送达或回复不确定。重新启用可能重复发送该批次。";
        if(MessageBox.Show(this,"在当前 Dot 主对话中启用自动整理？\n\n空闲时，DotDesk 会分批发送本对话已核对的待整理文字，含历史及已归类的项目消息，自动总结新增进展。每批最多 40 条、约 1.1 万字。请求与结果会出现在聊天中，可能消耗额度。含敏感信息时请勿启用。\n\n仅当前网页登录生效，设置会保留。切换后停止发送，可随时暂停。"+warning,
            "确认启用 Dot AI",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
        if(pageScope!=origin||owner!=slot||closed)return;
        if(outstanding!=null&&outstanding.Groups==null)outstanding.Stopped=true;
        book.AiRunning.Add(slot);book.AiScopes[slot]=origin;
        PauseForInput();Rebuild();RenderRows(false);
        if(!Persist())book.AiRunning.Remove(slot);
        RefreshAI();
    }
    void Suspended(string reason){
        if(!reviewing)book.AiRunning.Remove(slot);
        reviewing=false;
        dirty=true;Persist();
        RefreshAI("已暂停 · "+reason);Label("自动整理已暂停。请检查 Dot 对话和草稿，再决定是否重新启用。");
    }
    // Do not use simulated Enter, coordinates or a generic submit action.
    // Both passes verify the active room, last visible message, controls and exact text.
    static string ActionScript(string key,string prompt,bool click,bool manual=false){
        const string source="""
        ((key,value,click,manual)=>{
          if(location.origin!=='https://chatgpt.com'||!/^\/dots(\/|$)/.test(location.pathname))return 'off';
          const visible=e=>e&&e.getClientRects().length&&!e.closest('[hidden],[aria-hidden=true],.reply-chain-transcript,aside,nav');
          const rows=[...document.querySelectorAll('.message-row,[data-message-author-role][data-message-id]')].filter(visible);
          const last=rows.at(-1);
          if(last ? (last.querySelector('.message-body[data-message-id]')?.dataset.messageId||last.dataset.messageId)!==key
                  : !manual||key!==''||!visible(document.querySelector('.messages-scroll')))return 'room';
          if([...document.querySelectorAll('[role=dialog][aria-modal=true],[data-testid=stop-button]')].some(visible))return 'busy';
          const fields=[...document.querySelectorAll('.composer-wrap [contenteditable=true],.conversation-footer textarea,#prompt-textarea')].filter(visible);
          if(fields.length!==1)return 'missing';
          const field=fields[0], box=field.closest('.composer-wrap,.conversation-footer,form');
          if(!box||field.disabled||field.readOnly)return 'missing';
          if(last?.matches('[aria-busy=true],.streaming')||box.matches('[aria-busy=true]')||
             [...box.querySelectorAll('button')].some(b=>visible(b)&&/^(stop|stop generating|停止生成|停止回复|停止)$/i.test((b.ariaLabel||b.title||'').trim())))return 'busy';
          if(box.querySelector('img,video,audio,[data-file-id],[data-attachment-id],.attachment-preview,[data-testid*=attachment],.reply-preview')||
              (!click&&box.querySelector('[contenteditable=false]'))||
              (click&&[...box.querySelectorAll('[contenteditable=false]')].some(el=>!field.contains(el)||el.matches('[data-mention],[data-type=mention]')))||
              [...box.querySelectorAll('input[type=file]')].some(e=>e.files?.length))return 'draft';
          const norm=s=>s.replace(/\u00a0/g,' ').replace(/\r/g,'').replace(/\n+/g,'\n').trim();
          const text=()=>norm(field.value??field.innerText??'');
          // innerText collapses runs of spaces in editors using white-space:normal.
          // Only tolerate that rendering difference when the DOM retains every space.
          const matches=()=>{
            const expected=norm(value), actual=text();
            if(actual===expected)return true;
            return manual&&field.isContentEditable&&actual===expected.replace(/ +/g,' ')&&
              norm(field.textContent).replace(/\n/g,'')===expected.replace(/\n/g,'');
          };
          const buttons=[...box.querySelectorAll('button')].filter(b=>visible(b)&&(
             b.dataset.testid==='send-button'||b.classList.contains('send-button')||
             /^(send|send message|send prompt|发送|发送消息|传送|傳送訊息)$/i.test((b.ariaLabel||b.title||'').trim())));
          if(!click){
            if(text()!==''||(!manual&&Date.now()-(window.dotDeskInputAt||0)<20000))return 'draft';
            field.focus();
            if(text()!==''||!document.execCommand('insertText',false,value)||!matches())return 'failed';
            return 'prepared';
          }
          if(buttons.length!==1)return 'button-'+buttons.length;
          if(!matches()||document.activeElement!==field||buttons[0].disabled||buttons[0].getAttribute('aria-disabled')==='true')return 'changed';
          buttons[0].click();return 'clicked';
        })(
        """;
        return source+JsonSerializer.Serialize(key)+","+JsonSerializer.Serialize(prompt.Replace("\r\n","\n"))+","+(click?"true":"false")+","+(manual?"true":"false")+")";
    }
    async Task TickAi(List<DotLine> page){
        if(Waiting!=null||ProjectOpen&&(!string.IsNullOrWhiteSpace(MessageInput.Text)||reviewing))return;
        if(reviewing&&!ReviewHere){RefreshAI("重整暂停，等待原账号");return;}
        if(!reviewing&&book.Review is {} paused&&paused.Target==slot&&paused.Done(book)<paused.Total){
            RefreshAI("重整已暂停，在全部记录里继续");return;
        }
        if(!EnabledHere&&!ReviewHere||closed||dispatching){RefreshAI();return;}
        var run=ReviewHere?book.Review:null;
        if(run!=null&&run.Done(book)==run.Total){
            reviewing=false;RefreshAI();Label(run.Status(book)+"。"+memory.Coverage());return;
        }
        if(InFlight is DotRequest waiting){
            if(run!=null&&run.Sent.Contains(waiting.Code)){
                RefreshAI("等待本批回复");
                if(DateTimeOffset.UtcNow.ToUnixTimeSeconds()-waiting.Started>=150)
                    Label("未收到完整结果。请先核对网页，再到「偏好设置与数据管理 → AI 与隐私」选择重试或取消。");
            }
            else if(DateTimeOffset.UtcNow.ToUnixTimeSeconds()-waiting.Started>=150)Suspended("未收到有效结果");
            else RefreshAI($"等待 Dot 回复 · {waiting.Keys.Count} 条");
            return;
        }
        if(backfill!=null&&run==null){RefreshAI("Dot AI · 等候历史补收");return;}
        if(!Accounts.IsEnabled||PreviewPanel.Visibility==Visibility.Visible||page.Count==0)return;
        int left=run!=null?run.Total-run.Done(book):DotOrganizer.Pending(book,slot,pageScope).Count;
        var notes=run==null?IncrementalMemory.PendingNotes(book,slot,pageScope):[];
        if(left==0&&notes.Count==0){RefreshAI("Dot AI · 暂无待整理文字");return;}
        RefreshAI($"Dot AI · 待整理 {left+notes.Count} 条");
        if(Environment.TickCount64<readyAt||page[^1].Mine||!testing&&WindowState==WindowState.Minimized)return;
        var view=Browser;
        if(view==null||!HasDestination(view))return;
        var plan=run!=null?run.Next(book):left>0?DotOrganizer.Plan(book,slot,pageScope):IncrementalMemory.PlanNotes(book,slot,pageScope);
        if(plan==null)return;
        var (request,prompt)=plan.Value;
        bool Same()=>!closed&&(!ProjectOpen||string.IsNullOrWhiteSpace(MessageInput.Text))&&slot==request.Slot&&view==Browser&&(run==null?EnabledHere:ReviewHere)&&pageScope==request.Origin&&HasDestination(view);
        async Task<string?> Act(bool click){
            string script=ActionScript(page[^1].Key,prompt,click);
            if(testing)script=script.Replace("location.origin!=='https://chatgpt.com'||!/^\\/dots(\\/|$)/.test(location.pathname)","location.href!=='about:blank'");
            return JsonSerializer.Deserialize<string>(await view.ExecuteScriptAsync(script));
        }
        dispatching=true;Accounts.IsEnabled=false;AiToggle.IsEnabled=false;
        try{
            var step=await Act(false);
            if(!Same())return;
            if(step is "draft" or "busy" or "room"){
                RefreshAI("Dot AI · 等候空闲和空白输入框");
                if(run!=null)Label("重新分析等待网页空闲 · "+step);
                PauseForInput();return;
            }
            if(step!="prepared"){Suspended("未确认输入框或发送按钮");Label("未发出 · "+step);return;}
            request.Phase="已准备";
            run?.Sent.Add(request.Code);
            book.Requests.Add(request);dirty=true;
            if(!Persist()){Suspended("存档失败，未发送");return;}
            await Task.Delay(450);
            if(!Same())return;
            var outcome=await Act(true);
            if(outcome!="clicked"){Suspended("内容变动，未确认发送");Label("请核对输入框中的整理请求。内容无误时可手动发送，收到回复后继续整理。");return;}
            request.Phase="已点击";dirty=true;Persist();
            RefreshAI($"等待 Dot 回复 · {request.Keys.Count} 条");
            PauseForInput();
        }catch(Exception){
            if(!closed)Suspended("页面状态改变");
        }finally{
            dispatching=false;
            if(!closed){Accounts.IsEnabled=true;AiToggle.IsEnabled=true;}
        }
    }
}
