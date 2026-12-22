using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace PipDesk
{
    internal sealed class SixGrid : IDisposable
    {
        public const int Count=6;
        public const string Workshop="workshop",Signal="signal",Circuit="circuit";
        public static bool Supports(string scene){return scene==Workshop || scene==Signal || scene==Circuit;}

        const int Work=0,Input=1,Done=2,Idle=3,Stopped=4,Unknown=5;
        static readonly string[] Labels={"Working","Needs input","Done","Idle","Stopped","Unknown"};
        static readonly int[] Tone={0x59caff,0xffab49,0x61e5b1,0xa6afbf,0xff8580,0xffcf70};
        static readonly int[] Bands={0x61c5ff,0x35210c,0x5fd8ab,0x35404f,0xff867f,0xffcf70};
        static readonly int[] Lettering={0x062339,0xffc169,0x072d20,0xd2d7e0,0x350e12,0x34210a};
        // Use lightness for the main distinctions so an LCD color cast
        // cannot turn working, resting and empty squares into the same blue.
        static readonly int[] Surfaces={0x141311,0x21182b,0x092119,0x2a2927,0x290d13,0x23182e};
        static readonly int[] StatusBands={0xfff4d7,0xd7b5ff,0x67efaf,0x494845,0xff7974,0xffe379};
        static readonly int[] Highlights={0xffea70,0xd7b5ff,0x67efaf,0xd9d8d5,0xff7974,0xffe379};
        static readonly int[] BarHeights={6,12,17,10};
        const int White=0xffffff,Orange=0xff9400;
        readonly GridTitles titles=new GridTitles();
        readonly Bitmap[] traces=new Bitmap[Count];
        readonly int[] traceBases=new int[Count];
        readonly Font provider=Board.Face("Segoe UI Semibold","Segoe UI",13);
        readonly Font strongProvider=Board.Face("Segoe UI Semibold","Segoe UI",14);
        readonly SolidBrush brush=new SolidBrush(Color.White);
        readonly StringFormat format=new StringFormat(StringFormat.GenericTypographic){
            LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,
            FormatFlags=StringFormatFlags.NoWrap
        };
        public void Clear(){titles.Clear();}
        public void Dispose(){
            foreach(var image in traces)if(image!=null)image.Dispose();
            titles.Dispose();format.Dispose();brush.Dispose();provider.Dispose();strongProvider.Dispose();
        }
        internal static Rectangle Cell(int slot,int width,int height,int top){
            int columns=width/160,rows=Count/columns;
            int y=top+slot/columns*(height-top)/rows;
            return new Rectangle(slot%columns*160,y,160,top+(slot/columns+1)*(height-top)/rows-y);
        }
        static int State(string glyph){
            switch(glyph){
                case Glyphs.Running:return Work;
                case Glyphs.Paused:return Input;
                case Glyphs.Done:return Done;
                case Glyphs.Idle:return Idle;
                case Glyphs.Stopped:return Stopped;
                default:return Unknown;
            }
        }
        void Box(Graphics g,int x,int y,int w,int h,int color){
            brush.Color=Landscape.ColorOf(color);g.FillRectangle(brush,x,y,w,h);
        }
        void Text(Graphics g,string value,int x,int y,int width,Font font,int color,StringAlignment align=StringAlignment.Near){
            format.Alignment=align;
            brush.Color=Landscape.ColorOf(color);
            g.DrawString(value,font,brush,new RectangleF(x,y-14,width,28),format);
        }
        void Icon(Graphics g,int state,int y,int ink,int bg,int frame){
            const int x=17;
            switch(state){
                case Work:
                    for(int i=0;i<4;i++){
                        int h=BarHeights[i]+(int)Math.Round(3*Math.Sin(Math.PI*frame/6-i*1.65));
                        h=Math.Max(4,Math.Min(16,h));
                        Box(g,x-7+i*4,y-h/2,3,h,ink);
                    }
                    break;
                case Input:
                    Box(g,x-7,y-7,14,12,ink);Box(g,x-5,y+5,3,2,ink);Box(g,x-5,y+7,1,1,ink);
                    Box(g,x-1,y-5,2,5,bg);Box(g,x-1,y+1,2,2,bg);
                    break;
                case Done:
                    using(var pen=new Pen(Landscape.ColorOf(ink),2.7f)){
                        var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
                        g.DrawLines(pen,new[]{new Point(x-6,y),new Point(x-2,y+4),new Point(x+6,y-5)});
                        g.SmoothingMode=old;
                    }
                    break;
                case Idle:
                    Box(g,x-5,y-6,3,12,ink);Box(g,x+2,y-6,3,12,ink);
                    break;
                case Stopped:
                    Box(g,x-6,y-6,12,12,ink);
                    for(int i=-3;i<=3;i++){Box(g,x+i-1,y+i,2,1,bg);Box(g,x-i-1,y+i,2,1,bg);}
                    break;
                default:Text(g,"?",x-7,y,14,titles.Face(18),ink,StringAlignment.Center);break;
            }
        }

        // A 160-square repaint costs 51,200 bytes. Stagger simultaneous alerts on
        // the existing frame clock so each step changes only one whole card.
        static int AlertFill(long ms,int count,int order,bool still){
            if(still)return Orange;
            int steps=count==1?6:count==2?4:2;
            long tick=count==1?(ms%4000)*steps/4000:ms/750;
            long phase=((tick+order)/count)%steps;
            return GridArt.Blend(Orange,0xffc33c,.5+.5*Math.Cos(phase*2*Math.PI/steps));
        }
        void Tile(Graphics g,int index,int h,PanelRow row,Layout layout,long ms,long alertTime,long? lockedFor,int alerts,int order){
            Theme theme=layout.Theme;
            bool still=layout.StillTiles;
            bool contrast=layout.GridPalette!=GridColors.Original;
            bool mono=layout.GridPalette==GridColors.HighContrast;
            if(row==null || row.Glyph==Glyphs.Empty){
                titles.Forget(index);
                Box(g,1,1,158,h-2,contrast?0:0x101722);
                Box(g,73,h/2,14,2,mono?White:contrast?0x686661:0x435066);
                return;
            }
            int state=State(row.Glyph);
            bool workshop=theme.Scene==Workshop,signal=theme.Scene==Signal;
            bool paper=state==Work && (mono || layout.GridPalette==GridColors.Ivory);
            bool orange=state==Input && !row.MenuOpen;
            int baseColor=theme.Palette[state==Unknown?Idle:state];
            int background=orange?0xffb451:workshop?GridArt.Blend(0x0f141f,baseColor,.55):baseColor;
            int circuitBase=GridArt.Blend(0x080e19,GridArt.Accent[index],.074);
            if(theme.Scene==Circuit && !orange)background=circuitBase;
            int marker=state==Input && row.MenuOpen?InputPulse.Gold:Tone[state];
            int ink=state==Idle?0xc3cad4:orange?0x271705:theme.Palette[7];
            int labelColor=orange?0x482b05:state==Idle?0xa7b3c4:theme.Palette[6];
            if(mono){
                marker=orange?Orange:White;
                circuitBase=baseColor=0;
                background=orange?Orange:paper?White:0;
                ink=orange || paper?0:White;
                labelColor=White;
            }else if(contrast){
                marker=Highlights[state];
                circuitBase=0x100f0e;
                baseColor=state==Idle?0x232220:0x181613;
                if(!orange){
                    background=paper?0xfff4d7:Surfaces[state];
                    ink=paper?0x100f0d:state==Idle?0xe4e3df:0xfffdf4;
                    labelColor=state==Idle?0xd4d3cd:0xfffaf0;
                }
            }
            if(orange){
                background=AlertFill(ms,Math.Max(1,alerts),order,still);
                baseColor=background;
                ink=labelColor=0;
            }
            // Retain smooth presses and sips at eight steps/s. The small meters
            // and pulses change less often to leave USB capacity for title updates.
            int frame=still?0:(int)((ms/125+row.Phase)%24);
            Box(g,0,0,160,h,background);
            if(workshop || contrast)Box(g,0,signal?h-29:0,160,signal?29:workshop?28:24,baseColor);
            if(theme.Scene==Circuit && !orange){
                if(traces[index]==null || traceBases[index]!=circuitBase){
                    if(traces[index]!=null)traces[index].Dispose();
                    traces[index]=GridArt.Trace(index,circuitBase,mono);
                    traceBases[index]=circuitBase;
                }
                g.DrawImageUnscaled(traces[index],0,h-50);
                GridArt.Pulse(g,index,h-50,still || state!=Work?0:ms,brush,mono);
            }
            int band=orange?0x301607:signal?Bands[state]:workshop?GridArt.Blend(theme.Palette[5],marker,.105):theme.Palette[5];
            int labels=orange?0xffc889:signal?Lettering[state]:marker;
            if(mono){
                band=state==Done?White:0;
                labels=state==Done?0:marker;
            }else if(contrast && !orange){
                band=paper?0x161410:StatusBands[state];
                labels=paper || state==Idle?0xfffcf3:0x100e0a;
            }
            if(orange){band=background;labels=0;}
            if(signal)Box(g,0,0,160,30,band);
            if(!signal)Box(g,0,h-28,160,28,band);
            int cy=signal?15:h-14;
            if(orange){
                double k=InputPulse.Level(alertTime,still);
                int reach=26+(int)Math.Round(k*50);
                Box(g,80-reach,signal?1:h-4,2*reach,3,0);
                cy+=signal?2:-2;
            }
            int glyph=paper && !mono?marker:labels;
            Icon(g,state,cy,glyph,band,frame/2*2);
            Text(g,row.MenuOpen?"Menu open":Labels[state],31,cy,88,titles.Face(contrast?17:16),labels);
            Text(g,Rows.Clock(row.Elapsed),119,cy,32,titles.Face(contrast?16:15),labels,StringAlignment.Far);

            bool worker=workshop || lockedFor.HasValue;
            int py=signal?h-15:contrast && !workshop?12:14;
            string source=row.Provider;
            if(orange)Box(g,7,py-9,18,18,0);
            ProviderIcon.Draw(g,source,9,py-7,14,mono);
            Text(g,source=="Claude"?"Claude Code":source??"Locked",28,py,worker?91:123,contrast?strongProvider:provider,labelColor);
            if(worker){
                if(orange)Box(g,119,py-11,34,22,0);
                var pos=g.Save();
                g.TranslateTransform(0,py-14);
                GridArt.Worker(g,state,frame,lockedFor,orange && !mono?0xffbc53:marker,brush,mono);
                g.Restore(pos);
            }
            var bounds=signal?new Rectangle(10,32,140,h-61):workshop?
                new Rectangle(9,29,142,h-59):new Rectangle(9,25,142,h-75);
            brush.Color=Landscape.ColorOf(ink);
            titles.Draw(g,index,row.Title??"",bounds,ms,brush);
            int edge=mono?0x555555:contrast?0x353330:0x03070c;
            Box(g,0,0,1,h,edge);Box(g,159,0,1,h,edge);
            Box(g,0,0,160,1,edge);Box(g,0,h-1,160,1,edge);
        }
        public void Draw(Graphics g,PanelRow[] rows,int w,int h,Layout layout,List<string> widgets,long now,long? lockedFor){
            bool mono=layout.GridPalette==GridColors.HighContrast;
            g.Clear(Landscape.ColorOf(mono?0x555555:layout.GridPalette==GridColors.Original?0x03070c:0x353330));
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.None;
            int top=widgets.Count==0?0:24;
            for(int j=0;j<widgets.Count;j++){
                int width=w/widgets.Count;
                Text(g,widgets[j],width*j,12,width,titles.Face(14),mono?White:0xd6e0ea,StringAlignment.Center);
            }
            // Use every frame for one or two requests. With many alerts or the
            // lock routine, sample at 4 Hz to leave room for the rest of the scene.
            int alerts=0;
            foreach(var row in rows)if(InputPulse.Active(row))alerts++;
            long alertTime=alerts>2 || lockedFor.HasValue?now/250*250:now;
            int order=0;
            for(int i=0;i<Count;i++){
                var cell=Cell(i,w,h,top);
                var state=g.Save();
                try{
                    g.TranslateTransform(cell.X,cell.Y);
                    g.SetClip(new Rectangle(0,0,cell.Width,cell.Height));
                    var row=i<rows.Length?rows[i]:null;
                    Tile(g,i,cell.Height,row,layout,now,alertTime,lockedFor,alerts,order);
                    if(row!=null && InputPulse.Active(row))order++;
                }finally{g.Restore(state);}
            }
        }
    }
}
