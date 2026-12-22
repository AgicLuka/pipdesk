using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Text;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;

namespace PipDesk
{
    // One four-second cosine cycle on the existing monotonic clock.
    // The low point remains orange. Never blank the alert or change the title.
    internal static class InputPulse
    {
        public const int Mint=0x61e5b1,Gold=0xffdf63;
        public static bool Active(PanelRow row){
            return row!=null && row.Glyph==Glyphs.Paused && !row.MenuOpen;
        }
        public static double Level(long ms,bool still=false){
            return still?1:.5+.5*Math.Cos((ms%4000)*Math.PI/2000);
        }
        public static int Orange(long ms,bool still=false){
            return GridArt.Blend(0xc14b0c,0xffa244,Level(ms,still));
        }
    }

    // The landscape layouts place a band with the companion above the session rows.
    // Everything that animates is small and tile-aligned, because the USB link carries only
    // about 120 KB/s and every changed 16 x 8 tile costs 256 bytes.
    internal sealed class Board : IDisposable
    {
        public const string ProScene="pro", MinimalScene="minimal";
        private Bitmap backdrop;
        private SixGrid grid;
        private FocusScreen focus;
        public void ForgetNames(){if(grid!=null)grid.Clear();}
        private Theme current;
        private River.Phase currentPhase;
        private int currentCount, currentTop;
        readonly Font meta=Face("Bahnschrift SemiCondensed","Segoe UI",15);
        // Row type shrinks with the row height: 18 px titles at 34 px rows, 12 px at the minimum.
        readonly Dictionary<int,Font[]> sized=new Dictionary<int,Font[]>();
        Font[] RowFonts(int height){
            Font[] pair;
            if(sized.TryGetValue(height,out pair))return pair;
            int t=Math.Max(12,Math.Min(19,(int)Math.Round(height*.50)));
            pair=new[]{Face("Bahnschrift SemiBold SemiConden","Segoe UI Semibold",t),Face("Bahnschrift SemiCondensed","Segoe UI",Math.Max(11,t-3))};
            sized[height]=pair;
            return pair;
        }
        readonly Font small=Face("Bahnschrift SemiCondensed","Segoe UI",13);
        readonly Font label=Face("Bahnschrift SemiBold SemiConden","Segoe UI Semibold",16);
        readonly Font badgeFont=Face("Segoe UI Semibold","Segoe UI",11);
        readonly SolidBrush brush=new SolidBrush(Color.White);
        readonly StringFormat format=new StringFormat(StringFormat.GenericTypographic){
            LineAlignment=StringAlignment.Center,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap
        };
        const int White=0xf9f8f6,Secondary=0xc0cbd3,Muted=0x7f909d;
        const int Blue=0x38bdf8,Mint=0x7cebbd,Amber=0xffc365,Coral=0xff9688,Slate=0x627889;
        static readonly int[] Bars={2,4,6,8,7,5,3,5};
        // Check mark on the 8 x 8 glyph grid, listed left to right so it can draw on.
        static readonly int[,] Tick={{0,4},{0,5},{1,5},{1,6},{2,6},{2,7},{3,6},{3,5},{4,5},{4,4},{5,4},{5,3},{6,3},{6,2},{7,2},{7,1}};
        private Graphics g;
        private int rule;

