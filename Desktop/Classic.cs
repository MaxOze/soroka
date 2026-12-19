using Avalonia.Markup.Xaml;
using Avalonia.Platform;

namespace Looplet;

public partial class Classic:Styles
{
    public Classic()=>AvaloniaXamlLoader.Load(this);
}

// Two solid colours meet at opposite corners, independent of the control's aspect ratio.
public sealed class Rim:Decorator
{
    public static readonly StyledProperty<IBrush> TopLeftProperty=AvaloniaProperty.Register<Rim,IBrush>(nameof(TopLeft),Brushes.White);
    public static readonly StyledProperty<IBrush> BottomRightProperty=AvaloniaProperty.Register<Rim,IBrush>(nameof(BottomRight),Brushes.Black);
    public IBrush TopLeft {get=>GetValue(TopLeftProperty);set=>SetValue(TopLeftProperty,value);}
    public IBrush BottomRight {get=>GetValue(BottomRightProperty);set=>SetValue(BottomRightProperty,value);}
    static Rim(){PaddingProperty.OverrideDefaultValue<Rim>(new Thickness(1));AffectsRender<Rim>(TopLeftProperty,BottomRightProperty,PaddingProperty);}
    public Rim(){}
    public Rim(string light,string dark,Control child):this(){TopLeft=Paint(light);BottomRight=Paint(dark);Child=child;}
    public override void Render(DrawingContext dc){
        var w=Bounds.Width;var h=Bounds.Height;var n=Padding.Left;
        if(n==0||w<n||h<n)return;
        dc.FillRectangle(TopLeft,new Rect(0,0,w,n));
        dc.FillRectangle(TopLeft,new Rect(0,0,n,h));
        dc.FillRectangle(BottomRight,new Rect(0,h-n,w,n));
        dc.FillRectangle(BottomRight,new Rect(w-n,0,n,h));
    }
}

// The caption uses its own pixel grid so the eye and film stay sharp at 16 px.
internal static class Magpie
{
    static readonly Lazy<Bitmap> small=new(()=>Load("magpie16.png"));
    static readonly Lazy<Bitmap> large=new(()=>Load("looplet.png"));
    public static Bitmap Artwork=>large.Value;
    static Bitmap Load(string file){
        using var stream=typeof(Magpie).Assembly.GetManifestResourceStream("Looplet."+file)
            ??throw new InvalidOperationException("Не найден значок приложения.");
        return new Bitmap(stream);
    }
    public static Image ImageAt(int size){
        var image=new Image{Source=size==16?small.Value:Artwork,Width=size,Height=size};
        RenderOptions.SetBitmapInterpolationMode(image,BitmapInterpolationMode.None);
        return image;
    }
    public static void DisposeImages(){
        if(small.IsValueCreated)small.Value.Dispose();
        if(large.IsValueCreated)large.Value.Dispose();
    }
}

public class ClassicWindow:Window
{
    readonly Decorator body=new();
    public Control? Body {get=>body.Child;set=>body.Child=value;}

