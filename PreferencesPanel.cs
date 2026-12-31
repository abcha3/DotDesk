using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;

namespace DotDesk;

public partial class DotWindow {
    bool replaced;
    void ShowPreferences(object sender,RoutedEventArgs args){
        if(managing||dispatching||!Accounts.IsEnabled||slot<0&&!testing){Label("请等待本次操作完成。");return;}
        managing=true;
        try{
            var window=SettingsWindow();
            window.ShowDialog();
        }finally{
            if(replaced){Close();}
            else {managing=false;RefreshComposer();RefreshAI();RefreshLink();PauseForInput();}
        }
    }
    Window Dialog(string title,double width,double height){
        var w=new Window{Title=title,Owner=this,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Width=Math.Min(SystemParameters.WorkArea.Width,width),Height=Math.Min(SystemParameters.WorkArea.Height,height),
            MinWidth=620,MinHeight=440,ShowInTaskbar=false,FontFamily=FontFamily,FontSize=14,UseLayoutRounding=true};
        w.Resources.MergedDictionaries.Add(Resources);
        w.SetResourceReference(BackgroundProperty,"Canvas");w.SetResourceReference(ForegroundProperty,"Ink");
        return w;
    }
    static TextBlock Caption(string text,double size=13,string ink="Muted"){
        var v=new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,FontSize=size,Margin=new(0,4,0,7)};
        v.SetResourceReference(ForegroundProperty,ink);return v;
    }
    bool ConfirmBackground(string folder,string text,bool preview=false){
        var w=Dialog(preview?"预览待发送的项目背景":"核对项目背景",720,570);
        var panel=new DockPanel{Margin=new(22)};
        var title=Caption($"「{memory.Labels.GetValueOrDefault(folder)}」  →  登录 {SlotName(slot)}   ·   {text.Length:N0} 字符",17,"Ink");
        DockPanel.SetDock(title,Dock.Top);panel.Children.Add(title);
        var buttons=new WrapPanel{Margin=new(0,14,0,0)};
        var ok=new Button{Content="确认带入并发送",Style=(Style)FindResource("Green")};
        ok.Click+=(_,_)=>w.DialogResult=true;
        if(!preview)buttons.Children.Add(ok);
        buttons.Children.Add(new Button{Content=preview?"关闭预览":"返回编辑",IsCancel=true,Margin=new(10,0,0,0)});
        DockPanel.SetDock(buttons,Dock.Bottom);panel.Children.Add(buttons);
        panel.Children.Add(new TextBox{Text=text,IsReadOnly=true,VerticalContentAlignment=VerticalAlignment.Top,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,TextWrapping=TextWrapping.Wrap});
        w.Content=panel;return w.ShowDialog()==true;
    }
    void Reconfigure(){
        FocusProjects.Configure(book.Rules);
        memory=new ProjectMemory(book,sharedLibrary);

        choices.Clear();choices.AddRange(FocusProjects.All.Select(x=>new Project{Folder=x.Key,Label=x.Title}));
        choices.AddRange(sharedLibrary.Projects);
        ProjectTarget.Items.Clear();ProjectTarget.Items.Add("未分类");ProjectTarget.SelectedIndex=0;
        Rebuild();RenderRows(false);
    }
    void ClearTransfers(){
        previewed=null;
        book.PendingCarry=null;book.ParkedTransfers.Clear();attached.Clear();deliveryNotes.Clear();
        CancelDraft(this,new RoutedEventArgs());
    }
    void StopReview(bool retry){
        if(book.Review is not {} r)return;
        reviewing=false;
        foreach(var request in book.Requests.Where(x=>r.Sent.Contains(x.Code)&&x.Groups==null)){
            request.Stopped=true;request.Phase="已取消";
        }
        book.AiRunning.Remove(r.Target);
        if(!retry)book.Review=null;
        dirty=true;
    }
    Window SettingsWindow(){
        var w=Dialog("DotDesk Live  ·  偏好设置与数据管理",840,670);
        var layout=new DockPanel();
        layout.SetResourceReference(BackgroundProperty,"Canvas");w.Content=layout;
        var nav=new StackPanel{Width=176,Margin=new(14,22,14,14)};
        var rail=new Border{Child=nav};
        rail.SetResourceReference(BackgroundProperty,"Sidebar");
        DockPanel.SetDock(rail,Dock.Left);layout.Children.Add(rail);
        var name=Caption("DotDesk",22,"Ink");name.FontWeight=FontWeights.Bold;name.Margin=new(12,0,0,22);
        nav.Children.Add(name);
        var main=new DockPanel{Margin=new(24,18,20,16)};
        layout.Children.Add(main);
        var footer=new DockPanel{Margin=new(0,10,0,0)};
        var done=new Button{Content="完成",IsCancel=true,MinWidth=76};
        DockPanel.SetDock(done,Dock.Right);footer.Children.Add(done);
        var status=Caption("",12);
        footer.Children.Add(status);DockPanel.SetDock(footer,Dock.Bottom);main.Children.Add(footer);
        var content=new StackPanel{Margin=new(0,0,10,0)};
        var scroll=new ScrollViewer{Content=content,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        main.Children.Add(scroll);
        var sections=new[]{"通用","登录与备注","项目管理","AI 与隐私","数据与备份"};
        var tabs=new List<Button>();
        StackPanel card=null!;
        void Section(string label){
            card=new StackPanel();
            var border=new Border{Child=card,Padding=new(17,12,17,14),Margin=new(0,0,0,12),CornerRadius=new(10)};
            border.SetResourceReference(BackgroundProperty,"Card");
            var title=Caption(label,15,"Ink");title.FontWeight=FontWeights.SemiBold;
            card.Children.Add(title);content.Children.Add(border);
        }
        void Info(string text)=>card.Children.Add(Caption(text));
        void Notice(string text,bool error=false){status.Text=text;status.SetResourceReference(ForegroundProperty,error?"Danger":"Accent");}
        bool Ask(string text)=>MessageBox.Show(w,text,"确认操作",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes;
        WrapPanel Row(){var row=new WrapPanel();card.Children.Add(row);return row;}
        Button ActionButton(Panel row,string label,Action click,bool primary=false){
            var b=new Button{Content=label,Margin=new(0,5,8,2),Style=(Style)FindResource(primary?"Green":"Soft")};
            b.Click+=(_,_)=>{
                try{click();}
                catch(System.Security.Cryptography.CryptographicException){Notice("口令不正确、备份损坏或当前用户无法解密。",true);}
                catch(Exception ex){Notice(backfill!=null?"请先等待历史补收结束，或在快捷设置中停止补收。":ex is NewerFormatException?ex.Message:"操作未完成，请检查文件、磁盘空间和权限。"+ex.GetType().Name,true);}
            };
            row.Children.Add(b);return b;
        }
        TextBox Field(string label,string value,int max=40){
            Info(label);
            var t=new TextBox{Text=value,MaxLength=max,Margin=new(0,0,0,6)};
            t.SetResourceReference(BackgroundProperty,"Canvas");card.Children.Add(t);return t;
        }
        CheckBox Toggle(string label,bool value){
            var c=new CheckBox{Content=label,IsChecked=value,Margin=new(0,6,0,6)};
            card.Children.Add(c);return c;
        }
        bool SaveBook(){
            dirty=true;
            if(!Persist()){Notice("写入失败，请检查磁盘后重试。重启可能恢复原设置。",true);return false;}
            Notice("已保存到本机。");return true;
        }
        void Flush(){
            if(backfill!=null)throw new InvalidOperationException("补收中");
            if(!Persist())throw new IOException();
        }
        void General(){
            Section("外观");
            Info("主题颜色");
            var row=Row();
            for(int i=0;i<ThemeNames.Length;i++){
                int index=i;
                ActionButton(row,ThemeNames[i],()=>{SetColor(index,true);Page(0);Notice(prefError?"主题更改未保存。":"主题已更新。",prefError);},selectedTheme==i);
            }
            Info("项目消息和输入框字号");
            var font=new ComboBox{ItemsSource=Enumerable.Range(12,11),SelectedItem=prefs.Font,Width=100,Height=30,HorizontalAlignment=HorizontalAlignment.Left};
            card.Children.Add(font);
            Section("启动与浏览");
            var resume=Toggle("启动时打开上次使用的项目",prefs.Resume);
            var bounds=Toggle("记住窗口大小和位置",prefs.RememberWindow);
            var filterPref=Toggle("记住「全部记录」的分类筛选",prefs.KeepFilter);
            var actions=Row();
            ActionButton(actions,"保存偏好",()=>{
                prefs.Font=(int)font.SelectedItem;prefs.Resume=resume.IsChecked==true;
                prefs.RememberWindow=bounds.IsChecked==true;prefs.KeepFilter=filterPref.IsChecked==true;
                prefs.Filter=filter;ApplyFont();
                if(SavePrefs())Notice("界面偏好已保存。");else Notice("未能保存界面偏好。",true);
            },true);
            ActionButton(actions,"重置界面",()=>{
                if(!Ask("仅重置颜色、字号和窗口偏好。项目、登录和历史保持不变。"))return;
                prefs=new();SetColor(0,true);ApplyFont();Page(0);Notice(prefError?"偏好文件不可写，已保留原文件。":"界面偏好已重置。",prefError);
            });
        }
        void AccountsPage(){
            Section("登录环境");
            Info("A、B、C 各自保留网页登录。备注仅在本机显示。请为每个账号固定一个登录位置，并在发送前核对实际网页身份。");
            for(int i=0;i<3;i++){
                int pos=i;
                var text=Field($"登录 {(char)('A'+i)}   ·   {book.Lines.Count(l=>l.Slot==pos&&!l.Service)} 条记录",book.Nicknames.GetValueOrDefault(i,""),16);
                var row=Row();
                ActionButton(row,"保存备注",()=>{
                    book.Nicknames[pos]=text.Text.Trim();
                    if(book.Nicknames[pos]=="")book.Nicknames.Remove(pos);
                    if(SaveBook()&&slot>=0)ProfileButton.Content=$"当前登录 {SlotName(slot)}   ·   切换账号  ▾";
                });
            }
        }
        string? editKey=selected;
        void Projects(){
            Section("常用项目");
            var all=memory.Labels.Where(pair=>pair.Key.StartsWith("topic:")||pair.Key.StartsWith("dotai:")||pair.Key.StartsWith("focus:"))
                .Select(pair=>new{pair.Key,Title=pair.Value,Subtitle=FocusProjects.Get(pair.Key)?.Subtitle??""}).OrderBy(p=>p.Title).ToArray();
            var picker=new ComboBox{ItemsSource=all.Select(p=>p.Title+(IsArchived(p.Key)?"  ·  已归档":"")).Append("＋ 新增项目").ToList(),Height=34,
                SelectedIndex=editKey==null?all.Length:Math.Max(0,Array.FindIndex(all,p=>p.Key==editKey))};
            card.Children.Add(picker);
            var spec=all.ElementAtOrDefault(picker.SelectedIndex);
            var old=book.Rules.FirstOrDefault(r=>r.Key==spec?.Key);
            var title=Field("项目名称",spec?.Title??"");
            var aliases=Field("识别别名，用逗号分隔",old?.Aliases??spec?.Subtitle??"",300);
            var words=Field("补充关键词，用逗号分隔",old?.Keywords??"",300);
            var pin=Toggle("优先显示",old?.Pinned??true);
            var archive=Toggle("归档，隐藏在侧栏中，仍可搜索",old?.Archived??false);
            var local=Toggle("仅本机，禁止通过本工具发送该项目消息或历史",old?.LocalOnly??false);
            Info("改名保留项目编号、旧名、内置识别规则和草稿。仅本机限制依据识别结果生效，无法控制原网页或其他应用。");
            picker.SelectionChanged+=(_,_)=>{editKey=all.ElementAtOrDefault(picker.SelectedIndex)?.Key;Page(2);};
            var row=Row();
            ActionButton(row,"保存项目",()=>{
                var rule=new ProjectRule{Title=title.Text.Trim(),Aliases=aliases.Text.Trim(),Keywords=words.Text.Trim(),Pinned=pin.IsChecked==true,
                    Archived=archive.IsChecked==true,LocalOnly=local.IsChecked==true,Previous=old?.Previous??""};
                if(spec!=null){rule.Key=spec.Key;if(spec.Title!=rule.Title)rule.Previous=string.Join("，",ProjectRule.Split(rule.Previous+"，"+spec.Title).Distinct());}
                if(!rule.Valid||all.Any(x=>x.Key!=rule.Key&&x.Title.Equals(rule.Title,StringComparison.OrdinalIgnoreCase))){
                    Notice("请使用唯一名称，避免逗号、斜杠或保留名称。",true);return;
                }
                if(rule.LocalOnly||old?.LocalOnly==true){
                    if(!Ask("将暂停自动整理、清除待带入背景并取消未完成的复查。已发送的内容无法撤回。继续吗？"))return;
                    if(book.Review is {} r&&r.Done(book)<r.Total)StopReview(false);
                    book.AiRunning.Clear();ClearTransfers();
                }
                var previous=book.Rules.ToList();
                if(old!=null)book.Rules.Remove(old);
                book.Rules.Add(rule);book.Topics[rule.Key]=rule.Title;editKey=rule.Key;
                if(rule.Archived&&selected==rule.Key)ChangePage(null);
                Reconfigure();
                if(!SaveBook()&&old?.LocalOnly==true&&!rule.LocalOnly){
                    book.Rules=previous;book.Topics[old.Key]=old.Title;Reconfigure();
                }
                Page(2);
            },true);
            ActionButton(row,"新增项目",()=>{editKey=null;Page(2);});
        }
        void Privacy(){
            Section("自动整理");
            Info("按登录位置分别启用。请在主窗口「快捷设置与帮助」核对当前对话并启用 Dot AI。手动归类不参加自动摘要。");
            foreach(var id in book.AiRunning.ToArray()){
                ActionButton(Row(),"暂停登录 "+SlotName(id)+" 的自动整理",()=>{book.AiRunning.Remove(id);SaveBook();Page(3);});
            }
            var notes=Toggle("允许已启用的 Dot AI 总结新增项目消息",book.AllowNotes);
            var pictures=Toggle("保存网页可读取的图片缩略图",book.SavePictures);
            Section("跨号续聊");
            var carry=Toggle("发送时附上其他账号未交接的项目记录",book.AutoProjectCarry);
            var confirm=Toggle("带入背景前预览并确认发送",book.ConfirmTransfer);
            var web=Toggle("原网页换号时填入摘要",book.AutoCarry);
            Info(book.HasPrivate?"存在仅本机项目，已禁用原网页自动填入和跨号整段摘录。":"项目历史可能包含隐私。开启前请确认各账号允许共享。");
            ActionButton(Row(),"保存隐私设置",()=>{
                book.AllowNotes=notes.IsChecked==true;book.SavePictures=pictures.IsChecked==true;
                Carry.IsChecked=book.AutoCarry=web.IsChecked==true;
                book.ConfirmTransfer=confirm.IsChecked==true;
                ProjectCarryToggle.IsChecked=book.AutoProjectCarry=carry.IsChecked==true;
                if(!book.AutoProjectCarry)ClearTransfers();else PrepareCarry(slot);
                if(!SaveBook()){
                    Carry.IsChecked=book.AutoCarry=false;
                    ProjectCarryToggle.IsChecked=book.AutoProjectCarry=book.AllowNotes=false;
                    book.AiRunning.Clear();book.ConfirmTransfer=true;
                }
                Page(3);
            },true);
            if(book.Review is {} r&&r.Done(book)<r.Total){
                Section("未完成的复查");
                var req=book.Requests.LastOrDefault(x=>r.Sent.Contains(x.Code)&&x.Groups==null&&!x.Stopped);
                Info(r.Status(book)+"  ·  "+(req?.Phase??"已暂停")+"。请先打开原网页确认是否发出，防止重复扣费。");
                var row=Row();
                if(req!=null)ActionButton(row,"允许手动重试",()=>{
                    if(!Ask("原请求可能已经发出。确认放弃等待原回执？返回原对话点击继续整理才会重试。"))return;
                    StopReview(true);SaveBook();Page(3);
                });
                ActionButton(row,"取消未完成复查",()=>{
                    if(!Ask("保留已完成的分类，停止等待未完成的批次，同时暂停该登录的自动整理？"))return;
                    StopReview(false);SaveBook();Page(3);
                });
            }
        }
        void Storage(){
            Section("本机存档");
            Info(root);
            string Size(string path)=>File.Exists(path)?$"{new FileInfo(path).Length/1048576.0:F2} MB   ·   {File.GetLastWriteTime(path):yyyy-MM-dd HH:mm:ss}":"尚未写入";
            Info($"主对话   {Size(LocalStore.Db(FileName))}\n{Recovery.Describe(book)}");
            var copies=LocalStore.Copies(FileName).OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
            Info($"保留最近 7 天有运行记录的每日备份。手动备份和恢复前副本单独保留。共 {copies.Length} 份，{copies.Sum(f=>new FileInfo(f).Length)/1048576.0:F2} MB。");
            var row=Row();
            ActionButton(row,"立即备份",()=>{
                Flush();if(!SavePrefs()){Notice("界面偏好未能保存。",true);return;}LocalStore.Backup(FileName);
                Page(4);Notice("已保存并验证本机备份。");
            },true);
            ActionButton(row,"打开备份目录",()=>{
                Directory.CreateDirectory(LocalStore.BackupDir(FileName));
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(LocalStore.BackupDir(FileName)){UseShellExecute=true});
            });
            void Replace(DotBook data,bool portable=false){
                if(!Ask(Recovery.Describe(data)+"\n\n将先备份当前主对话，再替换数据并退出软件。恢复后请核对登录，按需重新开启自动整理和跨号功能。继续吗？"))return;
                Flush();
                if(portable){data.Profiles.Clear();data.AiScopes.Clear();}
                Recovery.Restore(FileName,data);replaced=true;w.Close();
            }
            if(copies.Length>0){
                var select=new ComboBox{ItemsSource=copies.Select(x=>"主对话   "+File.GetLastWriteTime(x).ToString("yyyy-MM-dd HH:mm:ss")+"   "+(x.Contains("-daily-")?"每日":x.Contains("-manual-")?"手动":"操作前")).ToArray(),SelectedIndex=0,Margin=new(0,12,0,6),Height=30};
                card.Children.Add(select);
                var restoreButtons=Row();
                ActionButton(restoreButtons,"验证并预览恢复",()=>{
                    var path=copies[select.SelectedIndex];
                    Replace(LocalStore.ReadDb(path));
                });
                ActionButton(restoreButtons,"只恢复界面偏好",()=>{
                    var path=copies[select.SelectedIndex]+".json";
                    if(!File.Exists(path)){Notice("请选择含界面偏好的主对话备份。",true);return;}
                    var saved=JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(path));
                    if(saved?.Version!=1)throw new NewerFormatException();
                    if(!Ask("替换界面偏好？不会影响聊天、项目和账号。"))return;
                    if(File.Exists(prefFile))File.Copy(prefFile,Path.Combine(LocalStore.BackupDir(FileName),"settings-"+Guid.NewGuid().ToString("N")+".json"));
                    prefs=saved;ApplyFont();SetColor(Math.Max(0,Array.IndexOf(ThemeIds,prefs.Theme)),true);
                    Notice(prefError?"偏好未能写入。":"界面偏好已恢复。",prefError);
                });
            }
            Section("换机迁移");
            Info("导出 Live 主对话和界面偏好，不含网页登录。输入至少 12 个字符的口令，遗失后无法恢复。可分别恢复记录与界面偏好。");
            var password=new PasswordBox{Height=32,Padding=new(8,4,8,4),MaxLength=256};
            card.Children.Add(password);
            var row2=Row();
            ActionButton(row2,"导出加密包",()=>{
                if(password.Password.Length<12){Notice("请输入至少 12 个字符的口令。",true);return;}
                var dialog=new SaveFileDialog{Filter="DotDesk Live 加密包|*.ddpack",FileName=$"DotDesk-Live-{DateTime.Now:yyyyMMdd-HHmm}.ddpack"};
                if(dialog.ShowDialog(w)!=true)return;
                if(!dialog.FileName.EndsWith(".ddpack",StringComparison.OrdinalIgnoreCase)){Notice("请使用 .ddpack 扩展名。",true);return;}
                Flush();
                var result=Portable.Encode(new(1,book,prefs),password.Password);
                Portable.Decode(result,password.Password);
                LocalStore.WriteFile(dialog.FileName,result);password.Clear();Notice("加密包已验证并导出。");
            });
            ActionButton(row2,"导入预览",()=>{
                var dialog=new OpenFileDialog{Filter="DotDesk Live 加密包|*.ddpack"};
                if(dialog.ShowDialog(w)!=true)return;
                var bundle=Portable.Decode(File.ReadAllBytes(dialog.FileName),password.Password);password.Clear();
                Page(4);Section("导入预览");
                if(bundle.Book is {} b){Info(Recovery.Describe(b));ActionButton(Row(),"恢复主对话",()=>Replace(b,true));}
                ActionButton(Row(),"恢复界面偏好",()=>{
                    if(!Ask("替换当前主题、字体和窗口偏好？"))return;
                    if(File.Exists(prefFile))File.Copy(prefFile,Path.Combine(LocalStore.BackupDir(FileName),"settings-"+Guid.NewGuid().ToString("N")+".json"));
                    prefs=bundle.Settings;ApplyFont();SetColor(Math.Max(0,Array.IndexOf(ThemeIds,prefs.Theme)),true);
                    Notice(prefError?"偏好未能写入。":"界面偏好已恢复。",prefError);
                });
                scroll.Dispatcher.BeginInvoke(new Action(scroll.ScrollToEnd));
            });
            Section("本机清理");
            Info("仅处理当前主对话数据库，保留设置、登录、旧存档和备份。网页内容以后可能重新收录。");
            var row3=Row();
            ActionButton(row3,"清理缩略图",()=>{
                if(!Ask("将先备份，清空当前缩略图并关闭后续收图。保留正文。继续吗？"))return;
                Flush();LocalStore.Backup(FileName,"before");
                foreach(var line in book.Lines)line.Thumbnails=[];
                book.SavePictures=false;RenderRows(false);SaveBook();Page(4);
            });
            ActionButton(row3,"清理主对话历史",()=>{
                if(!Ask("将移除当前所有 Dot 原文、缩略图、分类、摘要和交接进度，保留项目规则、草稿、账号备注、界面设置与备份。网页可能重新收录。继续预览吗？"))return;
                Replace(new DotBook{Drafts=book.Drafts,Rules=book.Rules,Nicknames=book.Nicknames,Profiles=book.Profiles,Active=book.Active,SavePictures=book.SavePictures,AllowNotes=book.AllowNotes,Topics=book.Topics});
            });
        }
        void Page(int index){
            content.Children.Clear();
            for(int i=0;i<tabs.Count;i++){
                tabs[i].SetResourceReference(BackgroundProperty,index==i?"Selected":"Sidebar");
                tabs[i].SetResourceReference(ForegroundProperty,index==i?"Accent":"Ink");
                tabs[i].FontWeight=index==i?FontWeights.Bold:FontWeights.Normal;
            }
            var heading=Caption(sections[index],21,"Ink");heading.FontWeight=FontWeights.Bold;heading.Margin=new(1,0,0,18);
            content.Children.Add(heading);
            switch(index){case 0:General();break;case 1:AccountsPage();break;case 2:Projects();break;case 3:Privacy();break;case 4:Storage();break;}
            scroll.ScrollToTop();
        }
        for(int i=0;i<sections.Length;i++){
            int index=i;
            var tab=ActionButton(nav,sections[i],()=>Page(index));
            tab.FontSize=14;tab.Padding=new(10,12,10,12);tabs.Add(tab);
        }
        Page(0);
        if(backfill!=null)Notice("正在补收历史。备份和恢复前请先停止补收。",true);
        return w;
    }
}
