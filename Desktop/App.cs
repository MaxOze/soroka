global using Avalonia;
global using Avalonia.Controls;
global using Avalonia.Controls.Primitives;
global using Avalonia.Controls.ApplicationLifetimes;
global using Avalonia.Input;
global using Avalonia.Layout;
global using Avalonia.Media;
global using Avalonia.Media.Imaging;
global using Avalonia.Platform.Storage;
global using Avalonia.Threading;
global using Avalonia.Styling;
global using System.Diagnostics;
global using static Looplet.View;
using Avalonia.Themes.Fluent;

namespace Looplet;

public class App:Application
{
    [STAThread] public static void Main(string[] args)=>AppBuilder.Configure<App>().UsePlatformDetect().StartWithClassicDesktopLifetime(args);
    public override void Initialize(){
        Name=AppName;
        RequestedThemeVariant=ThemeVariant.Light;
        Styles.Add(new FluentTheme());
        Resources["SystemAccentColor"]=Color.Parse(Blue);
        Styles.Add(new Classic());
    }
    public override void OnFrameworkInitializationCompleted(){
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop){
            desktop.Exit+=(_,_)=>Magpie.DisposeImages();
            try{
                // Keep the original profile directory across the display name change.
                var root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Looplet");
                desktop.MainWindow=new Home(new Library(root));
            }catch(Exception e){
                desktop.MainWindow=new ClassicWindow{Title=AppName,Width=520,Height=210,Body=Box(Col(12,Label("Не удалось открыть коллекцию",20,Text,true),Label("Проверьте, не запущена ли вторая копия. "+e.Message)),PanelBg,22)};
            }
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public static class View
{
    public const string AppName="Сорока";
    public const string PanelBg="#c0c0c0",White="#ffffff",Black="#000000",Shadow="#808080",
        Text=Black,Muted="#303030",Blue="#000080",Green="#006000",Warn="#900000";
    public static SolidColorBrush Paint(string hex)=>new(Color.Parse(hex));
    public static TextBlock Label(string s,double size=13,string color=Muted,bool bold=false)=>new(){
        Text=s,FontSize=size,Foreground=Paint(color),TextWrapping=TextWrapping.Wrap,FontWeight=bold?FontWeight.Bold:FontWeight.Normal,VerticalAlignment=VerticalAlignment.Center
    };
    public static TextBlock Line(string s,double size=13,string color=Text,bool bold=false){
        var t=Label(s,size,color,bold);t.TextWrapping=TextWrapping.NoWrap;t.TextTrimming=TextTrimming.CharacterEllipsis;return t;
    }
    public static Border Box(Control child,string color=PanelBg,double pad=10)=>new(){
        Background=Paint(color),Padding=new Thickness(pad),Child=child
    };
    public static Rim Well(Control child,string color=White,double pad=0)=>
        new(Shadow,White,new Rim(Black,"#dfdfdf",Box(child,color,pad)));
    public static Rim Strip(Control child)=>new(Shadow,White,new Border{Child=child,Padding=new Thickness(6,2)});
    public static Border Rule()=>new(){Height=2,Background=Paint(White),BorderBrush=Paint(Shadow),BorderThickness=new Thickness(0,1,0,0)};
    public static StackPanel Col(double space,params Control[] children){
        var panel=new StackPanel{Spacing=space};foreach(var c in children)panel.Children.Add(c);return panel;
    }
    public static StackPanel Row(double space,params Control[] children){
        var panel=Col(space,children);panel.Orientation=Orientation.Horizontal;panel.VerticalAlignment=VerticalAlignment.Center;return panel;
    }
    public static Grid GridOf(string columns,string rows,params Control[] children){
        Grid grid=new(){ColumnDefinitions=new ColumnDefinitions(columns),RowDefinitions=new RowDefinitions(rows)};
        int i=0;
        foreach(var c in children){Grid.SetColumn(c,i%grid.ColumnDefinitions.Count);Grid.SetRow(c,i/grid.ColumnDefinitions.Count);grid.Children.Add(c);i++;}
        return grid;
    }
    public static Button Btn(string name,Action click,bool primary=false){
        var b=new Button{Content=name,VerticalAlignment=VerticalAlignment.Center};
        if(primary)b.Classes.Add("primary");
        b.Click+=(_,_)=>click();
        return b;
    }
    public static TextBox Field(string hint,string? text=null,bool multi=false)=>new(){
        Text=text,Watermark=hint,BorderThickness=default,FontSize=13,AcceptsReturn=multi,
        TextWrapping=multi?TextWrapping.Wrap:TextWrapping.NoWrap,MinHeight=multi?64:23,
        VerticalContentAlignment=multi?VerticalAlignment.Top:VerticalAlignment.Center
    };
    public static ClassicWindow Dialog(string title,int width,int height){
        var w=new ClassicWindow{Title=title+" — "+AppName,Width=width,Height=height,MinWidth=Math.Min(580,width),MinHeight=Math.Min(420,height),
            WindowStartupLocation=WindowStartupLocation.CenterOwner};
        w.KeyDown+=(_,e)=>{if(e.Key==Key.Escape)w.Close();};
        return w;
    }
    public static string Status(Stage s)=>s switch{
        Stage.Waiting=>"Ожидают",Stage.Working=>"В работе",Stage.Ready=>"Готовы",Stage.Sending=>"Отправка",Stage.Sent=>"Отправлены",Stage.Error=>"Ошибки",_=>"Проверить"
    };
    public static string Tone(Stage s)=>s switch{
        Stage.Working or Stage.Sending=>"#804000",Stage.Ready=>Green,Stage.Sent=>Blue,Stage.Error or Stage.Check=>Warn,_=>Muted
    };
    public static string Brief(Exception e)=>e is OperationCanceledException?"Операция отменена или истекло время ожидания.":e.Message.Length>260?e.Message[..260]+"…":e.Message;
}
