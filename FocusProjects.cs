using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace DotDesk;

// A message can contain several status reports. Keep its source intact and
// derive project-specific excerpts for display, search and continuation only.
public sealed record FocusProject(string Key,string Title,string Subtitle,string Glyph,string Ink,string Tint,string Names,string Signals){
    public Regex Alias {get;}=new(Names,RegexOptions.IgnoreCase|RegexOptions.Compiled);
    public Regex Hint {get;}=new(Signals,RegexOptions.IgnoreCase|RegexOptions.Compiled);
}
public sealed class ProjectRule {
    public string Key {get;set;}="focus:"+Guid.NewGuid().ToString("N");
    public string Title {get;set;}="";
    public string Aliases {get;set;}="";
    public string Previous {get;set;}="";
    public string Keywords {get;set;}="";
    public bool Pinned {get;set;}=true;
    public bool Archived {get;set;}
    public bool LocalOnly {get;set;}
    internal static string[] Split(string words)=>words.Split([',','，','、',';','；','\n'],StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
    internal bool Valid=>(Key.StartsWith("focus:")||Key.StartsWith("topic:")||Key.StartsWith("dotai:"))&&Key.Length<=80&&!string.IsNullOrWhiteSpace(Title)&&Title.Length<=40&&
        Title.IndexOfAny(['\\','/','\r','\n','【','】',',','，','、',';','；'])<0&&Title!="未分类"&&Title!="未归类"&&Aliases.Length<=300&&Keywords.Length<=300&&Previous.Length<=2000;
}
public static class FocusProjects {
    public static FocusProject[] All {get;private set;}=[];
    public static void Configure(IEnumerable<ProjectRule> rules){
        static string Pattern(string terms){
            var words=ProjectRule.Split(terms).Select(Regex.Escape).ToArray();
            return words.Length==0?"(?!)":string.Join("|",words);
        }
        All=rules.Select(r=>new FocusProject(r.Key,r.Title,r.Aliases,System.Globalization.StringInfo.GetNextTextElement(r.Title),
            "#236357","#DFF3EB",Pattern(r.Title+"，"+r.Aliases+"，"+r.Previous),Pattern(r.Keywords))).ToArray();
    }
    public static FocusProject? Get(string key)=>All.FirstOrDefault(x=>x.Key==key);
    public static string Canonical(string name)=>All.FirstOrDefault(p=>p.Title.Equals(name,StringComparison.OrdinalIgnoreCase))?.Key??Match(name);
    public static string Match(string body){
        var hits=All.Where(p=>p.Alias.IsMatch(body)).Take(2).ToArray();
        if(hits.Length==0)hits=All.Where(p=>p.Hint.IsMatch(body)).Take(2).ToArray();
        return hits.Length==1?hits[0].Key:hits.Length>1?"!":"";
    }
    public static bool Notice(string value)=>Regex.IsMatch(value,@"^(?:I.ve reached the daily dots limit|You.ve reached your .*limit|已达到.{0,15}限额|已用完.{0,15}额度)",RegexOptions.IgnoreCase);
    public static string FollowUp(List<DotLine> rows,int i)=>"";
    public static Dictionary<string,string>? Extract(string text,bool mine)=>null;
    public static string SharedExcerpt(string text,string folder)=>"这条消息涉及多个项目。";
    public static string Snippet(DotLine line)=>TextUtil.One(line.Content,78);
}
public sealed partial class ProjectMemory {
    public string Coverage()=>$"共 {Display.Count} 条记录，已归类 {Display.Count(m=>m.Folder!="")} 条，未归类 {Display.Count(m=>m.Folder=="")} 条。";
    public bool FocusMode {get;private set;}
    public List<DotLine> Display {get;}=[];
    void AddExcerpts(DotLine row,Dictionary<string,string> parts){
        foreach(var (key,text) in parts){
            Display.Add(new DotLine{Body=text,Mine=row.Mine,Slot=row.Slot,Key=row.Key,Sent=row.Sent,Origin=row.Origin,
                ProjectName=Labels[key],Folder=key,Source=row,Automatic=true});
        }
    }
}
