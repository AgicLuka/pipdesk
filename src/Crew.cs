using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PipDesk
{
    // "Slavic Crew": each session gets its own animated Slavic folklore monster at a workstation.
    // Up to 10 distinct creatures fill 4..10 desk cards cleanly in landscape or portrait.
    internal static class Crew
    {
        public const string Scene="crew";
        const int Blue=0x38bdf8, Amber=0xfbbf24, Mint=0x4ade80, Coral=0xff8b7d, Slate=0x64748b;

        internal sealed class Spec
        {
            public readonly string Id, Name;
            public readonly int Bg, Glow;
            public Spec(string id,string name,int bg,int glow){Id=id;Name=name;Bg=bg;Glow=glow;}
        }

        public static readonly Spec[] Roster={
            new Spec("domovoi","DOMOVOI",0x1a1524,0xf59e0b),
            new Spec("leshy","LESHY",0x11201b,0x34d399),
            new Spec("vodyanoy","VODYANOY",0x0f1d29,0x38bdf8),
            new Spec("zmaj","ZMAJ",0x23131b,0xfb7185),
            new Spec("kikimora","KIKIMORA",0x191628,0xa78bfa),
            new Spec("vila","VILA",0x121d2d,0x67e8f9),
            new Spec("bauk","BAUK",0x161722,0x818cf8),
            new Spec("rusalka","RUSALKA",0x0e1f26,0x2dd4bf),
            new Spec("izbushka","IZBUSHKA",0x211815,0xfb923c),
            new Spec("polevik","POLEVIK",0x1e1d14,0xfacc15)
        };

        public static void Grid(int count,int w,int h,out int cols,out int rows)
        {
            if (w>=h) {
                cols=count<=4 ? 2 : count<=6 ? 3 : count<=8 ? 4 : 5;
                rows=2;
            } else {
                cols=2;
                rows=(count+1)/2;
            }
        }

        static Rectangle CardRect(int index,int cols,int rows,int w,int h,int top)
        {
            const int pad=7, gap=6;
            int areaW=w-pad*2-gap*(cols-1);
            int areaH=h-top-pad*2-gap*(rows-1);
            int cw=areaW/cols, ch=areaH/rows;
            int col=index%cols, row=index/cols;
            int left=pad+(w-pad*2-cw*cols-gap*(cols-1))/2;
            return new Rectangle(left+col*(cw+gap),top+pad+row*(ch+gap),cw,ch);
        }

        static GraphicsPath Rounded(Rectangle r,int radius)
        {
            int d=Math.Min(radius*2,Math.Min(r.Width,r.Height));
            var path=new GraphicsPath();
            path.AddArc(r.X,r.Y,d,d,180,90);
            path.AddArc(r.Right-d,r.Y,d,d,270,90);
            path.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            path.AddArc(r.X,r.Bottom-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }

        // Static cached card backdrop for a given size, top header height and desk count.
        public static Bitmap PaintBackdrop(int w,int h,int top,int count)
        {
            var bmp=new Bitmap(w,h);
            int cols,rows;
            Grid(count,w,h,out cols,out rows);
            using (var g=Graphics.FromImage(bmp)) {
                g.Clear(Landscape.ColorOf(0x0b0f17));
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                // Subtle top bar strip (widgets paint over it if enabled).
                using (var b=new SolidBrush(Landscape.ColorOf(0x131924))) g.FillRectangle(b,0,0,w,top);
                using (var b=new SolidBrush(Landscape.ColorOf(0x1f2a3a))) g.FillRectangle(b,0,top-1,w,1);
                using (var tagFont=new Font("Segoe UI Semibold",count<=6?9.5f:8.5f,GraphicsUnit.Pixel)) {
                    for (int i=0;i<count;i++) {
                        var rect=CardRect(i,cols,rows,w,h,top);
                        var m=Roster[i%Roster.Length];
                        using (var path=Rounded(rect,10)) {
                            using (var b=new SolidBrush(Landscape.ColorOf(m.Bg))) g.FillPath(b,path);
                            // Soft warm lantern aura clipped cleanly inside the rounded card
                            g.SetClip(path);
                            int gx=rect.X+rect.Width/3, gy=rect.Y+rect.Height/3;
                            int rad=Math.Min(rect.Width,rect.Height)/2;
                            for (int k=4;k>=1;k--) {
                                int rr=rad*k/4;
                                using (var b=new SolidBrush(Landscape.ColorOf(m.Glow,6*(5-k))))
                                    g.FillEllipse(b,gx-rr,gy-rr,rr*2,rr*2);
                            }
                            g.ResetClip();
                            using (var p=new Pen(Landscape.ColorOf(0x253042),1f)) g.DrawPath(p,path);
                        }
                        // Monster nameplate top-left
                        if (rect.Width>=95) {
                            using (var b=new SolidBrush(Landscape.ColorOf(0xcbd5e1,88)))
                                g.DrawString(m.Name,tagFont,b,rect.X+8,rect.Y+5);
                        }
                        // Dark bottom status tray
                        int trayH=rect.Height>=110 ? 27 : 23;
                        var tray=new Rectangle(rect.X+4,rect.Bottom-trayH-4,rect.Width-8,trayH);
                        using (var path=Rounded(tray,6))
                        using (var b=new SolidBrush(Landscape.ColorOf(0x0a0e16,215))) g.FillPath(b,path);
                    }
                }
            }
            return bmp;
        }

        // Crisp mini thumbnail for the Dashboard theme selector.
        public static Bitmap Thumbnail(int w,int h)
        {
            var bmp=PaintBackdrop(480,320,26,6);
            using (var g=Graphics.FromImage(bmp)) {
                var demo=new Row[6];
                for (int i=0;i<6;i++)
                    demo[i]=new Row { Title=Roster[i].Name, Glyph=i==0?Glyphs.Done:Glyphs.Running, Elapsed=90000+i*40000, Phase=i };
                DrawOverlay(g,480,320,26,demo,6,2000,null);
            }
            var thumb=new Bitmap(w,h);
            using (var g=Graphics.FromImage(thumb)) {
                g.InterpolationMode=InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp,0,0,w,h);
            }
            bmp.Dispose();
            return thumb;
        }

        static int Tone(string glyph)
        {
            switch (glyph) {
                case Glyphs.Running: return Blue;
                case Glyphs.Done: return Mint;
                case Glyphs.Unknown: case Glyphs.Paused: return Amber;
                case Glyphs.Stopped: return Coral;
                default: return Slate;
            }
        }

        static void Px(Graphics g,SolidBrush b,int ox,int oy,int u,int x,int y,int w,int h,int color,int alpha=255)
        {
            b.Color=Landscape.ColorOf(color,alpha);
            g.FillRectangle(b,ox+x*u,oy+y*u,w*u,h*u);
        }

        static readonly int[] Bars={2,4,6,8,7,5,3,5};

        public static void DrawOverlay(Graphics g,int w,int h,int top,PanelRow[] rows,int count,long ms,long? lockedFor)
        {
            int cols,gridRows;
            Grid(count,w,h,out cols,out gridRows);
            bool tight=cols>=4 || gridRows>=4;
            int u=tight ? 1 : 2;
            var oldSmooth=g.SmoothingMode;
            using (var brush=new SolidBrush(Color.White))
            using (var titleFont=new Font("Segoe UI Semibold",tight?10.5f:12f,GraphicsUnit.Pixel))
            using (var clockFont=new Font("Segoe UI",tight?9.5f:10.5f,GraphicsUnit.Pixel))
            using (var fmt=new StringFormat(StringFormat.GenericTypographic){
                LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap
            }) {
                for (int i=0;i<count;i++) {
                    var rect=CardRect(i,cols,gridRows,w,h,top);
                    var m=Roster[i%Roster.Length];
                    var row=i<rows.Length ? rows[i] : null;
                    bool empty=row==null;
                    string glyph=empty ? Glyphs.Idle : row.Glyph;

                    // Subtle highlight border for done and waiting.
                    if (!empty && (glyph==Glyphs.Done || glyph==Glyphs.Paused)) {
                        g.SmoothingMode=SmoothingMode.AntiAlias;
                        using (var path=Rounded(rect,10))
                        using (var p=new Pen(Landscape.ColorOf(Tone(glyph),115),1.2f)) g.DrawPath(p,path);
                    }

                    // What the monster is doing.
                    string visual;
                    if (lockedFor.HasValue) visual="tea";
                    else if (empty || glyph==Glyphs.Idle) visual="sleep";
                    else if (glyph==Glyphs.Done) visual="done";
                    else if (glyph==Glyphs.Paused || glyph==Glyphs.Stopped || glyph==Glyphs.Unknown) visual="wait";
                    else visual="work";

                    int trayH=rect.Height>=110 ? 27 : 23;
                    int sceneBottom=rect.Bottom-trayH-6;
                    int ox=rect.X+rect.Width/2;
                    int oy=sceneBottom-(u==2 ? 26 : 15);

                    g.SmoothingMode=SmoothingMode.None;
                    DrawMonster(g,brush,m.Id,ox,oy,u,ms,visual,i*7+(row==null?0:row.Phase));

                    if(!empty)ProviderIcon.Draw(g,row.Provider,rect.Right-22,rect.Top+6,16);

                    // Bottom tray glyph + title + timer
                    int trayTop=rect.Bottom-trayH-4;
                    int midY=trayTop+trayH/2;
                    int gx=rect.X+10, gy=midY-5;
                    int tone=InputPulse.Active(row)?InputPulse.Orange(ms):Tone(glyph);
                    if (glyph==Glyphs.Running) {
                        int f=(int)(ms/250)+(row==null?i:row.Phase)+i*2;
                        for (int k=0;k<3;k++) {
                            int bh=Bars[(f+k*3)%8];
                            int pxh=Math.Max(2,bh*10/8);
                            brush.Color=Landscape.ColorOf(tone);
                            g.FillRectangle(brush,gx+k*4,gy+10-pxh,3,pxh);
                        }
                    } else if (glyph==Glyphs.Done) {
                        brush.Color=Landscape.ColorOf(tone);
                        int[,] ck={{0,5},{1,6},{2,7},{3,6},{4,5},{5,4},{6,3},{7,2}};
                        double prog=row==null?1:Math.Min(1,Math.Max(0,row.Age)/360.0);
                        int rev=row!=null && row.Age>=0 ? Math.Max(2,(int)Math.Ceiling(8*(1-Math.Pow(1-prog,3)))) : 8;
                        for (int k=0;k<rev;k++) g.FillRectangle(brush,gx+ck[k,0]+1,gy+ck[k,1],2,2);
                    } else if (glyph==Glyphs.Paused) {
                        brush.Color=Landscape.ColorOf(tone);
                        g.FillRectangle(brush,gx+2,gy+1,3,8);
                        g.FillRectangle(brush,gx+7,gy+1,3,8);
                    } else if (glyph==Glyphs.Unknown) {
                        brush.Color=Landscape.ColorOf(tone);
                        g.DrawString("?",titleFont,brush,new RectangleF(gx,midY-12,14,24),fmt);
                    } else if (glyph==Glyphs.Stopped) {
                        brush.Color=Landscape.ColorOf(tone);
                        for (int k=1;k<8;k++) { g.FillRectangle(brush,gx+k,gy+k,2,2); g.FillRectangle(brush,gx+8-k,gy+k,2,2); }
                    } else {
                        brush.Color=Landscape.ColorOf(Slate);
                        g.FillRectangle(brush,gx+4,gy+4,3,3);
                    }

                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    string clock=empty ? "" : Rows.Clock(row.Elapsed);
                    int clockW=empty || rect.Width<105 ? 0 : (tight ? 26 : 32);
                    int tx=gx+16;
                    int tw=Math.Max(20,rect.Right-8-clockW-tx);
                    fmt.Alignment=StringAlignment.Near;
                    brush.Color=Landscape.ColorOf(empty||glyph==Glyphs.Idle ? 0x64748b : 0xf1f5f9);
                    string label=empty ? "Resting" : (row.Title??"");
                    g.DrawString(label,titleFont,brush,new RectangleF(tx,midY-12,tw,24),fmt);
                    if (clockW>0) {
                        fmt.Alignment=StringAlignment.Far;
                        brush.Color=Landscape.ColorOf(glyph==Glyphs.Idle ? 0x526072 : 0x94a3b8);
                        g.DrawString(clock,clockFont,brush,new RectangleF(rect.Right-8-clockW,midY-12,clockW,24),fmt);
                    }
                }
            }
            g.SmoothingMode=oldSmooth;
        }

        static void DrawMonster(Graphics g,SolidBrush b,string id,int ox,int oy,int u,long ms,string visual,int phase)
        {
            int step=(int)(ms/250)+phase;
            int fast=(int)(ms/125)+phase;
            // Every monster cycles a brief warm sip/stretch animation now and then while working so it feels alive!
            bool sipping=visual=="tea" || (visual=="work" && (step/4)%14==12);
            bool sleeping=visual=="sleep";
            bool celebrate=visual=="done";
            bool alert=visual=="wait";

            int bob=sleeping ? 0 : celebrate ? -Math.Abs((step%4)-2) : (step%4==0 ? -1 : 0);
            int hl=visual=="work" && !sipping ? (fast%2==0 ? -1 : 0) : 0;
            int hr=visual=="work" && !sipping ? (fast%2==1 ? -1 : 0) : 0;
            bool blink=!sleeping && (step%17==0);

            // Wooden workstation desk + mini glowing monitor/rune-slab on the right
            Px(g,b,ox,oy,u,-18,8,36,3,0x4b3b30);
            Px(g,b,ox,oy,u,-16,11,32,2,0x2e241d);
            Px(g,b,ox,oy,u,6,-4,11,11,0x1e293b);
            Px(g,b,ox,oy,u,7,-3,9,8,sleeping?0x1a2232:0x0c1424);
            if (!sleeping) {
                int sc=celebrate?Mint:alert?Amber:Blue;
                Px(g,b,ox,oy,u,8,-2,4+(step%4),1,sc);
                Px(g,b,ox,oy,u,8,0,7-(step%3),1,sc);
                Px(g,b,ox,oy,u,8,2,5,1,0x94a3b8);
            }

            switch (id) {
                case "domovoi":
                    // Cozy bearded house-spirit in red tunic, gold sash & tall fur-trimmed Slav cap
                    Px(g,b,ox,oy,u,-10,-2+bob,14,10,0xb91c1c);
                    Px(g,b,ox,oy,u,-10,4+bob,14,2,0xf59e0b);
                    Px(g,b,ox,oy,u,-11,-12+bob,16,11,0xf3d2b3);
                    Px(g,b,ox,oy,u,-12,-5+bob,18,9,0xe2e8f0);
                    Px(g,b,ox,oy,u,-9,3+bob,12,4,0xcbd5e1);
                    Px(g,b,ox,oy,u,-4,-7+bob,2,2,0xf59e0b);
                    Px(g,b,ox,oy,u,-12,-16+bob,18,5,0x7c2d12);
                    Px(g,b,ox,oy,u,-9,-20+bob,12,4,0x9a3412);
                    Px(g,b,ox,oy,u,-12,-12+bob,18,2,0xfef3c7);
                    Eyes(g,b,ox,oy,u,-8,-10+bob,-1,-10+bob,2,2,0xfbbf24,sleeping,blink);
                    Hands(g,b,ox,oy,u,hl,hr,0xf3d2b3,sipping,step);
                    break;

                case "leshy":
                    // Antlered mossy woodland spirit with glowing emerald eyes & red amanita mushroom
                    Px(g,b,ox,oy,u,-12,-22+bob,2,7,0x785a40);Px(g,b,ox,oy,u,-15,-20+bob,3,2,0x785a40);
                    Px(g,b,ox,oy,u,4,-22+bob,2,7,0x785a40);Px(g,b,ox,oy,u,6,-20+bob,3,2,0x785a40);
                    Px(g,b,ox,oy,u,-10,-2+bob,14,10,0x166534);
                    Px(g,b,ox,oy,u,-11,-14+bob,16,13,0x15803d);
                    Px(g,b,ox,oy,u,-9,-15+bob,12,3,0x22c55e);
                    Px(g,b,ox,oy,u,-13,-6+bob,4,3,0xef4444);Px(g,b,ox,oy,u,-12,-3+bob,2,2,0xfef3c7);
                    Px(g,b,ox,oy,u,-9,-11+bob,12,7,0x0b1f17);
                    Eyes(g,b,ox,oy,u,-7,-9+bob,-1,-9+bob,2,3,0x4ade80,sleeping,blink);
                    if (!sleeping) { int sy=step%10; Px(g,b,ox,oy,u,-16+(sy%3),-6-sy,1,1,0x86efac,200); }
                    Hands(g,b,ox,oy,u,hl,hr,0x785a40,sipping,step);
                    break;

                case "vodyanoy":
                    // Round cheerful swamp/river spirit with reed crown & rising bubbles
                    Px(g,b,ox,oy,u,-12,-4+bob,18,12,0x0f766e);
                    Px(g,b,ox,oy,u,-9,-1+bob,12,8,0x5eead4);
                    Px(g,b,ox,oy,u,-11,-14+bob,16,11,0x0d9488);
                    Px(g,b,ox,oy,u,-12,-16+bob,4,4,0x14b8a6);Px(g,b,ox,oy,u,2,-16+bob,4,4,0x14b8a6);
                    Px(g,b,ox,oy,u,-6,-20+bob,2,6,0x84cc16);Px(g,b,ox,oy,u,-2,-19+bob,2,5,0x65a30d);
                    Eyes(g,b,ox,oy,u,-11,-15+bob,3,-15+bob,2,2,0xfde047,sleeping,blink);
                    Px(g,b,ox,oy,u,-7,-7+bob,8,1,0x115e59);
                    if (!sleeping) { int by=step%10; Px(g,b,ox,oy,u,-15,-5-by,2,2,0x7dd3fc,210); }
                    Hands(g,b,ox,oy,u,hl,hr,0x14b8a6,sipping,step);
                    break;

                case "zmaj":
                    // Cute mini crimson Slavic dragon with flapping wings, horns & fire sparks
                    int flap=(visual=="work"||celebrate)?(fast%2):0;
                    Px(g,b,ox,oy,u,-16,-6-flap+bob,6,7,0x9f1239);Px(g,b,ox,oy,u,-15,-8-flap+bob,4,3,0xbe123c);
                    Px(g,b,ox,oy,u,-10,-3+bob,14,11,0xe11d48);Px(g,b,ox,oy,u,-7,0+bob,8,7,0xfbbf24);
                    Px(g,b,ox,oy,u,-10,-19+bob,2,5,0xfde68a);Px(g,b,ox,oy,u,0,-19+bob,2,5,0xfde68a);
                    Px(g,b,ox,oy,u,-11,-14+bob,16,11,0xe11d48);Px(g,b,ox,oy,u,2,-10+bob,5,5,0xf43f5e);
                    Eyes(g,b,ox,oy,u,-7,-11+bob,0,-11+bob,2,3,0xfef08a,sleeping,blink);
                    if (visual=="work" && fast%3==0) {
                        Px(g,b,ox,oy,u,7,-9+bob,2,2,0xfb923c);Px(g,b,ox,oy,u,9,-11+bob,1,1,0xfef08a);
                    }
                    Hands(g,b,ox,oy,u,hl,hr,0xfb7185,sipping,step);
                    break;

                case "kikimora":
                    // Mischievous violet-hooded house gremlin with owl tufts & big amber eyes
                    Px(g,b,ox,oy,u,-10,-2+bob,14,10,0x5b21b6);
                    Px(g,b,ox,oy,u,-11,-14+bob,16,12,0x7c3aed);
                    int ear=step%6==0?1:0;
                    Px(g,b,ox,oy,u,-14,-17-ear+bob,4,4,0xa78bfa);Px(g,b,ox,oy,u,4,-17-ear+bob,4,4,0xa78bfa);
                    Px(g,b,ox,oy,u,-8,-11+bob,10,7,0x1e1b4b);
                    Eyes(g,b,ox,oy,u,-7,-10+bob,-1,-10+bob,3,3,0xfde047,sleeping,blink);
                    Px(g,b,ox,oy,u,-4,-6+bob,2,2,0xfb923c);
                    Hands(g,b,ox,oy,u,hl,hr,0xc4b5fd,sipping,step);
                    break;

                case "vila":
                    // Moonlit fairy spirit with shimmering wings & star wreath
                    int wing=fast%2==0?1:-1;
                    Px(g,b,ox,oy,u,-17,-10+wing+bob,7,10,0x67e8f9,120);
                    Px(g,b,ox,oy,u,4,-10-wing+bob,6,9,0x67e8f9,120);
                    Px(g,b,ox,oy,u,-9,-2+bob,12,10,0xe0f2fe);
                    Px(g,b,ox,oy,u,-10,-14+bob,14,12,0xf8fafc);
                    Px(g,b,ox,oy,u,-8,-11+bob,10,8,0xfde8d7);
                    Px(g,b,ox,oy,u,-9,-16+bob,12,3,0x7dd3fc);Px(g,b,ox,oy,u,-4,-18+bob,2,2,0xfef08a);
                    Eyes(g,b,ox,oy,u,-6,-9+bob,-1,-9+bob,2,2,0x0284c7,sleeping,blink);
                    Hands(g,b,ox,oy,u,hl,hr,0xfde8d7,sipping,step);
                    break;

                case "bauk":
                    // Shadowy wide-eyed Slavonic night-gremlin peeking from a crooked hood
                    Px(g,b,ox,oy,u,-11,-4+bob,16,12,0x1e1b4b);
                    Px(g,b,ox,oy,u,-12,-15+bob,18,12,0x312e81);
                    Px(g,b,ox,oy,u,-10,-19+bob,14,5,0x4338ca);
                    Px(g,b,ox,oy,u,-9,-11+bob,12,7,0x090b14);
                    Eyes(g,b,ox,oy,u,-7,-9+bob,0,-9+bob,3,3,0x818cf8,sleeping,blink);
                    Hands(g,b,ox,oy,u,hl,hr,0x6366f1,sipping,step);
                    break;

                case "rusalka":
                    // Flowing seafoam water spirit with lilypad crown
                    Px(g,b,ox,oy,u,-10,-2+bob,14,10,0x0f766e);
                    Px(g,b,ox,oy,u,-11,-14+bob,16,14,0x2dd4bf);
                    Px(g,b,ox,oy,u,-8,-11+bob,10,8,0xe6fffa);
                    Px(g,b,ox,oy,u,-10,-16+bob,14,3,0x10b981);Px(g,b,ox,oy,u,-2,-18+bob,4,2,0xf472b6);
                    Eyes(g,b,ox,oy,u,-6,-9+bob,-1,-9+bob,2,2,0x0f766e,sleeping,blink);
                    Hands(g,b,ox,oy,u,hl,hr,0x99f6e4,sipping,step);
                    break;

                case "izbushka":
                    // Mini Baba Yaga chicken-leg hut with glowing warm eyes & puffing chimney!
                    int leg=visual=="work"?(fast%2):0;
                    Px(g,b,ox,oy,u,-7,4+leg,2,4,0xf59e0b);Px(g,b,ox,oy,u,-1,4-leg,2,4,0xf59e0b);
                    Px(g,b,ox,oy,u,-10,-9+bob,14,13,0x78350f);
                    Px(g,b,ox,oy,u,-12,-13+bob,18,5,0x92400e);Px(g,b,ox,oy,u,-9,-17+bob,12,4,0xb45309);
                    Px(g,b,ox,oy,u,0,-21+bob,3,5,0x57534e); // chimney
                    if (!sleeping) { int sm=step%6; Px(g,b,ox,oy,u,1,-23-sm,2,2,0xcbd5e1,190-sm*25); }
                    Eyes(g,b,ox,oy,u,-7,-6+bob,-1,-6+bob,3,3,0xfde047,sleeping,blink);
                    break;

                default:
                    // Polevik: golden harvest field-spirit with wheat crown & fireflies
                    Px(g,b,ox,oy,u,-10,-2+bob,14,10,0x15803d);
                    Px(g,b,ox,oy,u,-11,-13+bob,16,12,0xca8a04);
                    Px(g,b,ox,oy,u,-10,-18+bob,3,5,0xfacc15);Px(g,b,ox,oy,u,-5,-19+bob,3,6,0xfde047);Px(g,b,ox,oy,u,0,-18+bob,3,5,0xfacc15);
                    Eyes(g,b,ox,oy,u,-7,-9+bob,0,-9+bob,2,2,0xfef9c3,sleeping,blink);
                    if (!sleeping) { int fy=step%8; Px(g,b,ox,oy,u,-15+(fy%4),-4-fy,1,1,0xfef08a,220); }
                    Hands(g,b,ox,oy,u,hl,hr,0xfde047,sipping,step);
                    break;
            }

            // State flourishes.
            if (visual=="work") {
                int sp=fast%9;
                Px(g,b,ox,oy,u,2+(sp%3),2-sp,1,1,0x7dd3fc,220);
            } else if (celebrate) {
                int j=step%2;
                Px(g,b,ox,oy,u,11,-17+j,2,2,Mint);
                Px(g,b,ox,oy,u,10,-16+j,4,1,0xbbf7d0);
            } else if (alert) {
                Px(g,b,ox,oy,u,9,-20,7,7,Amber);
                Px(g,b,ox,oy,u,12,-19,1,3,0x0f172a);
                Px(g,b,ox,oy,u,12,-15,1,1,0x0f172a);
            } else if (sleeping) {
                int zy=step%6;
                Px(g,b,ox,oy,u,8,-14-zy,3,1,0x94a3b8,190);
                Px(g,b,ox,oy,u,9,-13-zy,1,1,0x94a3b8,190);
                Px(g,b,ox,oy,u,8,-12-zy,3,1,0x94a3b8,190);
            }
        }

        static void Eyes(Graphics g,SolidBrush b,int ox,int oy,int u,int lx,int ly,int rx,int ry,int w,int h,int col,bool sleep,bool blink)
        {
            if (sleep) {
                Px(g,b,ox,oy,u,lx,ly+1,Math.Max(2,w),1,0x0c0f17);
                Px(g,b,ox,oy,u,rx,ry+1,Math.Max(2,w),1,0x0c0f17);
            } else if (!blink) {
                Px(g,b,ox,oy,u,lx,ly,w,h,col);
                Px(g,b,ox,oy,u,rx,ry,w,h,col);
            }
        }

        static void Hands(Graphics g,SolidBrush b,int ox,int oy,int u,int hl,int hr,int col,bool sip,int step)
        {
            if (sip) {
                // Warm mug with rising steam
                Px(g,b,ox,oy,u,-1,3,4,4,0xd97706);
                Px(g,b,ox,oy,u,3,4,1,2,0xd97706);
                int s=step%5;
                Px(g,b,ox,oy,u,0,1-s,1,1,0xe2e8f0,200-s*35);
                return;
            }
            Px(g,b,ox,oy,u,-3,5+hl,3,2,col);
            Px(g,b,ox,oy,u,2,5+hr,3,2,col);
        }
    }
}