    public ClassicWindow(bool main=false){
        SystemDecorations=SystemDecorations.None;
        CanResize=true;
        Background=Paint(PanelBg);
        FontFamily=new FontFamily("Tahoma, Microsoft Sans Serif, Arial, DejaVu Sans");
        FontSize=13;
        UseLayoutRounding=true;
        using var stream=typeof(Home).Assembly.GetManifestResourceStream("Looplet.looplet.ico");
        if(stream!=null)Icon=new WindowIcon(stream);
        var title=Line("",13,White,true);
        title.Bind(TextBlock.TextProperty,this.GetObservable(TitleProperty));
        var buttons=Row(0);
        Button CaptionButton(string glyph,string name,Action action){
            var b=Btn("",action);
            b.Content=new PixelArt(glyph);
            b.Width=19;b.MinHeight=b.Height=17;b.Padding=default;b.Focusable=false;
            Avalonia.Automation.AutomationProperties.SetName(b,name);
            buttons.Children.Add(b);
            return b;
        }
        void Toggle()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;
        if(main){
            CaptionButton("min","Свернуть",()=>WindowState=WindowState.Minimized);
            var max=CaptionButton("max","Развернуть",Toggle);
            PropertyChanged+=(_,e)=>{
                if(e.Property==WindowStateProperty){
                    bool full=WindowState==WindowState.Maximized;
                    max.Content=new PixelArt(full?"restore":"max");
                    Avalonia.Automation.AutomationProperties.SetName(max,full?"Восстановить":"Развернуть");
                }
            };
        }
        CaptionButton("close","Закрыть",Close).Margin=new Thickness(3,0,0,0);
        var emblem=Magpie.ImageAt(16);
        emblem.Margin=new Thickness(2,0,5,0);
        var drag=GridOf("Auto,*","*",emblem,title);
        drag.Background=Brushes.Transparent;
        drag.PointerPressed+=(_,e)=>{
            if(!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)return;
            if(main&&e.ClickCount==2)Toggle();
            else BeginMoveDrag(e);
        };
        var bar=Box(GridOf("*,Auto","*",drag,buttons),Blue,3);
        bar.Margin=new Thickness(0,0,0,3);
        Activated+=(_,_)=>bar.Background=Paint(Blue);
        Deactivated+=(_,_)=>bar.Background=Paint(Shadow);
        var inside=new Border{Child=GridOf("*","Auto,*",bar,body),Padding=new Thickness(4)};
        // Give the entire border a hit surface, including the gaps in the painted rim.
        var grip=new PixelArt("grip"){HorizontalAlignment=HorizontalAlignment.Right,VerticalAlignment=VerticalAlignment.Bottom,
            Margin=new Thickness(0,0,2,2),IsHitTestVisible=false};
        Content=new Panel{Background=Brushes.Transparent,Children={new Rim("#dfdfdf",Black,new Rim(White,Shadow,inside)),grip}};
        PropertyChanged+=(_,e)=>{
            if(e.Property==WindowStateProperty||e.Property==CanResizeProperty)grip.IsVisible=CanResize&&WindowState==WindowState.Normal;
        };
        WindowEdge? Hit(Point p){
            if(!CanResize||WindowState!=WindowState.Normal)return null;
            bool l=p.X<6,r=p.X>=Bounds.Width-6,t=p.Y<6,b=p.Y>=Bounds.Height-6;
            if((t||l)&&p.X<16&&p.Y<16)return WindowEdge.NorthWest;
            if((t||r)&&p.X>=Bounds.Width-16&&p.Y<16)return WindowEdge.NorthEast;
            if(p.Y>=Bounds.Height-16&&p.X<16)return WindowEdge.SouthWest;
            if(p.Y>=Bounds.Height-16&&p.X>=Bounds.Width-16)return WindowEdge.SouthEast;
            if(t)return WindowEdge.North;
            if(b)return WindowEdge.South;
            return l?WindowEdge.West:r?WindowEdge.East:null;
        }
        PointerMoved+=(_,e)=>{
            var cursor=Hit(e.GetPosition(this)) switch{
                WindowEdge.North or WindowEdge.South=>StandardCursorType.SizeNorthSouth,
                WindowEdge.East or WindowEdge.West=>StandardCursorType.SizeWestEast,
                WindowEdge.NorthEast or WindowEdge.SouthWest=>StandardCursorType.TopRightCorner,
                WindowEdge.NorthWest or WindowEdge.SouthEast=>StandardCursorType.TopLeftCorner,
                _=>StandardCursorType.Arrow
            };
            if(cursor!=current){Cursor=new Cursor(cursor);current=cursor;}
        };
        AddHandler(PointerPressedEvent,(_,e)=>{
            if(Hit(e.GetPosition(this)) is {} edge&&e.GetCurrentPoint(this).Properties.IsLeftButtonPressed){
                e.Handled=true;
                BeginResizeDrag(edge,e);
            }
        },Avalonia.Interactivity.RoutingStrategies.Tunnel);
    }
    StandardCursorType current=StandardCursorType.Arrow;
}

