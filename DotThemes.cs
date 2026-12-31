using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DotDesk;

public partial class DotWindow {
    internal static int ThemeTest(string output){
        Application.Current.ShutdownMode=ShutdownMode.OnExplicitShutdown;
        var dir=Path.Combine(output,Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            var lib=new Library();
            var p=lib.Add(@"E:\Example\Travel","旅行手记");
            var w=new DotWindow(lib,p,dir){Left=-5000,Top=-4000,WindowStartupLocation=WindowStartupLocation.Manual,ShowInTaskbar=false,ShowActivated=false,Width=1100,Height=700};
            w.Show();
            w.book.Apply(0,[new(){Key="1",Body="旅行手记 下周的出行计划",Mine=true},new(){Key="2",Body="旅行手记 先确认出发时间。"}]);
            w.Rebuild();w.ChangePage(p.Folder);
            w.ThemeButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var menu=w.ThemeButton.ContextMenu!;
            menu.IsOpen=false;
            foreach(var i in new[]{0,2,3,4,1}){
                ((MenuItem)menu.Items[i]).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                w.UpdateLayout();
                if(!w.ThemeButton.IsVisible||w.ThemeButton.ActualWidth<58||ReadTheme(w.themePath)!=i||w.Background.ToString()!="#FF"+Palettes[i][0]||w.MessageInput.Foreground.ToString()!="#FF"+Palettes[i][5])throw new Exception("theme "+i);
                var view=(FrameworkElement)w.Content;
                var bmp=new System.Windows.Media.Imaging.RenderTargetBitmap((int)view.ActualWidth,(int)view.ActualHeight,96,96,PixelFormats.Pbgra32);
                bmp.Render(view);
                var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using var file=File.Create(Path.Combine(output,ThemeIds[i]+".png"));
                enc.Save(file);
            }
            w.Close();
            var again=new DotWindow(lib,p,dir);
            if(again.selectedTheme!=1)throw new Exception("restore");
            again.Close();
            File.WriteAllText(Path.Combine(output,"check.txt"),"PASS");
            return 0;
        }catch(Exception ex){File.WriteAllText(Path.Combine(output,"check.txt"),ex.ToString());return 1;}
    }
    // The preference is independent of the encrypted notebook. A missing or unknown key uses white.
    string themePath=>Path.Combine(root,"theme.txt");
    static readonly string[] Keys={
        "Paper","Sidebar","Canvas","Card","Mine","Ink","Muted","Line","SoftBrush","Selected",
        "Primary","OnPrimary","Accent","Notice","FocusLine","Danger","ScrollThumb"
    };
    static readonly string[] ThemeIds={"white","black","yellow","light-yellow","beige"};
    static readonly string[][] Palettes={
        new[]{"FFFFFF","F3F6F8","F7F9FB","FFFFFF","DDF3EB","183540","506674","D7E1E5","E8EFF2","D7EEE9",
              "087568","FFFFFF","10685C","F0F8F6","90B8B0","AA3030","ADBDC4"},
        new[]{"16181C","101114","0A0B0E","1D2026","163F39","F1F4F7","B5C1CB","353C45","282E37","1A403C",
              "73E0C1","0B2824","8EE4CE","152A28","48756D","FF9F98","53616D"},
        new[]{"FFF3BA","FFE37B","FFEB94","FFF9DD","FFE074","372909","654912","E6C453","F9DD7C","FFD34F",
              "734305","FFFFFF","69400B","FFE694","B99435","8E2417","BF9326"},
        new[]{"FFFEEF","FFF9D6","FFFBD9","FFFFF5","FFF0AC","35331E","665D36","EAE1AC","F5EFCA","F8E89E",
              "596729","FFFFFF","515D1C","F4F3CC","B9B477","A03022","C1B770"},
        new[]{"FCF7EB","F1E7D3","F5EDDE","FFFBF2","EAD8B9","403127","6A5949","DFCFB5","EEE3CF","E8D6B9",
              "795237","FFFFFF","774829","F4E9D7","B89D79","9D312B","C1A882"}
    };
    static int ReadTheme(string path){
        try{
            if(!File.Exists(path)||new FileInfo(path).Length>64)return 0;
            return Math.Max(0,Array.IndexOf(ThemeIds,File.ReadAllText(path).Trim()));
        }catch(Exception){return 0;}
    }
    void ApplyTheme(int index){
        var resources=Resources;
        for(int i=0;i<Keys.Length;i++){
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+Palettes[index][i]));
            brush.Freeze();
            resources[Keys[i]]=brush;
        }
    }

    static readonly string[] ThemeNames={"白色","黑色","黄色","淡黄","米黄色"};
    int selectedTheme;
    void SetColor(int index,bool save){
        ApplyTheme(index);
        selectedTheme=index;
        ThemeButton.Content="颜色 · "+ThemeNames[index]+" ▾";
        if(!save)return;
        try{
            Directory.CreateDirectory(root);
            prefs.Theme=ThemeIds[index];if(!SavePrefs())return;
            LocalStore.WriteFile(themePath,System.Text.Encoding.UTF8.GetBytes(ThemeIds[index]));
        }catch(Exception){Note.Text="本次已切换颜色，未能保存偏好。";}
    }
    void PickColor(object sender,RoutedEventArgs e){
        var menu=new ContextMenu{PlacementTarget=ThemeButton,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom};
        for(int i=0;i<ThemeNames.Length;i++){
            int id=i;
            var item=new MenuItem{Header=ThemeNames[i]+(i==selectedTheme?"   ✓":""),Padding=new Thickness(10,7,18,7),
                Icon=new Border{Width=16,Height=16,CornerRadius=new CornerRadius(8),BorderThickness=new Thickness(1),BorderBrush=Brushes.Gray,
                    Background=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+Palettes[i][2]))}};
            item.Click+=(_,_)=>SetColor(id,true);
            menu.Items.Add(item);
        }
        ThemeButton.ContextMenu=menu;
        menu.IsOpen=true;
    }
}