        internal static Font Face(string family,string fallback,float pixels){
            try{using(new FontFamily(family)){}return new Font(family,pixels,GraphicsUnit.Pixel);}
            catch(ArgumentException){return new Font(fallback,pixels,GraphicsUnit.Pixel);}
        }
        public void Dispose(){
            if(grid!=null)grid.Dispose();
            if(focus!=null)focus.Dispose();
            if(backdrop!=null)backdrop.Dispose();
            meta.Dispose();small.Dispose();label.Dispose();badgeFont.Dispose();brush.Dispose();format.Dispose();
            foreach(var pair in sized.Values)foreach(var f in pair)f.Dispose();
        }
        void Text(string s,int x,int y,int w,Font f,int color,StringAlignment align=StringAlignment.Near){
            format.Alignment=align;
            brush.Color=Landscape.ColorOf(color);
            g.DrawString(s,f,brush,new RectangleF(x,y-20,w,40),format);
        }
        void Fill(int x,int y,int w,int h,int color,int alpha=255){
            brush.Color=Landscape.ColorOf(color,alpha);
            g.FillRectangle(brush,x,y,w,h);
        }
        void Disk(int x,int y,float r,int color,int alpha=255){
            brush.Color=Landscape.ColorOf(color,alpha);
            g.FillEllipse(brush,x-r,y-r,2*r,2*r);
        }
        internal static string Name(string state){
            switch(state){
                case "waiting":return "Needs input";
                case "done":return "Done";
                case "idle":return "Idle";
                case "busy":return "Working";
                case "stopped":return "Stopped";
                case "dialog":return "Menu open";
                default:return "Unknown";
            }
        }
        static int Tone(string glyph){
            switch(glyph){
                case Glyphs.Running:return Blue;
                case Glyphs.Done:return Mint;
                case Glyphs.Unknown:case Glyphs.Paused:return Amber;
                case Glyphs.Stopped:return Coral;
                default:return Slate;
            }
        }
        // Two small stars, one brighter than the other.
        void Stars(int width,int y){
            int bright=width-35;
            Disk(width-22,y+3,1.4f,0xc1d4de,210);
            Disk(bright,y,4.5f,0xffedc4,35);
            Disk(bright,y,2.2f,0xffefcf);
            Fill(bright-4,y,9,1,0xffefd2);
            Fill(bright,y-4,1,9,0xffefd2);
        }
        internal static List<string> Widgets(Layout layout, DateTime now,Weather.Current forecast) {
            var values=new List<string>();
            foreach(var w in layout.Widgets.Where(w=>w.Enabled)){
                switch(w.Id){
                    case "Clock":values.Add(now.ToString(layout.TwelveHour?"h:mm tt":"HH:mm",CultureInfo.InvariantCulture));break;
                    case "Date":values.Add(now.ToString("ddd d MMM",CultureInfo.InvariantCulture));break;
                    case "Weather":values.Add(forecast==null?"— °"+(layout.Fahrenheit?"F":"C"):forecast.Describe(layout.Fahrenheit));break;
                }
            }
            return values;
        }
        void Header(List<string> values,int w,int bg) {
            if(values.Count==0)return;
            Fill(0,0,w,32,bg,203);
            int column=w/values.Count;
            for(int i=0;i<values.Count;i++)
                Text(values[i],i*column,16,column,w<400 && values.Count==3?small:label,White,StringAlignment.Center);
        }
        // Landscape band, then a flat row area with film grain and hairline separators. Cached per theme and size.
        void Background(Theme theme,int w,int h,DateTime local){
            bool river=theme.Scene==River.Scene;
            var phase=River.PhaseAt(local);
            if(current!=theme || backdrop==null || backdrop.Width!=w || backdrop.Height!=h || (river && phase!=currentPhase)){
                if(backdrop!=null)backdrop.Dispose();
                backdrop=new Bitmap(w,h);
                using(var b=Graphics.FromImage(backdrop))
                using(var fill=new SolidBrush(Landscape.ColorOf(theme.Palette[7])))b.FillRectangle(fill,0,0,w,h);
                Landscape.Texture(backdrop);
                using(var band=river?River.Paint(w,Rows.Band,phase):Landscape.Paint(theme,w,Rows.Band,false))
                using(var b=Graphics.FromImage(backdrop))b.DrawImageUnscaled(band,0,0);
                current=theme;currentPhase=phase;
            }
            g.DrawImageUnscaled(backdrop,0,0);
            rule=theme.Palette[6];
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.AntiAlias;
        }
        // 16 x 16 pixel glyph on an 8 x 8 grid of 2-pixel cells, matching the companion's pixel size.
        void Glyph(PanelRow row,int x,int y,long ms,bool still=false){
            var old=g.SmoothingMode;g.SmoothingMode=SmoothingMode.None;
            int tone=InputPulse.Active(row)?InputPulse.Orange(ms,still):Tone(row.Glyph);
            Action<int,int,int,int> cell=(cx,cy,cw,ch)=>Fill(x+cx*2,y+cy*2,cw*2,ch*2,tone);
            switch(row.Glyph){
                case Glyphs.Running:
                    // Three bars at four steps a second: lively, and about 0.5 KB per row per step.
                    int f=still?2:(int)(ms/250)+row.Phase;
                    for(int k=0;k<3;k++){int h=Bars[(f+k*3)%8];cell(k*3,8-h,2,h);}
                    break;
                case Glyphs.Done:
                    // The one authored moment: the check draws on with an ease-out, most of it in the
                    // first frame and the rest by about 375 ms, then holds still.
                    double t=Math.Min(1,Math.Max(0,row.Age)/360.0);
                    int reveal=still || row.Age<0?8:Math.Max(2,(int)Math.Ceiling(8*(1-Math.Pow(1-t,3))));
                    for(int i=0;i<Tick.GetLength(0);i++)if(Tick[i,0]<reveal)cell(Tick[i,0],Tick[i,1]-1,1,1);
                    break;
                case Glyphs.Paused:
                    cell(1,1,2,6);cell(5,1,2,6);
                    break;
                case Glyphs.Unknown:
                    cell(2,0,4,1);cell(1,1,1,2);cell(6,1,1,2);cell(4,3,2,1);cell(3,4,1,1);cell(3,6,1,1);
                    break;
                case Glyphs.Stopped:
                    for(int i=1;i<7;i++){cell(i,i,1,1);cell(7-i,i,1,1);}
                    break;
                default:
                    cell(3,3,2,2);
                    break;
            }
            g.SmoothingMode=old;
        }
        void Line(PanelRow row,int index,int w,int height,long ms){
            int top=Rows.Band+index*height,mid=top+height/2;
            bool idle=row.Glyph==Glyphs.Idle;
            var fonts=RowFonts(height);
            if(index>0)Fill(16,top,w-32,1,rule,150);
            Glyph(row,16,mid-8,ms);
            const int clock=56;
            ProviderIcon.Draw(g,row.Provider,40,mid-9);
            Text(row.Title??"",66,mid,w-66-clock-28,fonts[0],idle?Muted:White);
            Text(Rows.Clock(row.Elapsed),w-16-clock,mid,clock,fonts[1],idle?Muted:Secondary,StringAlignment.Far);
        }
        // Static professional layout: zero animations, ultra-crisp dark slate table.
        void DrawExecutive(PanelRow[] rows,int w,int h,int count,List<string> widgets,Theme theme){
            int top=widgets.Count>0?34:28;
            g.Clear(Landscape.ColorOf(theme.Palette[0]));
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            Fill(0,0,w,top,theme.Palette[1]);
            Fill(0,top-1,w,1,theme.Palette[6]);
            if(widgets.Count>0){
                int usable=w-48,col=usable/widgets.Count;
                for(int i=0;i<widgets.Count;i++)
                    Text(widgets[i],12+i*col,top/2,col,w<400 && widgets.Count==3?small:label,White,StringAlignment.Near);
            }else{
                Text("SESSIONS",18,top/2,w-70,badgeFont,Secondary);
            }
            Stars(w,top/2);
            int visible=Math.Min(rows.Length,count);
            int rowH=(h-top-8)/Math.Max(1,count);
            var fonts=RowFonts(Math.Min(42,rowH));
            for(int i=0;i<visible;i++){
                var row=rows[i];
                int y=top+4+i*rowH,mid=y+rowH/2;
                if(i%2==1)Fill(10,y+1,w-20,rowH-2,theme.Palette[5],155);
                if(i>0)Fill(16,y,w-32,1,theme.Palette[6],170);
                int tone=InputPulse.Active(row)?InputPulse.Orange(0):Tone(row.Glyph);
                bool idle=row.Glyph==Glyphs.Idle;
                // Static left accent bar + steady dot (never animates)
                Fill(16,mid-Math.Min(10,rowH/3),3,Math.Min(20,rowH*2/3),tone);
                Disk(31,mid,3.5f,tone);
                string badge=(row.Glyph==Glyphs.Running?"WORKING":row.Glyph==Glyphs.Done?"DONE":row.Glyph==Glyphs.Paused?"INPUT":row.Glyph==Glyphs.Stopped?"STOPPED":row.Glyph==Glyphs.Unknown?"?":"IDLE");
                int badgeW=w>=400 && rowH>=26 ? 62 : 0;
                int clockW=46;
                int rightEdge=w-16;
                Text(Rows.Clock(row.Elapsed),rightEdge-clockW,mid,clockW,fonts[1],idle?Muted:Secondary,StringAlignment.Far);
                if(badgeW>0){
                    int bx=rightEdge-clockW-badgeW-8;
                    Fill(bx,mid-9,badgeW,18,tone,32);
                    Text(badge,bx,mid,badgeW,badgeFont,tone,StringAlignment.Center);
                }
                int titleW=rightEdge-clockW-(badgeW>0?badgeW+16:8)-66;
                ProviderIcon.Draw(g,row.Provider,42,mid-9);
                if(badgeW==0 && row.Glyph==Glyphs.Unknown)Glyph(row,23,mid-8,0,true);
                Text(row.Title??"",66,mid,Math.Max(40,titleW),fonts[0],idle?Muted:White);
            }
            if(visible==0)Text("No active sessions",20,top+rowH/2,w-40,meta,Muted);
        }
        // Minimalistic simple layout: airy dark canvas, generous whitespace, whisper-quiet indicators.
        void DrawMinimal(PanelRow[] rows,int w,int h,int count,List<string> widgets,Theme theme,long ms){
            int top=widgets.Count>0?34:24;
            g.Clear(Landscape.ColorOf(theme.Palette[0]));
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            if(widgets.Count>0){
                int usable=w-48,col=usable/widgets.Count;
                for(int i=0;i<widgets.Count;i++)
                    Text(widgets[i],18+i*col,top/2,col,small,Secondary,StringAlignment.Near);
            }
            Stars(w,top/2);
            int visible=Math.Min(rows.Length,count);
            int padY=10,rowH=(h-top-padY*2)/Math.Max(1,count);
            var fonts=RowFonts(Math.Min(40,rowH));
            for(int i=0;i<visible;i++){
                var row=rows[i];
                int y=top+padY+i*rowH,mid=y+rowH/2;
                bool idle=row.Glyph==Glyphs.Idle;
                int tone=InputPulse.Active(row)?InputPulse.Orange(ms):Tone(row.Glyph);
                if(i>0)Fill(24,y,w-48,1,theme.Palette[6],90);
                // Minimal subtle indicator: tiny breathing dot or micro-bars
                if(row.Glyph==Glyphs.Running){
                    int f=(int)(ms/250)+row.Phase;
                    for(int k=0;k<3;k++){
                        int bh=Bars[(f+k*3)%8];
                        int pxh=Math.Max(2,bh*10/8);
                        Fill(24+k*4,mid+5-pxh,2,pxh,tone);
                    }
                }else if(row.Glyph==Glyphs.Done){
                    Disk(29,mid,3.5f,tone);
                }else if(row.Glyph==Glyphs.Paused){
                    Fill(25,mid-4,2,8,tone);Fill(30,mid-4,2,8,tone);
                }else if(row.Glyph==Glyphs.Unknown || row.Glyph==Glyphs.Stopped){
                    Glyph(row,21,mid-8,ms);
                }else{
                    Disk(29,mid,2.2f,Slate);
                }
                const int clockW=50;
                ProviderIcon.Draw(g,row.Provider,44,mid-9);
                Text(row.Title??"",70,mid,w-70-clockW-28,fonts[0],idle?Muted:White);
                Text(Rows.Clock(row.Elapsed),w-24-clockW,mid,clockW,fonts[1],Muted,StringAlignment.Far);
            }
            if(visible==0)Text("Quiet right now",24,top+padY+rowH/2,w-48,meta,Muted);
        }
        public static Bitmap Thumbnail(Theme theme,int w,int h,GridColors palette=GridColors.HighContrast){
            if(SixGrid.Supports(theme.Scene)){
                using(var b=new Board()){
                    const long wall=1800000000000L;
                    var layout=Layout.Default();layout.Theme=theme;layout.GridPalette=palette;
                    var demo=Companion.GridSamples(Inputs.Names,wall).Select(s=>Rows.FromSession(s,wall)).ToArray();
                    using(var full=b.Scene(demo,2,layout,new DateTime(2026,12,18),500,null)){
                        var thumb=new Bitmap(w,h);
                        using(var tg=Graphics.FromImage(thumb)){
                            tg.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            tg.DrawImage(full,0,0,w,h);
                        }
                        return thumb;
                    }
                }
            }
            if(theme.Scene==Focus.Scene){
                using(var b=new Board()){
                    const long wall=1800000000000L;
                    var layout=Layout.Default();layout.Theme=theme;
                    var demo=new[]{
                        OtherSources.Entry("Claude","thumb-1","Refactor auth middleware","waiting",wall-20000),
                        OtherSources.Entry("Codex","thumb-2","Fix flaky checkout tests","done",wall-180000),
                        OtherSources.Entry("Gemini","thumb-3","Draft release notes","busy",wall-60000)
                    }.Select(s=>Rows.FromSession(s,wall)).ToArray();
                    using(var full=b.Scene(demo,2,layout,new DateTime(2026,12,18),1000,null)){
                        var thumb=new Bitmap(w,h);
                        using(var tg=Graphics.FromImage(thumb)){
                            tg.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            tg.DrawImage(full,0,0,w,h);
                        }
                        return thumb;
                    }
                }
            }
            if(theme.Scene==Crew.Scene)return Crew.Thumbnail(w,h);
            if(theme.Scene==ProScene || theme.Scene==MinimalScene){
                using(var b=new Board()){
                    var layout=Layout.Default();layout.Theme=theme;layout.RowCount=4;
                    var rows=new[]{
                        new Row{Title="Auth refactor",Glyph=Glyphs.Done,Elapsed=120000,Phase=0},
                        new Row{Title="SQL migration",Glyph=Glyphs.Running,Elapsed=45000,Phase=2},
                        new Row{Title="Redis shards",Glyph=Glyphs.Running,Elapsed=210000,Phase=4},
                        new Row{Title="gRPC probe",Glyph=Glyphs.Running,Elapsed=85000,Phase=6}
                    };
                    using(var full=b.Scene(rows,2,layout,new DateTime(2026,12,18,21,0,0),1000,null)){
                        var thumb=new Bitmap(w,h);
                        using(var tg=Graphics.FromImage(thumb)){
                            tg.InterpolationMode=InterpolationMode.HighQualityBicubic;
                            tg.DrawImage(full,0,0,w,h);
                        }
                        return thumb;
                    }
                }
            }
            if(theme.Scene==River.Scene)return River.Paint(480,Rows.Band,River.Phase.Night);
            return Landscape.Paint(theme,480,320,true);
        }
        // more: sessions that qualify for Focus but did not fit.
        // card: the only row fills the whole Focus panel as an alert. Never while locked.
        public Bitmap Scene(Row[] input,int rotation,Layout layout,DateTime now,long ms,Weather.Current forecast,long? lockedFor=null,bool mask=false,int more=0,bool card=false){
            PanelRow[] rows=Rows.ForPanel(input,mask,lockedFor.HasValue);
            int w=rotation>=2?480:320,h=800-w;
            var image=new Bitmap(w,h);
            using(g=Graphics.FromImage(image)){
                var widgets=Widgets(layout,now,forecast);
                if(layout.IsGrid){
                    if(grid==null)grid=new SixGrid();
                    grid.Draw(g,rows,w,h,layout,widgets,ms,lockedFor);
                    return image;
                }
                if(grid!=null){grid.Dispose();grid=null;}
                if(layout.IsFocus){
                    if(focus==null)focus=new FocusScreen();
                    if(card && !lockedFor.HasValue && rows.Length==1){focus.Card(g,rows[0],w,h,layout.Theme);return image;}
                    focus.Draw(g,rows,w,h,widgets,layout.Theme,ms,more,layout.StillTiles);
                    return image;
                }
                if(layout.Theme.Scene==Crew.Scene){
                    int top=widgets.Count>0?32:26;
                    if(current!=layout.Theme || backdrop==null || backdrop.Width!=w || backdrop.Height!=h || currentCount!=layout.RowCount || currentTop!=top){
                        if(backdrop!=null)backdrop.Dispose();
                        backdrop=Crew.PaintBackdrop(w,h,top,layout.RowCount);
                        current=layout.Theme;currentCount=layout.RowCount;currentTop=top;
                    }
                    g.DrawImageUnscaled(backdrop,0,0);
                    g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                    g.SmoothingMode=SmoothingMode.AntiAlias;
                    if(widgets.Count>0){
                        int usable=w-48,col=usable/widgets.Count;
                        for(int i=0;i<widgets.Count;i++)
                            Text(widgets[i],10+i*col,top/2,col,w<400 && widgets.Count==3?small:label,White,StringAlignment.Near);
                    }
                    Stars(w,top/2);
                    Crew.DrawOverlay(g,w,h,top,rows,layout.RowCount,ms,lockedFor);
                    return image;
                }
                if(layout.Theme.Scene==ProScene){
                    DrawExecutive(rows,w,h,layout.RowCount,widgets,layout.Theme);
                    return image;
                }
                if(layout.Theme.Scene==MinimalScene){
                    DrawMinimal(rows,w,h,layout.RowCount,widgets,layout.Theme,ms);
                    return image;
                }
                Background(layout.Theme,w,h,now);
                Header(widgets,w,layout.Theme.Palette[7]);
                if(layout.Theme.Scene==River.Scene){
                    River.Draw(g,w,Rows.Band,widgets.Count==0?0:32,rows,layout.RowCount,ms,now,lockedFor);
                }else{
                    long motionTime=lockedFor??ms;
                    string animation=CompanionArt.Motion(lockedFor.HasValue?CompanionArt.LockLoop:layout.Activity,motionTime);
                    int offset=animation=="Typing"?-10:animation=="Painting"?-12:0;
                    CompanionArt.Draw(g,(w==480?84:64)+offset,Rows.Band-12,2,animation,motionTime);
                }
                Stars(w,widgets.Count==0?21:48);
                int visible=Math.Min(rows.Length,layout.RowCount),height=Rows.Height(layout.RowCount,rotation);
                for(int i=0;i<visible;i++)Line(rows[i],i,w,height,ms);
                if(visible==0)Text("No sessions right now",44,Rows.Band+height/2,w-60,meta,Muted);
            }
            return image;
        }
        // PC-only. Never pass this image to the writer or save it to disk outside tests.
        public Bitmap Inspect(Row[] rows,int rotation,string caption,bool hideTitles){
            int w=rotation>=2?480:320,h=800-w;
            var image=new Bitmap(w,h);
            using(g=Graphics.FromImage(image)){
                g.Clear(Landscape.ColorOf(0x10232d));
                g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
                Text(caption,16,20,w-32,label,White);
                Fill(16,40,w-32,1,0x324650);
                int count=Math.Max(1,Math.Min(rows.Length,Rows.Choices.Max()));
                int height=Math.Min(56,(h-48)/count);
                for(int i=0;i<Math.Min(rows.Length,count);i++){
                    var row=rows[i];
                    int top=48+i*height,mid=top+height/2;
                    if(row.Glyph==Glyphs.Empty){Text((i+1)+"  Empty",44,mid,w-64,small,Muted);continue;}
                    Glyph(row,16,mid-8,0,true);
                    var s=row.Source;
                    string id=s==null?"":s.Provider+"  #"+Rows.Code(s);
                    string name=s==null?row.Title:hideTitles?"Session "+Rows.Code(s):s.Title;
                    string right=s==null?"":Name(s.State);
                    int labelWidth=w-170;
                    bool tight=height<39;
                    if(tight && s!=null){
                        ProviderIcon.Draw(g,s.Provider,40,mid-9);
                        Text((i+1)+"  "+name,64,mid,labelWidth-80,small,White);
                        Text("#"+Rows.Code(s),w-194,mid,74,small,Secondary);
                    }else{
                        Text((i+1)+"  "+name,44,tight || s==null?mid:mid-9,labelWidth,tight?small:label,s==null?Muted:White);
                        if(!tight && s!=null)Text(id,44,mid+10,labelWidth,small,Secondary);
                    }
                    Text(right,w-120,mid,104,small,s==null?Muted:InputPulse.Active(row)?InputPulse.Orange(0):Tone(row.Glyph),StringAlignment.Far);
                }
            }
            return image;
        }
    }
}