// Draw the small toolbar bitmaps on a 16-pixel grid, keeping edges crisp at any zoom.
public sealed class PixelArt:Control
{
    readonly string kind;
    readonly int scale;
    public PixelArt(string kind,int scale=1){
        this.kind=kind;this.scale=scale;
        Width=Height=(kind is "min" or "max" or "restore" or "close"?11:16)*scale;
        VerticalAlignment=VerticalAlignment.Center;
        RenderOptions.SetEdgeMode(this,EdgeMode.Aliased);
    }
    public override void Render(DrawingContext dc){
        void Rect(int x,int y,int w,int h,string c=Black)=>dc.FillRectangle(Paint(c),new Rect(x*scale,y*scale,w*scale,h*scale));
        void Screen(int x,int y,int w,int h){
            Rect(x,y,w,h);Rect(x+1,y+2,w-2,h-3,PanelBg);
        }
        switch(kind){
            case "grip":
                for(int i=0;i<3;i++)
                    for(int j=0;j<=i;j++){
                        Rect(12-4*j,4+4*i,2,2,White);
                        Rect(11-4*j,3+4*i,2,2,Shadow);
                    }
                break;
            case "min":Rect(1,8,7,2);break;
            case "max":Screen(0,1,11,9);break;
            case "restore":Screen(3,0,8,8);Screen(0,3,8,8);break;
            case "close":
                for(int i=0;i<8;i++){Rect(i+1,i+2,2,1);Rect(8-i,i+2,2,1);} break;
            case "folder":
                Rect(0,2,7,12);Rect(1,3,5,2,"#ffff80");Rect(0,4,16,10);Rect(1,5,14,8,"#808000");
                Rect(1,5,13,7,"#ffff80");Rect(1,6,14,1);Rect(1,7,14,1,White);Rect(1,8,13,4,"#ffff00");break;
            case "telegram":
                Rect(0,3,16,11);Rect(1,4,14,9,White);Rect(1,12,14,1,Shadow);
                for(int i=0;i<7;i++){Rect(1+i,4+i*3/4,1,1,Blue);Rect(14-i,4+i*3/4,1,1,Blue);}break;
            case "setup":
                Rect(0,1,16,14);Rect(1,2,14,12,White);Rect(1,2,14,2,Blue);
                for(int i=0;i<3;i++){Rect(3,6+3*i,10,1);Rect(i==1?5:9,5+3*i,2,3,"#008080");}break;
            case "send":
                for(int i=0;i<8;i++)Rect(6+i,1+i,1,15-2*i);
                Rect(0,5,8,7);
                for(int i=0;i<6;i++)Rect(7+i,3+i,1,11-2*i,Green);
                Rect(1,6,7,5,Green);Rect(1,6,6,1,"#00ff00");break;
            case "pause":Rect(3,2,4,12,Blue);Rect(9,2,4,12,Blue);break;
            case "stop":Rect(2,2,12,12);Rect(3,3,10,10,"#c00000");break;
            case "radio":case "checked":
                dc.DrawEllipse(Brushes.White,new Pen(Brushes.Gray,2),new Point(8,8),6,6);
                if(kind=="checked")dc.DrawEllipse(Brushes.Black,null,new Point(8,8),3,3);
                break;
            default:
                Rect(0,1,16,14);
                for(int j=2;j<15;j+=3){Rect(1,j,2,1,White);Rect(13,j,2,1,White);}
                Rect(4,2,8,12,"#00aaaa");Rect(4,2,8,5,"#00ffff");
                for(int i=0;i<4;i++)Rect(6+i,5+i,1,7-i*2,White);
                break;
        }
    }
}
