using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PipDesk
{
    // "Drava": a Slavonian river after dark. Each visible row is a night-fishing float whose
    // glowing tip uses the row's colour: it bobs while working, is pulled under with a
    // blinking tip when it needs you, and a fish breaks the surface when it finishes.
    // An angler's silhouette keeps watch from the near bank with a lantern.
    // Everything that moves is small, so frames stay a few kilobytes over USB.
    internal static class River
    {
        public const string Scene="river";

        // Sky follows the real hour: day, dusk (and dawn), night.
        public enum Phase { Day, Dusk, Night }
        public static Phase PhaseAt(DateTime local){
            int h=local.Hour;
            if(h>=20 || h<5)return Phase.Night;
            if(h>=16 || h<8)return Phase.Dusk;
            return Phase.Day;
        }

        sealed class Look {
            public int SkyTop,SkyMid,Horizon,Light,Glow,Trees,Spire,WaterTop,WaterBottom,Shine,Bank,Silhouette,Rod,Fish;
            public bool Stars,Town,Moon;
        }
        static readonly Dictionary<Phase,Look> Looks=new Dictionary<Phase,Look>{
            {Phase.Night,new Look{SkyTop=0x08131f,SkyMid=0x0f2334,Horizon=0x1f3b4a,Light=0xf2e7cb,Glow=0x9fb9c4,Trees=0x07111a,Spire=0x0a1620,
                WaterTop=0x10283a,WaterBottom=0x07141f,Shine=0xc9d6d4,Bank=0x050c12,Silhouette=0x03080d,Rod=0x3a5263,Fish=0xa9bcc6,Stars=true,Town=true,Moon=true}},
            {Phase.Dusk,new Look{SkyTop=0x16223f,SkyMid=0x4a4a6c,Horizon=0xc98a6c,Light=0xffd9a8,Glow=0xffb38a,Trees=0x141a2a,Spire=0x1a2033,
                WaterTop=0x3b3d5a,WaterBottom=0x111a2b,Shine=0xffcfa0,Bank=0x0b0f1a,Silhouette=0x07090f,Rod=0x6b6a82,Fish=0xc9b4a6,Stars=true,Town=true,Moon=false}},
            {Phase.Day,new Look{SkyTop=0x5d8fb0,SkyMid=0x8db7cb,Horizon=0xd3e4e2,Light=0xfffbe9,Glow=0xffffff,Trees=0x2b4a45,Spire=0x3a4f52,
                WaterTop=0x5f8e9a,WaterBottom=0x23434f,Shine=0xf4fbf8,Bank=0x1a2a26,Silhouette=0x111c1a,Rod=0x2a3a3c,Fish=0x24383a,Stars=false,Town=false,Moon=false}},
        };

        const int Horizon=64, Lane=86, NearLane=100;
        const int LightX=290, LightY=24;   // moon or sun, clear of the small stars in the corner
        const int Blue=0x94d1ff, Mint=0x7cebbd, Amber=0xffc365, Coral=0xff9688;

        static int Mix(int a,int b){
            unchecked{
                uint h=(uint)a*0x9E3779B1u^(uint)b*0x85EBCA77u;
                h^=h>>15;h*=0xC2B2AE3Du;h^=h>>13;
                return (int)(h&0x7fffffff);
            }
        }
        static int LightAt(int w){return w*LightX/480;}

        // The still part of the band, painted once per phase and size.
        public static Bitmap Paint(int w,int h,Phase phase){
            var look=Looks[phase];
            var bmp=new Bitmap(w,h);
            using(var g=Graphics.FromImage(bmp)){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var sky=new LinearGradientBrush(new Rectangle(0,-1,w,Horizon+2),Landscape.ColorOf(look.SkyTop),Landscape.ColorOf(look.Horizon),90f)){
                    sky.InterpolationColors=new ColorBlend{Colors=new[]{Landscape.ColorOf(look.SkyTop),Landscape.ColorOf(look.SkyMid),Landscape.ColorOf(look.Horizon)},Positions=new[]{0f,.62f,1f}};
                    g.FillRectangle(sky,0,0,w,Horizon+1);
                }
                var rng=new Random(1901);
                if(look.Stars){
                    for(int i=0;i<46;i++){
                        int x=rng.Next(w),y=rng.Next(Horizon-14);
                        if(x>w-48 && y<34)continue; // the small stars live here
                        Dot(g,x,y,1,0xdfe8ec,phase==Phase.Night?60+rng.Next(110):30+rng.Next(50));
                    }
                }
                int lx=LightAt(w);
                if(phase==Phase.Night){
                    Disk(g,lx,LightY,16,look.Glow,18);Disk(g,lx,LightY,10,look.Glow,30);Disk(g,lx,LightY,6,look.Light,255);
                    Disk(g,lx+2,LightY-1,5,0xdcd0b2,140); // a soft terminator, not a cartoon crescent
                }else if(phase==Phase.Dusk){
                    Disk(g,lx,Horizon-6,26,look.Glow,40);Disk(g,lx,Horizon-6,15,look.Glow,70);Disk(g,lx,Horizon-4,8,look.Light,230);
                }else{
                    Disk(g,lx,LightY,18,look.Glow,40);Disk(g,lx,LightY,8,look.Light,255);
                }
                FarBank(g,w,look);
                using(var water=new LinearGradientBrush(new Rectangle(0,Horizon,w,h-Horizon+1),Landscape.ColorOf(look.WaterTop),Landscape.ColorOf(look.WaterBottom),90f))
                    g.FillRectangle(water,0,Horizon,w,h-Horizon);
                // Long, faint current lines.
                for(int i=0;i<26;i++){
                    int y=Horizon+3+rng.Next(h-Horizon-10),x=rng.Next(w),len=10+rng.Next(50);
                    Bar(g,x,y,len,1,look.Shine,phase==Phase.Day?40:16);
                }
                // The light's still reflection; the shimmer on top of it moves.
                for(int y=Horizon+2;y<h-8;y+=3)Bar(g,lx-6+((y*7)%5)-2,y,12-((y*3)%7),1,look.Shine,phase==Phase.Day?50:34);
                NearBank(g,w,h,look);
            }
            Landscape.Texture(bmp);
            return bmp;
        }

        static void FarBank(Graphics g,int w,Look look){
            var rng=new Random(4517);
            using(var b=new SolidBrush(Landscape.ColorOf(look.Trees))){
                // Willows: low rounded crowns along the whole bank.
                for(int x=-10;x<w+10;x+=7+rng.Next(9)){
                    int r=5+rng.Next(6);
                    g.FillEllipse(b,x-r,Horizon-r-2-rng.Next(4),2*r,2*r+4);
                }
                // Poplars: tall narrow spires, the Slavonian skyline.
                for(int i=0;i<9;i++){
                    int x=rng.Next(w-60),hgt=18+rng.Next(16),wid=4+rng.Next(3);
                    g.FillEllipse(b,x,Horizon-hgt,wid,hgt+3);
                }
                g.FillRectangle(b,0,Horizon-3,w,4);
            }
            // A village church spire on the far bank.
            int sx=w-82,base0=Horizon-2;
            using(var b=new SolidBrush(Landscape.ColorOf(look.Spire))){
                g.FillRectangle(b,sx-4,base0-22,9,22);
                g.FillPolygon(b,new[]{new PointF(sx-4.5f,base0-22),new PointF(sx+.5f,base0-40),new PointF(sx+5.5f,base0-22)});
                g.FillRectangle(b,sx-14,base0-10,10,10);
                g.FillPolygon(b,new[]{new PointF(sx-15,base0-10),new PointF(sx-9,base0-15),new PointF(sx-3,base0-10)});
            }
            if(look.Town){
                for(int i=0;i<11;i++){
                    int x=w*55/100+rng.Next(w*40/100),y=Horizon-3-rng.Next(4);
                    Bar(g,x,y,2,1,0xffc27a,120+rng.Next(100));
                }
                Bar(g,sx,base0-14,1,2,0xffc27a,170);
            }
        }

        static void NearBank(Graphics g,int w,int h,Look look){
            using(var b=new SolidBrush(Landscape.ColorOf(look.Bank))){
                g.FillPolygon(b,new[]{new Point(0,h-26),new Point(30,h-24),new Point(70,h-19),new Point(104,h-12),new Point(124,h-6),new Point(124,h),new Point(0,h)});
                g.FillRectangle(b,0,h-4,w,4);
                var rng=new Random(77);
                for(int x=0;x<w;x+=2+rng.Next(5))g.FillRectangle(b,x,h-5-rng.Next(3),1,3);
                // Reeds at the water's edge.
                foreach(int rx in new[]{100,106,111,w-26,w-21,w-14}){
                    int top=h-30-rng.Next(10);
                    g.FillRectangle(b,rx,top,1,h-top);
                    g.FillRectangle(b,rx-1,top+2,3,5);
                }
            }
        }

        static void Disk(Graphics g,int x,int y,float r,int color,int alpha){
            using(var b=new SolidBrush(Landscape.ColorOf(color,alpha)))g.FillEllipse(b,x-r,y-r,2*r,2*r);
        }
        static void Dot(Graphics g,int x,int y,int size,int color,int alpha){
            using(var b=new SolidBrush(Landscape.ColorOf(color,alpha)))g.FillRectangle(b,x,y,size,size);
        }
        static void Bar(Graphics g,int x,int y,int w,int h,int color,int alpha=255){
            using(var b=new SolidBrush(Landscape.ColorOf(color,alpha)))g.FillRectangle(b,x,y,w,h);
        }

        static int Tone(string glyph){
            switch(glyph){
                case Glyphs.Running:return Blue;
                case Glyphs.Done:return Mint;
                case Glyphs.Paused:return Amber;
                case Glyphs.Stopped:return Coral;
                default:return 0x4a6270;
            }
        }

        // Where float i of n sits: spread over open water, alternating a far and a near lane.
        public static Point Spot(int i,int n,int w){
            int left=w*150/480,right=w-24;
            int x=left+(right-left)*(2*i+1)/(2*Math.Max(1,n));
            return new Point(x,(i%2==0)?Lane:NearLane);
        }

        // top: the first sky row not covered by the widget header.
        public static void Draw(Graphics g,int w,int h,int top,PanelRow[] rows,int count,long ms,DateTime local,long? lockedFor){
            var phase=PhaseAt(local);
            var look=Looks[phase];
            var old=g.Save();
            g.SmoothingMode=SmoothingMode.None;
            int step=(int)(ms/250);
            if(look.Stars)Twinkle(g,w,top,step);
            if(look.Stars)Meteor(g,w,top,ms);
            Shimmer(g,w,h,step,look,phase);
            if(look.Town){
                // A red light on the spire, one second on, one off.
                if(ms/1000%2==0)Bar(g,w-82,Horizon-43,1,1,0xff5a4a);
            }
            int n=Math.Min(rows.Length,count);
            for(int i=0;i<n;i++)Float(g,rows[i],Spot(i,n,w),ms,look,i);
            Angler(g,46,h-20,ms,lockedFor,look);
            g.Restore(old);
        }

        static void Twinkle(Graphics g,int w,int top,int step){
            var rng=new Random(1901);
            for(int i=0;i<46;i++){
                int x=rng.Next(w),y=rng.Next(Horizon-14);rng.Next(110);
                if((x>w-48 && y<34) || y<top+1)continue;
                int roll=Mix(i,step)%24;
                if(roll==0)Bar(g,x,y,1,1,0xffffff);
                else if(roll==1){Bar(g,x,y,1,1,0xffffff);Bar(g,x-1,y,3,1,0xdfe8ec,90);Bar(g,x,y-1,1,3,0xdfe8ec,90);}
            }
        }

        // A short meteor every minute or two, in the open sky left of the light.
        static void Meteor(Graphics g,int w,int top,long ms){
            long slot=ms/80000;
            long start=slot*80000+Mix((int)slot,77)%60000;
            long t=ms-start;
            if(t<0 || t>=500)return;
            int sx=20+Mix((int)slot,5)%(Math.Max(40,LightAt(w)-90)),sy=top+6+Mix((int)slot,9)%14;
            int p=(int)(t/125);
            for(int k=0;k<4;k++){
                int a=255-k*60;
                Bar(g,sx+(p*6)-k*3,sy+(p*2)-k,2,1,0xf4f7f8,Math.Max(30,a));
            }
        }

        static void Shimmer(Graphics g,int w,int h,int step,Look look,Phase phase){
            int lx=LightAt(w);
            for(int y=Horizon+3,k=0;y<h-10;y+=4,k++){
                int roll=Mix(k,step);
                int width=2+roll%7,off=(roll>>4)%9-4;
                Bar(g,lx+off-width/2,y,width,1,look.Shine,phase==Phase.Day?120:150);
            }
        }

        // A night float: a pale stem and a glowing tip in the row's colour, with its reflection.
        static void Stem(Graphics g,int x,int y,int height,int wid,int tone,bool lit,Look look,bool far){
            int tip=far?3:4,tw=far?2:3;
            if(look.Stars && lit){
                Disk(g,x+wid/2,y-height-tip/2,far?5:7,tone,34);
                Disk(g,x+wid/2,y-height-tip/2,far?3:4,tone,70);
            }
            Bar(g,x,y-height,wid,height,0xd7dde0,lit?220:150);
            Bar(g,x-(tw-wid)/2,y-height-tip,tw,tip,lit?tone:Dim(tone));
            if(lit)Bar(g,x-(tw-wid)/2,y+2,tw,far?1:2,tone,look.Stars?90:60);   // reflection
        }
        static int Dim(int rgb){return ((rgb>>17)&0x7f)<<16|((rgb>>9)&0x7f)<<8|((rgb>>1)&0x7f);}

        static void Float(Graphics g,PanelRow row,Point at,long ms,Look look,int index){
            bool far=at.Y==Lane;
            int stem=far?5:8, wid=far?1:2;
            int tone=InputPulse.Active(row)?InputPulse.Orange(ms):Tone(row.Glyph);
            int phase=row.Phase+index*3;
            int x=at.X,y=at.Y;
            switch(row.Glyph){
                case Glyphs.Running:{
                    int bob=new[]{0,0,1,1,0,0,-1,-1}[(int)((ms/250+phase)%8)];
                    Ripple(g,x,y,ms+phase*311,2000,look,far);
                    Stem(g,x,y+bob,stem,wid,tone,true,look,far);
                    break;
                }
                case Glyphs.Paused:{
                    // A request dips the float. Its orange tip breathes without blinking.
                    Ring(g,x,y,far?5:7,look,110);Ring(g,x,y,far?8:12,look,55);
                    Stem(g,x,y,far?1:2,wid,tone,true,look,far);
                    break;
                }
                case Glyphs.Done:
                    Stem(g,x,y,stem,wid,tone,true,look,far);
                    Jump(g,x,y,row.Age,look,far);
                    break;
                case Glyphs.Stopped:
                    Stem(g,x,y,stem-3,wid,tone,true,look,far);
                    break;
                default:
                    // Idle: the float lies flat on the water, no light.
                    Bar(g,x-(far?2:3),y,far?5:7,1,0x8193a0,150);
                    break;
            }
        }

        static void Ring(Graphics g,int x,int y,int r,Look look,int alpha){
            int ry=Math.Max(1,r/3);
            Bar(g,x-r,y,2,1,look.Shine,alpha);Bar(g,x+r-1,y,2,1,look.Shine,alpha);
            Bar(g,x-r+2,y-ry,2*r-3,1,look.Shine,alpha/2);Bar(g,x-r+2,y+ry,2*r-3,1,look.Shine,alpha);
        }
        static void Ripple(Graphics g,int x,int y,long t,int period,Look look,bool far){
            long p=(t/250*250)%period;
            int r=(far?2:3)+(int)(p*(far?6:9)/period);
            int alpha=(int)(110-p*100/period);
            Ring(g,x,y,r,look,alpha);
        }

        // The one authored moment: a fish breaks the surface beside a finished float.
        static void Jump(Graphics g,int x,int y,long age,Look look,bool far){
            if(age<0 || age>=2400)return;
            int span=far?14:22,height=far?10:16;
            if(age<1400){
                double p=age/1400.0;
                int fx=x+4+(int)(span*p),fy=y-(int)(Math.Sin(Math.PI*p)*height);
                int body=look.Fish;
                bool up=p<.5;
                int len=far?5:8;
                Bar(g,fx-len/2,fy,len,far?2:3,body);
                Bar(g,up?fx-len/2-2:fx+len/2,up?fy+1:fy-2,2,far?2:3,body);   // tail
                Bar(g,up?fx+len/2:fx-len/2-1,up?fy-1:fy+1,1,2,body);         // head
                if(p<.18){Bar(g,x+3,y-2,1,1,look.Shine);Bar(g,x+6,y-3,1,1,look.Shine);}
            }
            int rings=(int)Math.Max(0,age-1300);
            if(rings>0 && rings<1100){
                int r=2+rings*(far?7:10)/1100;
                Ring(g,x+4+span,y,r,look,120-rings*100/1100);
            }
        }

        // The angler, a silhouette on a low stool facing the water. 2-pixel cells.
        static void Angler(Graphics g,int x,int ground,long ms,long? lockedFor,Look look){
            int ink=look.Silhouette;
            Action<int,int,int,int,int> c=(cx,cy,cw,ch,col)=>Bar(g,x+cx*2,ground+cy*2,cw*2,ch*2,col);
            // Lantern on the ground behind, with a warm pool of light that breathes.
            int flick=new[]{0,6,-4,10,2,-6,8,-2}[(int)(ms/250%8)];
            bool dark=look.Stars;
            if(dark){
                Disk(g,x-14,ground-3,15,0xffb35a,22+flick/2);
                Disk(g,x-14,ground-3,7,0xffb35a,46+flick);
            }
            c(-9,-4,3,4,ink);c(-8,-3,1,2,dark?0xffcf86:0x4a5552);c(-9,-5,3,1,ink);
            // Stool.
            c(-2,-4,1,4,ink);c(3,-4,1,4,ink);c(-3,-5,7,1,ink);
            // Legs: thighs forward, shins down, boots.
            c(-1,-7,9,2,ink);c(7,-6,2,6,ink);c(7,-1,4,1,ink);
            // Back, hunched, and the jacket.
            c(-3,-14,6,8,ink);c(-4,-13,1,6,ink);c(3,-13,1,5,ink);
            bool locked=lockedFor.HasValue;
            long t=locked?lockedFor.Value%9000:0;
            bool glance=!locked && ms%23000>21500;
            // Head with a knit cap.
            c(-2,-19,5,5,ink);c(-2,-20,5,1,ink);c(-1,-21,3,1,ink);
            if(glance)c(-3,-17,1,1,ink);else c(3,-17,1,1,ink);
            // A faint rim of lantern light on the back, and moonlight on the cap and shoulders.
            if(dark){
                c(-4,-12,1,4,0x3a2a1c);
                c(-1,-21,3,1,0x1f3446);c(-2,-20,1,1,0x1f3446);c(0,-14,3,1,0x1a2c3c);
            }
            // Rod in a rest, pointing out over the water.
            using(var pen=new Pen(Landscape.ColorOf(look.Rod),1)){
                var mode=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
                g.DrawLine(pen,x+10,ground-12,x+112,ground-60);
                g.SmoothingMode=mode;
            }
            c(5,-7,1,3,ink);
            if(!locked){
                // Hands on the rod.
                c(3,-12,4,2,ink);c(6,-11,2,2,ink);
                return;
            }
            // Locked: pour from the thermos and drink, on a slow loop.
            int lift=t<1500?(int)(t*5/1500):t<6000?5:t<7500?5-(int)((t-6000)*5/1500):0;
            c(3,-11-lift/2,3,2,ink);c(5,-12-lift,2,3,0x8a7b66);
            if(lift>=5){
                int s=(int)(ms/250%6);
                Bar(g,x+12,ground-28-2*s,1,1,0xcfd8dc,160-s*24);
                Bar(g,x+14,ground-32-2*((s+3)%6),1,1,0xcfd8dc,160-((s+3)%6)*24);
            }
            c(-6,-2,2,3,0x2c3a44);   // the thermos by the stool
        }
    }
}
