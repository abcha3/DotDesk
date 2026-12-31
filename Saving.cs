using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;

namespace DotDesk;

// Capture mutable WPF state on the dispatcher. Workers only receive immutable
// snapshots. Nothing in the write queue waits for a dispatcher callback.
internal sealed class SaveQueue {
    Task tail=Task.CompletedTask;
    internal Task Enqueue(string path,Snapshot snapshot,bool drafts=false){
        tail=tail.ContinueWith(previous=>{
            _=previous.Exception;
            LocalStore.Save(path,snapshot,drafts);
        },CancellationToken.None,TaskContinuationOptions.None,TaskScheduler.Default);
        return tail;
    }
}
internal sealed class Preferences {
    public int Version {get;set;}=1;
    public int Font {get;set;}=15;
    public bool Resume {get;set;}=true;
    public bool RememberWindow {get;set;}=true;
    public bool Maximized {get;set;}
    public double X {get;set;}
    public double Y {get;set;}
    public double Width {get;set;}
    public double Height {get;set;}
    public int Filter {get;set;}
    public bool KeepFilter {get;set;}
    public string? Theme {get;set;}
}
public partial class DotWindow {
    bool managing,draftChanged,prefError,storeError;
    readonly SaveQueue saves=new();
    readonly DispatcherTimer draftTimer=new(){Interval=TimeSpan.FromMilliseconds(450)};
    Task<bool>? ongoing;
    Task? writing;
    Preferences prefs=new();
    string prefFile=>Path.Combine(root,"settings.json");
    void LoadPreferences(){
        try{
            if(LocalStore.Exists(prefFile)){
                var p=JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(prefFile))??throw new InvalidDataException();
                if(p.Version!=1)throw new NewerFormatException();
                prefs=p;
            }
        }catch{prefError=true;Warning();}
        var id=Array.IndexOf(ThemeIds,prefs.Theme);
        SetColor(id<0?ReadTheme(themePath):id,false);
        ApplyFont();
        draftTimer.Tick+=(_,_)=>{draftTimer.Stop();SaveSoon();};
    }
    void ApplyFont(){
        prefs.Font=Math.Clamp(prefs.Font,12,22);
        Resources["ChatSize"]=(double)prefs.Font;MessageInput.FontSize=MessageHint.FontSize=prefs.Font;
    }
    void RestoreBoundsFromPreferences(){
        if(!prefs.RememberWindow||prefs.Width<MinWidth||prefs.Height<MinHeight){
            if(SystemParameters.WorkArea.Width<1460)WindowState=WindowState.Maximized;
            return;
        }
        var area=SystemParameters.WorkArea;
        Width=Math.Min(prefs.Width,area.Width);Height=Math.Min(prefs.Height,area.Height);
        WindowStartupLocation=WindowStartupLocation.Manual;
        Left=Math.Clamp(prefs.X,area.Left,Math.Max(area.Left,area.Right-Width));
        Top=Math.Clamp(prefs.Y,area.Top,Math.Max(area.Top,area.Bottom-Height));
        if(prefs.Maximized)WindowState=WindowState.Maximized;
    }
    void SaveBounds(){
        if(prefs.RememberWindow&&RestoreBounds is {IsEmpty:false} rect){
            prefs.X=rect.X;prefs.Y=rect.Y;prefs.Width=rect.Width;prefs.Height=rect.Height;
            prefs.Maximized=WindowState==WindowState.Maximized;
        }
        SavePrefs();
    }
    bool SavePrefs(){
        try{
            if(prefError&&LocalStore.Exists(prefFile)){
                var old=JsonSerializer.Deserialize<Preferences>(File.ReadAllBytes(prefFile));
                if(old?.Version!=1)throw new NewerFormatException();
            }
            LocalStore.WriteFile(prefFile,JsonSerializer.SerializeToUtf8Bytes(prefs,new JsonSerializerOptions{WriteIndented=true}));
            prefError=false;Warning();return true;
        }catch{prefError=true;Warning();return false;}
    }
    void Warning(){
        SaveWarning.Visibility=Visible(prefError||storeError);
        WarningText.Text=storeError?"本机更改尚未保存，重启可能恢复原设置。请检查磁盘空间和权限后重试。":"界面偏好不可写或版本不兼容，已保留原文件。";
    }
    void RetrySave(object sender,RoutedEventArgs e){if(prefError)SavePrefs();dirty=true;Persist();}
    void ScheduleDraft(){
        draftChanged=true;
        draftTimer.Stop();draftTimer.Start();
    }
    void SaveSoon(){if(dirty||draftChanged)_=PersistAsync();}
    Task<bool> PersistAsync(){
        if(ongoing is {IsCompleted:false})return ongoing;
        return ongoing=Drain();
    }
    async Task<bool> Drain(){
        while(!closed&&(dirty||draftChanged)){
            Task? job=null;
            try{
                bool drafts=!dirty&&LocalStore.Exists(LocalStore.Db(FileName));
                job=writing=saves.Enqueue(FileName,drafts?Snapshot.Drafts(book.Drafts):Snapshot.Capture(book),drafts);
                draftChanged=dirty=false;
                await job;
                if(writing!=job)return !storeError;
                writing=null;
                storeError=false;Warning();
            }catch{
                if(writing!=job)return !storeError;
                writing=null;
                dirty=storeError=true;Warning();return false;
            }
        }
        return !storeError;
    }
    bool Persist(){
        draftTimer.Stop();
        try{
            if(writing!=null){
                var last=writing;writing=null;
                try{last.GetAwaiter().GetResult();}catch{dirty=true;}
            }
            if(dirty||draftChanged||storeError){
                bool drafts=!dirty&&!storeError&&LocalStore.Exists(LocalStore.Db(FileName));
                saves.Enqueue(FileName,drafts?Snapshot.Drafts(book.Drafts):Snapshot.Capture(book),drafts).GetAwaiter().GetResult();
                dirty=draftChanged=storeError=false;
                Warning();
            }
            return true;
        }catch{dirty=storeError=true;Warning();return false;}
    }
}
