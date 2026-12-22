using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Linq;
using System.Collections.Generic;

namespace PipDesk
{
    internal static class Landscape
    {
        public static Color ColorOf(int rgb,int alpha=255){return Color.FromArgb(alpha,(rgb>>16)&255,(rgb>>8)&255,rgb&255);}
        static void Rect(Graphics g,int color,int x,int y,int w,int h,int a=255){
            using(var b=new SolidBrush(ColorOf(color,a)))g.FillRectangle(b,x,y,w,h);
        }
        static void Circle(Graphics g,int color,int x,int y,int r,int a=255){
            using(var b=new SolidBrush(ColorOf(color,a)))g.FillEllipse(b,x-r,y-r,2*r,2*r);
        }
        static void Ridge(Graphics g,int w,int h,int y,float a,int seed,int color,float shift) {
            var rng=new Random(seed);
            var path=new List<PointF>();
            float z=0,d=0;
            for(int x=-2;x<=w+2;x++){
                d=d*.69f+(float)(rng.NextDouble()-.5)*a*.050f;
                z=z*.93f+d;
                float v=y+a*(float)(.6*Math.Sin(x*.014+shift)+.23*Math.Sin(x*.040+shift*4)+.09*Math.Cos(x*.073+seed)+.03*Math.Cos(x*.237))+z;
                path.Add(new PointF(x,v));
            }
            path.Add(new PointF(w+2,h));path.Add(new PointF(-2,h));
            using(var b=new SolidBrush(ColorOf(color)))g.FillPolygon(b,path.ToArray());
        }
        static void Pine(Graphics g,int x,int bottom,int h,int col){
            using(var b=new SolidBrush(ColorOf(col))){
                g.FillRectangle(b,x-h/48,bottom-h*.58f,Math.Max(2,h/24),h*.6f);
                for(int tier=0;tier<5;tier++){
                    int y=bottom-h+tier*h/7,r=Math.Max(2,(tier+2)*h/32);
                    g.FillPolygon(b,new[]{new Point(x,y),new Point(x+r,y+h/3),new Point(x,y+h/3-h/35),new Point(x-r,y+h/3)});
                }
            }
        }
        // Fixed film grain. Static, so it never adds USB traffic after the first frame.
        internal static void Texture(Bitmap image){
            var bits=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            try{
                var a=new byte[bits.Stride*bits.Height];
                Marshal.Copy(bits.Scan0,a,0,a.Length);
                var rng=new Random(728);
                for(int i=0;i<a.Length;i+=4){
                    int n=rng.Next(-4,5);
                    for(int j=0;j<3;j++)a[i+j]=(byte)Math.Max(0,Math.Min(255,a[i+j]+n));
                }
                Marshal.Copy(a,0,bits.Scan0,a.Length);
            }finally{image.UnlockBits(bits);}
        }
        public static Bitmap Paint(Theme theme,int width,int height,bool full) {
            var bmp=new Bitmap(width,height);
            var p=theme.Palette;
            int w=width,h=height;
            int horizon=(int)(h*(full?.49:.65));
            bool night=theme.Scene=="city",forest=theme.Scene=="forest";
            using(var g=Graphics.FromImage(bmp)) {
                g.SmoothingMode=SmoothingMode.AntiAlias;
                g.Clear(ColorOf(p[7]));
                var bounds=new Rectangle(0,-1,w,horizon+22);
                using(var brush=new LinearGradientBrush(bounds,ColorOf(p[0]),ColorOf(p[2]),90f)) {
                    brush.InterpolationColors=new ColorBlend{Colors=new[]{ColorOf(p[0]),ColorOf(p[1]),ColorOf(p[2])},Positions=new[]{0f,.59f,1f}};
                    g.FillRectangle(brush,bounds);
                }
                var rng=new Random(1804);
                int sx=(int)(w*(full?.76:.72)),sy=horizon-(full?34:18),sun=full?24:16;
                for(int i=0;i<(night?88:24);i++) {
                    int x=rng.Next(w),y=rng.Next(Math.Max(1,sy-15));
                    Circle(g,0xfffcdd,x,y,1,rng.Next(60,175));
                }
                for(int i=78;i>0;i-=2)Circle(g,p[3],sx,sy,i,3);
                Circle(g,p[3],sx,sy,sun);
                if(night)Circle(g,p[1],sx+9,sy-7,sun-2);
                for(int i=0;i<9;i++){
                    int x=rng.Next(w)-15,y=rng.Next(15,Math.Max(16,horizon-12)),l=rng.Next(18,73);
                    Rect(g,p[3],x,y,l,1,55);Rect(g,p[3],x+l/2,y-2,l/4,2,38);
                }
                for(int j=0;j<3;j++){
                    int bottom=horizon+18+j*h/14;
                    if(night) {
                        for(int x=-24;x<w;){
                            int size=rng.Next(10,36),a=rng.Next(8,Math.Max(12,h/4)),y=bottom-a;
                            Rect(g,p[j+4],x,y,size,h-y);
                            if(a>h/6)Rect(g,p[j+4],x+4,y-8,3,11);
                            for(int xx=x+3;xx<x+size-3;xx+=5)for(int yy=y+4;yy<bottom;yy+=7)
                                if(rng.Next(100)<23)Rect(g,p[3],xx,yy,2,3,rng.Next(45,180));
                            x+=size+1;
                        }
                    } else {
                        Ridge(g,w,h,horizon+j*h/13,h*.094f,705+j,p[4+j],j*2.7f+1.6f);
                        if(forest || j==2)for(int x=0;x<w;x+=rng.Next(3,10)){
                            int floor=bottom+(int)(h*.043*Math.Cos(x*.03));
                            Pine(g,x,floor,rng.Next(8,Math.Max(10,h/(forest?6:11))),p[j+4]);
                        }
                    }
                }
                int ground=full?h-76:h-13;
                if(full) {
                    for(int i=0;i<34;i++){
                        int x=rng.Next(w),y=rng.Next(horizon+24,Math.Max(horizon+25,ground));
                        Rect(g,p[2],x,y,rng.Next(4,31),1,38);
                    }
                    if(!night) {
                        for(int i=0;i<13;i++){
                            int x=i<7?rng.Next(w/5):w-rng.Next(w/5);
                            int tree=rng.Next(27,Math.Max(38,h/(forest?2:3)));
                            Pine(g,x,ground+7,tree,p[7]);
                        }
                    }
                    Ridge(g,w,h,ground+2,9,13,p[7],.5f);
                    Rect(g,p[7],0,ground+8,w,h-ground-8);
                    for(int i=0;i<38;i++) {
                        int x=rng.Next(w),y=ground+rng.Next(-3,6);
                        Rect(g,p[3],x,y,rng.Next(2,8),1,rng.Next(16,54));
                    }
                } else {
                    // Band above the session rows: the companion stands on this ground strip.
                    Ridge(g,w,h,ground+1,3,13,p[7],.5f);
                    Rect(g,p[7],0,ground+3,w,h-ground-3);
                }
            }
            Texture(bmp);
            return bmp;
        }
        // A rounded rectangle with exact edge coverage. GDI+ curves come out uneven from side to side,
        // which shows at 16 px.
        static void Block(Bitmap image,int rgb,int left,int top,int w,int h,double radius){
            double r=Math.Min(radius,Math.Min(w,h)/2.0);
            for(int y=0;y<h;y++)for(int x=0;x<w;x++){
                double dx=Math.Max(0,Math.Max(r-x-.5,x+.5-w+r)),dy=Math.Max(0,Math.Max(r-y-.5,y+.5-h+r));
                double cover=r<.5?1:Math.Max(0,Math.Min(1,r+.5-Math.Sqrt(dx*dx+dy*dy)));
                if(cover==0)continue;
                var under=image.GetPixel(left+x,top+y);
                image.SetPixel(left+x,top+y,under.A==0?ColorOf(rgb,(int)Math.Round(255*cover)):
                    ColorOf(GridArt.Blend(under.ToArgb()&0xffffff,rgb,cover)));
            }
        }
        // Pip, a small desk screen with a face. Drawn for each size on whole pixels, so 16 px stays sharp.
        // Teal on purpose: orange, green and blue mean a session state everywhere else.
        public static Bitmap Icon(int size){
            Func<double,int> px=part=>Math.Max(1,(int)Math.Round(size*part));
            var image=new Bitmap(size,size,System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            const int body=0x1fa294,eyes=0xfff6e6;
            int foot=px(.12),screen=size-foot-px(.06),side=px(.25);
            Block(image,body,0,0,size,screen,size*.2);
            Block(image,body,side,size-foot,size-2*side,foot,foot/2.0);
            int wide=px(.13),tall=px(.28),inset=px(.26),top=(screen-tall)/2;
            double round=size<32?0:wide/2.0;
            Block(image,eyes,inset,top,wide,tall,round);
            Block(image,eyes,size-inset-wide,top,wide,tall,round);
            return image;
        }
    }
}
