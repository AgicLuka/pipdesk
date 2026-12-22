using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace PipDesk
{
    // An original field robot, built in pixel coordinates. y=0 is the ground plane.
    internal static class CompanionArt
    {
        const int Ink=0x141d2a, Rim=0x313f54, Steel=0x67778c, Silver=0xcad3d6, Cream=0xffe6bd,
            Orange=0xff9556, Shadow=0xad503e, Gold=0xffbf6a, Mint=0x96fff1, Screen=0x294059;
        public const string LockLoop="Weights + coffee";
        public static string Motion(string selection,long ms){
            if(selection==LockLoop)return ms%12000<8000?"Weights":"Coffee";
            if(selection!="Shuffle")return selection;
            return new[]{"Typing","Weights","Running","Painting"}[(int)(ms/16000%4)];
        }

        public static void Draw(Graphics g,int x,int y,int u,string motion,long ms){
            if(motion=="Off")return;
            bool coffee=motion=="Coffee";
            int frame=(int)(ms/(coffee?250:125)%16);
            bool run=motion=="Running",lift=motion=="Weights",paint=motion=="Painting",type=motion=="Typing";
            int rise=new[]{0,0,1,2,4,6,7,8,8,8,7,6,4,2,1,0}[frame];
            int sip=coffee?new[]{0,0,0,1,3,5,7,8,8,8,8,7,5,3,1,0}[frame]:0;
            int b=coffee?(sip>6?1:0):run?new[]{0,-1,-2,-1}[frame%4]:lift?2-rise/3:frame>=8?0:-1;
            var old=g.Save();g.SmoothingMode=SmoothingMode.None;
            using(var brush=new SolidBrush(Color.White)){
                Action<int,int,int,int,int> r=(px,py,w,height,col)=>{
                    brush.Color=Landscape.ColorOf(col);
                    g.FillRectangle(brush,x+px*u,y+py*u,w*u,height*u);
                };
                Action<int,int,int,int,int,int> rod=(x1,y1,x2,y2,weight,color)=>{
                    int count=Math.Max(1,Math.Max(Math.Abs(x2-x1),Math.Abs(y2-y1)));
                    for(int i=0;i<=count;i++)r(x1+(x2-x1)*i/count-weight/2,y1+(y2-y1)*i/count-weight/2,weight,weight,color);
                };
                r(-15,0,32,1,Ink);r(-12,1,24,1,Ink);
                if(run){
                    for(int side=-1;side<=1;side+=2){
                        int stride=side*new[]{-8,-5,0,5,8,6,0,-6}[frame%8];
                        int foot=-2-(side*(frame%8-3)>0?Math.Abs(8-Math.Abs(stride))/2:0);
                        int knee=3+stride/2;
                        rod(side*3,-10+b,knee,-6+b,5,Ink);rod(knee,-6+b,stride,foot,4,Steel);
                        r(stride-2,foot,6,2,Ink);r(stride,foot-1,4,1,Gold);
                    }
                    for(int i=0;i<3;i++){int left=-14-(frame*3+i*5)%9;r(left,-10-i*5,3+i,1,Silver);}
                }else {
                    for(int q=-1;q<=1;q+=2){
                        int X=q*5-2;
                        r(X,-9+b,5,8-b,Ink);r(X+1,-7+b,3,5-b,Steel);
                        r(X-1,-3,7,3,Ink);r(X,-3,5,1,Orange);
                    }
                }
                r(-9,-16+b,5,9,Rim);r(-10,-15+b,4,6,Shadow);r(-9,-14+b,2,3,Gold);
                r(-7,-17+b,14,12,Ink);r(-6,-16+b,12,9,Shadow);r(-4,-15+b,10,7,Orange);
                r(-2,-13+b,7,4,Rim);r(-1,-12+b,2,1,Mint);r(3,-12+b,1,1,Silver);
                r(-5,-7+b,11,1,Rim);r(1,-7+b,2,1,Silver);
                int h=b+(type && frame%6==0?1:0);
                // Helmet with one side earpiece, a glass visor and an aerial.
                r(-6,-33+h,1,6,Ink);r(-7,-34+h,3,3,Gold);
                r(-8,-28+h,16,12,Ink);r(-6,-30+h,12,15,Ink);
                r(-9,-26+h,19,8,Ink);r(-7,-27+h,15,10,Shadow);
                r(-6,-29+h,12,2,Orange);r(-7,-27+h,15,6,Orange);
                r(-5,-29+h,10,1,Cream);r(-7,-27+h,2,4,Gold);
                r(-9,-24+h,4,6,Ink);r(-9,-23+h,3,4,Steel);r(-8,-23+h,2,2,Silver);
                r(-4,-26+h,13,9,Ink);r(-3,-25+h,12,7,Screen);r(-2,-24+h,11,6,Ink);
                r(-2,-25+h,7,1,Steel);
                int eyes=sip==8 || ms/125%31==28?1:3;
                r(1,-22+h,2,eyes,Mint);r(6,-22+h,2,eyes,Mint);r(-4,-17+h,10,1,Orange);
                if(lift){
                    int level=-13-rise*3;
                    for(int q=-1;q<=1;q+=2) {
                        rod(6*q,-14+b,13*q,level+4,4,Rim);rod(13*q,level+4,11*q,level,4,Silver);
                    }
                    r(-22,level-1,45,2,Steel);r(-20,level-1,41,1,Silver);
                    for(int q=-1;q<=1;q+=2){
                        r(q*17-2,level-6,5,12,Ink);r(q*17-1,level-5,3,10,Steel);
                        r(q*20-1,level-4,3,8,Rim);r(q*17-1,level-5,2,2,Silver);
                        r(q*11-1,level-1,3,3,Gold);
                    }
                } else if(coffee){
                    // Right hand travels with the ear of the mug. Tilt it toward the visor on the sip.
                    int left=13-sip,top=-10-sip+b,grip=left+9;
                    rod(-6,-14+b,-10,-10+b,4,Rim);rod(-10,-10+b,-6,-8+b,3,Silver);
                    r(-8,-10+b,4,3,Gold);
                    rod(5,-14+b,14-sip/3,-7-sip/3,4,Rim);
                    rod(14-sip/3,-7-sip/3,grip,top+4,3,Steel);
                    int tilt=sip>=7?1:0;
                    r(left+7,top+1-tilt,5,5,Ink);r(left+7,top+2-tilt,4,3,Cream);
                    r(left+8,top+3-tilt,2,1,Rim);
                    r(left+9,top+4-tilt,3,2,Gold);
                    for(int i=0;i<8;i++){
                        int dy=top-tilt*(i/4);
                        r(left+i,dy,1,7,Ink);
                        if(i==0 || i==7)continue;
                        r(left+i,dy+1,1,5,i<3?Silver:Cream);
                        r(left+i,dy+1,1,1,0x6d3926);
                        if(i==3 || i==4)r(left+i,dy+3,1,2,Shadow);
                    }
                    r(left+1,top-tilt,7,1,Cream);
                    for(int k=0;k<2;k++){
                        int drift=(int)(ms/250+3*k)%6;
                        int xx=left+3+3*k+(drift<3?1:0);
                        int yy=top-3-drift-tilt;
                        r(xx,yy,1,2,drift>3?Steel:Silver);
                        r(xx+1,yy-1,1,1,drift>3?Steel:Cream);
                    }
                } else if(run){
                    int swing=new[]{7,5,0,-5,-7,-5,0,5}[frame%8];
                    rod(-6,-14+b,swing-6,-10+b,4,Rim);rod(swing-6,-10+b,swing-3,swing>0?-14+b:-8+b,3,Silver);
                    r(swing-4,swing>0?-16+b:-10+b,4,4,Gold);
                } else if(paint){
                    r(16,-26,2,24,Shadow);rod(15,-13,11,-1,2,Shadow);rod(18,-12,22,-1,2,Shadow);
                    r(10,-24,15,17,Ink);r(11,-23,13,15,Cream);r(12,-22,11,13,0x7094a1);
                    r(18,-20,3,3,Gold);
                    for(int j=0;j<11;j++){int dy=Math.Abs(j-4)/2;r(12+j,-16+dy,1,7-dy,0x394659);}
                    int spot=-14-(rise%6);
                    rod(-4,-14+b,6,-11+b,4,Steel);rod(6,-11+b,10,spot+2,3,Gold);rod(10,spot+2,15,spot,1,Ink);r(14,spot,2,2,Orange);
                    r(-10,-11+b,7,3,Cream);r(-9,-11+b,2,1,Shadow);
                } else {
                    r(-5,-8,24,2,Steel);r(-4,-6,2,6,Rim);r(15,-6,2,6,Rim);
                    int left=-11+frame%2,right=-11+(frame+1)%2;
                    rod(5,-13+b,9,right,3,Silver);r(8,right,3,2,Gold);
                    rod(-6,-13+b,-4,-10+b,4,Steel);rod(-4,-10+b,3,left,3,Silver);r(3,left,3,2,Gold);
                    r(1,-9,16,1,Ink);
                    for(int j=0;j<10;j++){int start=13-j/3;r(start,-19+j,10,1,Ink);if(j>0 && j<9)r(start+1,-19+j,8,1,j==1?Silver:Steel);}
                    r(16,-15,2,2,Mint);r(14,-13,2,1,Mint);
                }
            }
            g.Restore(old);
        }
    }
}
