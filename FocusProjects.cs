using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace DotDesk;

// A message can contain several status reports. Keep its source intact and
// derive project-specific excerpts for display, search and continuation only.
public sealed record FocusProject(string Key,string Title,string Subtitle,string Glyph,string Ink,string Tint,string Names,string Signals){
    public Regex Alias {get;}=new(Names,RegexOptions.IgnoreCase|RegexOptions.Compiled);
    public Regex Hint {get;}=new(Signals,RegexOptions.IgnoreCase|RegexOptions.Compiled);
}
public static class FocusProjects {
    public static readonly FocusProject[] All=[];
    public static FocusProject? Get(string key)=>All.FirstOrDefault(x=>x.Key==key);
    public static string Canonical(string name)=>All.FirstOrDefault(p=>p.Alias.IsMatch(name))?.Key??"";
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
