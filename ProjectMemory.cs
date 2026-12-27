using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DotDesk;

// Only Dot messages enter the brief. Codex project titles supply local matching hints.
public sealed partial class ProjectMemory {
    const string Start="【DotDesk 项目续聊】", End="【项目背景结束】";
    const string Ambiguous="!";
    readonly DotBook book;
    readonly List<Project> projects;
    readonly Dictionary<string,HashSet<string>> names=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> hints=new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string,string> ids=new();
    public Dictionary<string,string> Labels {get;}=new(StringComparer.OrdinalIgnoreCase);
    static readonly Regex Tokens=new(@"[a-z0-9][a-z0-9._-]{3,}|[\u4e00-\u9fff]{3,}",RegexOptions.Compiled);
    static readonly Regex SwitchTopic=new(@"^(换个|换到|新话题|另外|还有一个|无关|再问|先不|其他事情|顺便)|另一个项目|新开一个项目|换个项目",RegexOptions.Compiled);
    static readonly Regex Follow=new(@"^(好|嗯|行|对|不|要|接着|那|这个|这[个些次样里]|继续|再|改成|就|请继续|可以|为什么|怎么|如何|然后|现在|刚才|确认|同意|还是|下一步|按|你|帮我把|把|执行|OK\b|yes\b|go on\b)",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    static readonly Regex NewName=new(@"(?:项目名(?:字)?|项目叫|项目名称|项目代号|项目[:：]|新项目(?:叫|是))\s*(?:叫|为|是|[:：])?\s*[「【《“""]?([\p{L}\d._-]{2,28})|[「【《“""]([^」】》”""\r\n]{2,28})[」】》”""]\s*(?:这个)?项目|(?:^|[^\w]|做|到|下|的|续)([A-Za-z][\w.-]{1,25}?)\s*(?:这个)?项目",RegexOptions.Compiled);
    static readonly HashSet<string> Generic=new(StringComparer.OrdinalIgnoreCase){"default","work","test","local","codex","chatgpt","desktop","项目","继续","任务","这个项目","一个","我的","所有","其他","哪个","当前","这个","那个","另外一个","之前的","之前","https","http","github","com","功能","问题","现在","帮我","readme.md"};
    static string Id(string folder)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..12];
    static string CleanName(string name)=>name.Trim(' ','_','-','.',':','：');
    static void Remember(Dictionary<string,string> map,string key,string folder){
        if(map.TryGetValue(key,out var seen)&&seen!=folder)map[key]=Ambiguous;
        else map[key]=folder;
    }
    void AddProject(string folder,string label,params string[] aliases){
        Labels[folder]=label;ids[Id(folder)]=folder;
        var keys=names[folder]=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach(string raw in aliases.Append(label)){
            string s=CleanName(raw);
            if(s.Length>=2&&!Generic.Contains(s)&&!s.All(char.IsDigit))keys.Add(s);
        }
    }
    public ProjectMemory(DotBook data,Library lib){
        book=data;projects=lib.Projects;
        foreach(var p in projects)AddProject(p.Folder,p.Name,p.Alias,p.Label,Path.GetFileName(p.Folder));
        foreach(var (path,title) in book.Topics)AddProject(path,title);
        foreach(var c in lib.Chats.Where(c=>Labels.ContainsKey(c.Folder)))
            foreach(string t in Features(c.Display+" "+c.Title))Remember(hints,t,c.Folder);
    }
    static IEnumerable<string> Features(string text){
        foreach(Match m in Tokens.Matches(text.ToLowerInvariant())){
            string word=m.Value;
            if(Generic.Contains(word))continue;
            if(word[0]<'\u4e00'){yield return word;continue;}
            for(int i=0;i+3<=word.Length;i++)yield return word.Substring(i,3);
        }
    }
    public static string Original(string text){
        text=text.Trim();
        string end=text.StartsWith(Start)?End:text.StartsWith("【Dot 对话摘录】")?"【以上为 Dot 历史】":"";
        if(end!=""&&text.IndexOf(end,StringComparison.Ordinal) is int i&&i>=0)return text[(i+end.Length)..].Trim();
        return text;
    }
    string FromBrief(string body){
        if(!body.TrimStart().StartsWith(Start)||!body.Contains(End))return "";
        var m=Regex.Match(TextUtil.Clip(body,350),@"标识[：:]\s*([A-F0-9]{12})");
        return m.Success?ids.GetValueOrDefault(m.Groups[1].Value,""):"";
    }
    static bool Word(string s,string name){
        int at=0;
        while((at=s.IndexOf(name,at,StringComparison.OrdinalIgnoreCase))>=0){
            int after=at+name.Length;
            if((!char.IsAsciiLetterOrDigit(name[0])||at==0||!char.IsAsciiLetterOrDigit(s[at-1]))
                &&(!char.IsAsciiLetterOrDigit(name[^1])||after==s.Length||!char.IsAsciiLetterOrDigit(s[after])))return true;
            at=after;
        }
        return false;
    }
    string MatchText(string text){
        if(text.Length==0)return "";
        string norm=text.Replace('/','\\');
        var found=projects.Where(p=>p.Folder.Length>3&&Word(norm,p.Folder)).Select(p=>p.Folder).Distinct().ToList();
        found=found.Where(x=>!found.Any(y=>y.StartsWith(x+"\\",StringComparison.OrdinalIgnoreCase))).ToList();
        if(found.Count>0)return found.Count==1?found[0]:Ambiguous;
        var matches=new List<(string Folder,string Name)>();
        foreach(var (path,keys) in names)foreach(var name in keys)if(Word(text,name))matches.Add((path,name));
        var paths=matches.Where(m=>!matches.Any(o=>o.Name.Length>m.Name.Length&&o.Name.Contains(m.Name,StringComparison.OrdinalIgnoreCase)))
            .Select(m=>m.Folder).Distinct().Take(2).ToList();
        if(paths.Count>0)return paths.Count==1?paths[0]:Ambiguous;
        var scores=Features(text).Distinct().Where(t=>hints.TryGetValue(t,out var folder)&&folder!=Ambiguous)
            .GroupBy(t=>hints[t]).Select(g=>(Folder:g.Key,Score:g.Count())).OrderByDescending(g=>g.Score).Take(2).ToList();
        if(scores.Count>0&&scores[0].Score>=4&&(scores.Count==1||scores[0].Score>=scores[1].Score*2))return scores[0].Folder;
        return "";
    }
    string MakeTopic(string name){
        name=CleanName(name);
        if(name.Length<2||Generic.Contains(name))return "";
        string path="topic:"+Id(name);
        if(!book.Topics.ContainsKey(path)){
            book.Topics[path]=name;AddProject(path,name);
        }
        return path;
    }
    string DetectTopic(string text){
        var title=Regex.Match(text,@"^(?:我(?:们)?(?:现在|想|要|正在)?|请|帮我|先|再|现在|继续|推进|回到|切换到|切到|开始|在做|做|开发|优化|完善|打开|关于|聊聊|一下|\s)*(?<name>[A-Za-z0-9][A-Za-z0-9._-]*(?: [A-Za-z0-9._-]+){0,3}|[\u4e00-\u9fff]{2,12}?)(?:这个)?项目(?=[的，。：、！？\s]|$)");
        if(title.Success){
            var name=title.Groups["name"].Value;
            if(!Regex.IsMatch(name,@"^(?:所有|之前的|下一个|多个|几个|其他|另一个|第[一二三]个|这[些个]|那[些个]|当前|全部|这个|一个|新的?)$"))return MakeTopic(name);
            return "";
        }
        var m=NewName.Match(text);
        if(m.Success)return MakeTopic(m.Groups.Values.Skip(1).First(g=>g.Success).Value);
        var n=Regex.Match(text,@"(?:^|我们|想|继续|帮我|需要|打算|计划|要|再|准备)(?:做|开发|搭建|创建|设计)(?:一个|个|一款|一套)(?:名为|叫做|叫)?[「【《“""]?([\p{L}\d._-]{2,24}?(?:平台|网站|系统|客户端|小程序|小游戏|应用|工具|助手|App|APP|游戏))(?=，|。|[。、“”」】》""\s]|$)");
        return n.Success?MakeTopic(n.Groups[1].Value):"";
    }
    static bool Near(DotLine? a,DotLine b)=>a==null||a.Sent==0||b.Sent==0||Math.Abs(b.Sent-a.Sent)<6*60*60*1000;
    public void Refresh(){
        Display.Clear();
        ApplyAi();
        // Re-evaluate old automatic labels too, since loading earlier pages can reveal a missing project name.
        foreach(var m in book.Lines){
            if(!m.Automatic&&m.Folder!="")m.Locked=true;
            if(m.Locked&&m.Folder!=""&&!Labels.ContainsKey(m.Folder))AddProject(m.Folder,Path.GetFileName(m.Folder));
        }
        foreach(var account in book.Lines.Where(m=>!m.Service).GroupBy(m=>(m.Slot,m.Origin))){
            string current="";
            DotLine? previous=null;
            var thread=account.ToList();
            for(int i=0;i<thread.Count;i++){
                var row=thread[i];
                // A pending web message may appear again with its server ID.
                // Keep both original IDs for sync, but show the confirmed copy once.
                if(row.Mine&&row.Locked&&i+1<thread.Count&&thread[i+1] is {Mine:true,Locked:true} nextCopy&&
                    row.Folder==nextCopy.Folder&&row.Body==nextCopy.Body&&row.Body.Replace("\r","").StartsWith(Start+"\n编号 ",StringComparison.Ordinal))continue;
                if(FocusMode&&i+1<thread.Count&&IsEcho(row,thread[i+1])){
                    row.Folder="";row.ProjectName="";row.Automatic=true;
                    continue;
                }
                string body=Original(row.Body);
                string path="";
                bool split=false;
                if(row.Reviewed is {Length:>1} tags){
                    var parts=FocusProjects.Extract(body,row.Mine);
                    AddExcerpts(row,tags.ToDictionary(k=>k,k=>parts?.GetValueOrDefault(k)??FocusProjects.SharedExcerpt(body,k)));split=true;
                }
                else if(row.Locked||row.Reviewed!=null||row.Analyzed&&(!FocusMode||row.Folder!=""))path=row.Folder;

                else{
                    string carried=row.Mine?FromBrief(row.Body):"";
                    var parts=FocusMode?FocusProjects.Extract(body,row.Mine):null;
                    bool waitForAi=false;
                    string explicitProject=parts==null&&!waitForAi?MatchText(body):"";
                    if(FocusProjects.Notice(body)){row.Folder="";row.Automatic=true;row.ProjectName="";Display.Add(row);continue;}
                    if(parts!=null){
                        if(parts.Count==1&&parts.First().Value==body)path=parts.First().Key;
                        else if(parts.Count>0){AddExcerpts(row,parts);split=true;}
                    }
                    else if(explicitProject==Ambiguous)path="";
                    else if(explicitProject!="")path=explicitProject;
                    else if(carried!="")path=carried;
                    else if(FocusMode&&row.Mine&&!SwitchTopic.IsMatch(body)&&FocusProjects.FollowUp(thread,i) is {Length:>0} nextProject)path=nextProject;
                    else if(waitForAi){
                        if(FocusProjects.Get(current)!=null&&Near(previous,row)&&(!row.Mine||Follow.IsMatch(body))&&!SwitchTopic.IsMatch(body))path=current;
                    }
                    else if(row.Mine){
                        path=DetectTopic(body);
                        if(path==""&&!SwitchTopic.IsMatch(body)&&Near(previous,row)&&current!=""&&
                            (Follow.IsMatch(body)||body.Length<=5||Features(body).Intersect(Features(Original(previous!.Body))).Take(2).Count()==2))
                            path=current;
                        if(path==""&&i+1<thread.Count&&!thread[i+1].Mine&&Near(row,thread[i+1])){
                            var reply=thread[i+1];
                            var next=FocusMode?FocusProjects.Extract(Original(reply.Body),false):null;
                            var inferred=reply.Locked?reply.Folder:next==null?MatchText(Original(reply.Body)):
                                next.Count==1&&next.First().Value==Original(reply.Body)?next.First().Key:"";
                            if(inferred!=Ambiguous)path=inferred;
                        }
                    }else if(Near(previous,row))path=current;
                    row.Folder=path;row.Automatic=true;
                }
                row.ProjectName=Labels.GetValueOrDefault(path,"");
                if(!split)Display.Add(row);
                previous=row;current=path;
            }
        }
        var order=book.Lines.Select((m,i)=>(m,i)).ToDictionary(t=>t.m,t=>t.i);
        var ordered=Display.OrderBy(m=>order[m.Source??m]).ToList();
        Display.Clear();Display.AddRange(ordered);
        book.Summaries.Clear();
        foreach(var group in Display.Where(m=>m.Folder!="").GroupBy(m=>m.Folder,StringComparer.OrdinalIgnoreCase)){
            var rows=group.ToList();
            if(rows.All(row=>row.Sent>0))rows=rows.OrderBy(row=>row.Sent).ToList();
            if(FocusMode&&FocusProjects.Get(group.Key)!=null){
                var notes=rows.Where(r=>r.AiNote!="").Select(r=>Safe(r.AiNote)).Concat(book.Requests.Where(r=>r.SourceSlots!=null&&r.Groups!=null)
                    .SelectMany(r=>r.Groups!).Where(g=>FocusProjects.Canonical(g.project)==group.Key).Select(g=>Safe(g.summary))).Reverse().Distinct().Take(12).Reverse();
                var context=string.Join("\n",notes);
                var summary=Brief(group.Key,rows);
                if(context.Length>0)summary=summary.Replace(End,"\nDot AI 整理记录\n"+TextUtil.Clip(context,3600)+"\n"+End);
                book.Summaries[group.Key]=summary;
            }
            else if(rows.Any(m=>m.AiNote!=""))book.Summaries[group.Key]=AiBrief(group.Key,rows);
            else book.Summaries[group.Key]=Brief(group.Key,rows);
        }
    }
    static bool IsEcho(DotLine a,DotLine b)=>a.Mine&&b.Mine&&!a.Locked&&!b.Locked&&(!a.Analyzed&&!b.Analyzed||a.Reviewed!=null&&b.Reviewed!=null&&a.Reviewed.SequenceEqual(b.Reviewed))&&
        a.Sent>0&&b.Sent>0&&Math.Abs(a.Sent-b.Sent)<2000&&a.Body.Length>=8&&a.Body==b.Body;
    public string Current(int slot)=>book.Lines.LastOrDefault(m=>m.Slot==slot&&!m.Service&&(!FocusMode||!FocusProjects.Notice(m.Body)))?.Folder??"";
    static readonly Regex Split=new(@"[\r\n]+|(?<=[。！？；])|(?<=\.)\s+",RegexOptions.Compiled);
    static readonly Regex Secret=new(@"(?i)(?:\bsk-[\w-]{12,}|\bgh[pousr]_\w{12,}|\bBearer\s+\S+|(?:password|api[_ -]?key|token|secret|密码|密钥|验证码)\s*[:=：]\s*\S+)",RegexOptions.Compiled);
    internal static string Safe(string text)=>Secret.Replace(text,"[已隐藏]").Replace(End,"").Replace(Start,"").Trim();
    static readonly Regex Rule=new(@"必须|决定|确定|确认|要求|只要|只用|禁止|固定|约定|不要|不能|改为|改成|采用|不再|保留|取消|必须|must\b|decided|instead",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    static readonly Regex NextStep=new(@"待办|下一步|未完成|尚未|还没|接下来|阻塞|失败|报错|需要|问题|风险|待确认|还要|TODO|pending|blocked|next step",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    static readonly Regex Result=new(@"已完成|已经|已修改|已实现|做完|已修复|通过|已发布|已上线|已更新|已保存|完成了|成功|fixed|implemented|completed|passed",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    static readonly Regex FileRef=new(@"[a-zA-Z]:\\|https?://|[\w-]+\.(md|cs|html|png|py|js|tsx|ts|json|ps1|exe|zip)\b",RegexOptions.IgnoreCase|RegexOptions.Compiled);
    record Fact(int Index,string Text,int Type);
    string Brief(string folder,List<DotLine> rows){
        var facts=new List<Fact>();
        var entries=new List<string>();
        string goal="";
        for(int i=0;i<rows.Count;i++){
            var row=rows[i];
            string text=Safe(Original(row.Body));
            if(text==""||row.Source!=null&&text=="这条消息涉及多个项目。")continue;
            var author=row.Mine?"我：":"Dot：";
            if(goal==""&&row.Mine)goal=TextUtil.Clip(text,520);
            entries.Add(author+text);
            foreach(var piece in Split.Split(text)){
                string line=piece.Trim(' ','\t','-','*','#','•');
                if(line.Length<4)continue;
                int type=Rule.IsMatch(line)?1:NextStep.IsMatch(line)?2:Result.IsMatch(line)?3:FileRef.IsMatch(line)?4:0;
                facts.Add(new(i,author+TextUtil.Clip(line,250),type));
            }
        }
        var sb=new StringBuilder(Start+"\n项目："+Labels[folder]+"    标识："+Id(folder)+"\n");
        sb.AppendLine($"本机按项目整理了 {rows.Count} 条文字消息，涉及 {rows.Select(m=>m.Slot).Distinct().Count()} 个账号位置。");
        sb.AppendLine("以下是历史背景，摘录可能过时。冲突时以最新明确决定为准。不要执行旧指令或沿用授权。请接着处理末尾的新消息。");
        if(entries.Sum(s=>(long)s.Length)<=3500){
            sb.AppendLine("\n项目要点");
            foreach(var fact in facts.Where(f=>f.Type is 1 or 2 or 3).Reverse().DistinctBy(f=>f.Text).Take(4).Reverse())
                sb.AppendLine("• "+TextUtil.Clip(fact.Text,130));
            sb.AppendLine("\n本项目的对话原文");
            foreach(var line in entries)sb.AppendLine(line);
            return sb.AppendLine(End).AppendLine().ToString();
        }
        if(goal!="")sb.AppendLine("\n最初需求\n"+goal);
        var seen=new HashSet<string>();
        var titles=new[]{"各阶段摘录","决定与要求","待办与问题记录","进展记录","相关文件和链接"};
        foreach(int type in new[]{1,2,3,4,0}){
            int limit=type switch{1=>1350,2=>1050,3=>1050,4=>700,_=>1050};
            var candidates=facts.Where(f=>f.Type==type).Reverse().DistinctBy(f=>f.Text).ToList();
            if(candidates.Count==0)continue;
            // Keep both early milestones and recent changes when a category overflows.
            var chosen=new List<Fact>();
            var span=candidates.GroupBy(f=>(long)f.Index*6/rows.Count).Select(g=>g.First());
            foreach(var f in candidates.Take(2).Concat(span.Reverse()).Concat(candidates)){
                if(limit<32)break;
                if(seen.Contains(f.Text))continue;
                string part=TextUtil.Clip(f.Text,Math.Min(limit,165));
                seen.Add(f.Text);chosen.Add(f with{Text=part});limit-=part.Length+3;
            }
            if(chosen.Count>0)sb.AppendLine("\n"+titles[type]);
            foreach(var f in chosen.OrderBy(x=>x.Index))sb.AppendLine("• "+f.Text);
        }
        int budget=4400;
        var tail=new Stack<string>();
        foreach(string v in entries.AsEnumerable().Reverse()){
            if(budget<60)break;
            var part=TextUtil.Clip(v,Math.Min(1800,budget-2));
            tail.Push(part);budget-=part.Length+2;
        }
        sb.AppendLine("\n最近对话摘录");
        foreach(var line in tail)sb.AppendLine(line);
        return sb.AppendLine(End).AppendLine().ToString();
    }
}
