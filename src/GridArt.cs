using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PipDesk
{
    // Original artwork in panel pixels. No font glyphs, downloads or image files.
    internal static class GridArt
    {
        public static int Blend(int a,int b,double t){
            t=Math.Min(1,Math.Max(0,t));
            int r=(int)Math.Round((a>>16)*(1-t)+(b>>16)*t);
            int g=(int)Math.Round(((a>>8)&255)*(1-t)+((b>>8)&255)*t);
            int blue=(int)Math.Round((a&255)*(1-t)+(b&255)*t);
            return (r<<16)|(g<<8)|blue;
        }
        // Trace color identifies a physical position. Status only changes the meter.
        internal static readonly int[] Accent={0x39deff,0xb697ff,0x4fe9b8,0xff85ad,0xc0e968,0x70a2ff};
        // Each (x,y) pair is a node on one printed track. Keep level sections
        // between 45-degree bends so even a stationary frame is easy to follow.
        static readonly int[][] Paths={
            new[]{9,11, 33,11, 39,5, 58,5, 70,17, 91,17, 97,11, 151,11},
            new[]{9,11, 48,11, 54,17, 71,17, 83,5, 112,5, 118,11, 151,11},
            new[]{9,11, 24,11, 30,17, 54,17, 60,11, 93,11, 99,5, 128,5, 134,11, 151,11},
            new[]{9,11, 44,11, 50,5, 71,5, 77,11, 112,11, 118,17, 136,17, 142,11, 151,11},
            new[]{9,11, 25,11, 31,5, 53,5, 59,11, 75,11, 81,17, 103,17, 115,5, 131,5, 137,11, 151,11},
            new[]{9,11, 35,11, 41,17, 75,17, 87,5, 101,5, 113,17, 125,17, 131,11, 151,11}
        };
        static int Y(int[] path,int x){
            for(int j=2;j<path.Length;j+=2){
                if(x<=path[j])return path[j-1]+(path[j+1]-path[j-1])*(x-path[j-2])/(path[j]-path[j-2]);
            }
            return 11;
        }
        public static Bitmap Trace(int i,int background,bool mono=false){
            var strip=new Bitmap(160,22);
            int color=mono?0xaaaaaa:Accent[i];
            var path=Paths[i];
            var nodes=new Point[path.Length/2];
            for(int n=0;n<nodes.Length;n++)nodes[n]=new Point(path[2*n],path[2*n+1]);
            using(var g=Graphics.FromImage(strip))
            using(var b=new SolidBrush(Landscape.ColorOf(Blend(background,color,.18)))){
                g.Clear(Landscape.ColorOf(background));
                for(int y=3;y<22;y+=8)for(int x=9;x<152;x+=8)g.FillRectangle(b,x,y,1,1);
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var line=new Pen(Landscape.ColorOf(Blend(background,color,.33)),1)){
                    for(int side=-1;side<=1;side+=2){
                        int offset=side==1?6:-6;
                        for(int x=9;x<=151;x++){
                            int y=Y(path,x)+offset;
                            if(y<2 || y>20)continue;
                            if(x%48==9)g.FillEllipse(b,x-1,y-1,3,3);
                            else if(x<151)g.DrawLine(line,x,y,x+1,Y(path,x+1)+offset);
                        }
                    }
                }
                foreach(int width in new[]{9,5,3,1}){
                    var ink=Landscape.ColorOf(color,width==1?230:width==3?77:width==5?30:13);
                    using(var pen=new Pen(ink,width)){pen.LineJoin=LineJoin.Round;g.DrawLines(pen,nodes);}
                }
                foreach(int x in new[]{9,151}){
                    b.Color=Landscape.ColorOf(color);g.FillEllipse(b,x-2,9,4,4);
                    b.Color=Landscape.ColorOf(Blend(color,0xffffff,.75));g.FillRectangle(b,x,11,1,1);
                }
            }
            return strip;
        }
        // Only a small leading contact and its tail change, not the entire strip.
        public static void Pulse(Graphics g,int index,int y,long ms,SolidBrush brush,bool mono=false){
            int x=17+(int)((ms/250+index*7)%32)*4;
            int color=mono?0xffffff:Accent[index];
            for(int k=7;k>=0;k--){
                int yy=y+Y(Paths[index],x-k);
                brush.Color=Landscape.ColorOf(color,170-19*k);
                g.FillRectangle(brush,x-k,yy-2,2,5);
                brush.Color=Landscape.ColorOf(Blend(color,0xffffff,.95-.12*k));
                g.FillRectangle(brush,x-k,yy-1,2,2);
            }
        }

        static readonly string[] Question={"11110","00011","00011","01110","01100","00000","01100"};
        // 29 x 18 operator. A lock alternates a press and a sip in the same footprint.
        public static void Worker(Graphics g,int state,int tick,long? lockedFor,int tone,SolidBrush brush,bool mono=false){
            const int ink=0x060e19;
            int light=state==3?0x718092:0xc6d6e0;
            Action<int,int,int,int,int> b=(x,y,w,h,c)=>{
                // Retain the sprite's shading. Only the request accent gets a hue.
                if(mono && c!=tone)c=((c>>8)&255)*0x010101;
                brush.Color=Landscape.ColorOf(c);g.FillRectangle(brush,x+121,y+5,w,h);
            };
            bool locked=lockedFor.HasValue;
            int n=state==0 && tick%12>0 && tick%12<=2?1:state==3?2:0;
            b(3,10,10,7,ink);b(5,11,7,5,light);b(6,13,4,2,0x4e657e);
            b(3,n,9,11,ink);b(1,2+n,13,8,ink);b(3,1+n,9,9,light);b(2,3+n,11,6,light);
            b(4,1+n,5,1,0xffffff);b(5,4+n,9,5,ink);b(7,4+n,6,1,0x263448);
            b(1,4+n,2,5,tone);b(0,5+n,2,3,0x586471);
            bool blink=state==3 || (state==0 && tick%24==17);
            for(int x=7;x<12;x+=4)b(x,blink?7+n:5+n,blink?2:1,blink?1:3,tone);
            b(1,17,28,1,0x556478);b(2,16,26,1,0x192b42);
            if(locked){
                long clock=lockedFor.Value%12000;
                bool lift=clock<8000;
                int rise=(int)Math.Round((1-Math.Cos(Math.PI*clock/(lift?1000:2000)))*(lift?5:3.5));
                int hand=13-rise;
                b(10,12,5,2,light);b(14,hand,2,14-hand,light);b(16,hand,4,2,light);
                if(lift){
                    b(15,hand-1,13,2,light);b(16,hand-3,3,6,tone);b(24,hand-3,3,6,tone);
                }else{
                    int cup=19-rise/2;
                    b(cup,hand-2,6,5,0xffdfaa);b(cup,hand-2,6,1,0x885735);
                    b(cup+6,hand-1,2,3,0xf6c482);b(cup+1,hand-5,1,2,light);
                }
            }else if(state==1 || state==5){
                b(18,1,9,10,tone);b(17,2,11,8,tone);b(18,10,2,3,tone);
                for(int j=0;j<Question.Length;j++)for(int m=0;m<5;m++)
                    if(Question[j][m]=='1')b(20+m,2+j,1,1,ink);
                b(12,13,4,2,light);b(15,10,2,4,light);
            }else{
                b(18,5,11,10,ink);b(19,6,9,8,0x253a50);b(21,15,4,1,light);
                int lift=state==0 && tick%4<=1?1:0;
                b(10,14-lift,7,2,light);b(13,14-lift,2,2,tone);
                if(state==0){
                    b(20,7,5,1,tone);b(21,9,6,1,tone);b(21,11,3,1,tone);
                    if(tick%6<3)b(25,11,1,1,light);
                }else if(state==2){
                    for(int j=0;j<3;j++)b(20+j,9+j,2,2,tone);
                    for(int j=0;j<5;j++)b(22+j,11-j,2,2,tone);
                }else if(state==3)b(21,10,5,1,tone);
                else for(int j=0;j<5;j++){b(21+j,8+j,2,1,tone);b(25-j,8+j,2,1,tone);}
            }
        }
    }
}
