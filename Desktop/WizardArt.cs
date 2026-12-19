namespace Looplet;

// Original wizard illustration. All measurements are in two-pixel cells.
public sealed class WizardArt:Control
{
    const string Cyan="#00ffff",Teal="#008080",Gray="#808080",Light="#dfdfdf",Purple="#4040c0";
    static readonly Dictionary<string,IBrush> palette=new();
    public WizardArt(){
        ClipToBounds=true;
        RenderOptions.SetEdgeMode(this,EdgeMode.Aliased);
        RenderOptions.SetBitmapInterpolationMode(this,Avalonia.Media.Imaging.BitmapInterpolationMode.None);
    }
    public override void Render(DrawingContext dc){
        int left=(int)(Bounds.Width/2)-48*2,top=(int)(Bounds.Height/2)-72*2;
        void Block(int x,int y,int width,int height,string color){
            if(!palette.TryGetValue(color,out var brush))palette[color]=brush=Paint(color);
            dc.FillRectangle(brush,new Rect(left+2*x,top+2*y,width*2,height*2));
        }
        void Box3D(int x,int y,int width,int height){
            Block(x,y,width,height,Black);
            Block(x+1,y+1,width-2,height-2,Gray);
            Block(x+1,y+1,width-3,height-3,White);
            Block(x+2,y+2,width-4,height-4,PanelBg);
        }
        void Star(int x,int y){
            Block(x-2,y,5,1,Cyan);Block(x,y-2,1,5,Cyan);Block(x-1,y-1,3,3,White);
        }
        // Dithered sky behind the computer.
        for(int y=0;y<144;y++){
            int density=Math.Clamp((72-Math.Abs(y-72))/8,0,8);
            for(int x=-1;x<98;x++)
                if(((x*3+y*5+(y%2)*3)%8+8)%8<density)Block(x,y,1,1,Purple);
        }
        Star(9,15);Star(85,35);Star(53,8);Star(9,115);Star(86,110);
        Block(8,41,1,1,White);Block(80,24,1,1,White);Block(39,9,1,1,Cyan);
        Block(11,98,1,1,White);Block(86,128,1,1,Cyan);Block(55,138,1,1,White);
        // Perch the bird on the CRT. The square icon has four transparent rows at each end.
        top+=36;
        dc.DrawImage(Magpie.Artwork,new Rect(left+24,top-44,128,128));
        // Desktop case, floppy drive and power light.
        Block(14,101,64,3,Black);
        Box3D(11,86,67,16);
        Block(16,91,5,4,Gray);Block(17,92,3,2,"#00ff00");
        for(int i=0;i<5;i++)Block(25+i*2,91,1,6,Gray);
        Block(48,90,25,7,White);Block(48,90,24,6,Gray);
        Block(49,91,23,5,PanelBg);Block(51,92,18,2,Black);Block(66,95,4,1,Gray);
        Box3D(30,79,31,8);
        // CRT with a film frame and a bright play symbol.
        Box3D(15,34,60,48);
        Block(19,38,52,36,White);Block(19,38,51,35,Gray);
        Block(20,39,50,34,Black);Block(21,40,48,32,Teal);
        Block(22,41,46,15,"#00a0a0");
        for(int i=0;i<2;i++){
            int y=i==0?43:64;
            Block(22,y,46,5,Black);
            for(int j=0;j<9;j++)Block(24+j*5,y+1,3,3,White);
        }
        Block(26,48,2,16,Black);Block(62,48,2,16,Black);
        for(int i=0;i<10;i++){
            int n=(int)(i*.7);
            Block(41+i,51+n,1,13-2*n,Blue);
            Block(40+i,49+n,1,13-2*n,White);
        }
        Block(61,76,6,2,Gray);Block(62,76,4,1,"#00ff00");
        // Keyboard and a separate mouse.
        for(int i=0;i<6;i++)Block(16-i,105+i*2,48+i*2,3,Black);
        for(int i=0;i<5;i++)Block(17-i,106+i*2,46+i*2,2,PanelBg);
        for(int i=0;i<3;i++)for(int j=0;j<11;j++){
            Block(19+j*4-i,107+i*2,3,1,White);
            Block(19+j*4-i,108+i*2,3,1,Gray);
        }
        Block(28,114,22,1,White);
        Block(75,101,1,6,Black);Block(73,106,3,1,Black);Block(73,106,1,4,Black);
        Box3D(69,109,10,9);Block(74,110,1,3,Gray);
        // An oversized arrow cursor.
        for(int i=0;i<18;i++){
            Block(61,62+i,i+1,1,Black);
            if(i>=2&&i<16)Block(62,62+i,i-1,1,White);
        }
        for(int i=0;i<6;i++){
            Block(61,80+i,6-i,1,Black);
            if(i<4)Block(62,80+i,4-i,1,White);
        }
        for(int i=0;i<10;i++){
            Block(66+i/2,77+i,6,1,Black);
            if(i<9)Block(67+i/2,77+i,4,1,White);
        }
    }
}
