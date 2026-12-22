using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;

namespace PipDesk
{
    // Attention first. A session gets a row only when it needs you, has finished or is working.
    // Idle sessions never take space, and fewer rows means bigger rows, so the panel reads at a glance.
    internal static class Focus
    {
        public const string Scene="focus";
        public const int Most=5;
        // A finish stays up for two hours, unless a new turn starts or it is cleared from the tray.
        public const long DoneFor=2*60*60*1000L;
        // An interrupted or unreadable session matters for half an hour, then it counts as idle.
        public const long StaleAfter=30*60*1000L;

        public static bool Shows(Session s,long wall){
            long age=wall-s.Changed;
            switch(s.State){
                case "waiting": case "busy": case "dialog": return true;
                case "done": return age<DoneFor;
                case "stopped": case "unknown": return age<StaleAfter;
                default: return false;
            }
        }

        // Who keeps a row when not everyone fits. The latest finish always does, so work in
        // progress cannot hide it. Older finishes give way first, so they cannot hide the work.
        static int Claim(Session s,Session latest){
            if(s.State=="waiting")return 0;
            if(s==latest)return 1;
            return s.State=="done"?3:2;
        }
        // Input first, then newest first. The first Most sessions are the ones on the panel.
        public static List<Session> Pick(IEnumerable<Session> sessions,long wall){
            if(sessions==null)return new List<Session>();
            var all=Rows.Newest(sessions.Where(s=>s!=null && Shows(s,wall))).ToList();
            var latest=all.FirstOrDefault(s=>s.State=="done");
            var shown=new HashSet<Session>(all.OrderBy(s=>Claim(s,latest)).Take(Most));
            return all.OrderBy(s=>shown.Contains(s)?0:1).ToList();
        }

        // Rows always share the whole panel evenly.
        public static int RowHeight(int count,int available){
            return available/Math.Max(1,count);
        }

        public static string Provider(string id){
            switch(id){
                case null: return "Locked";
                case "Claude": return "Claude Code";
                case "Gemini": return "Gemini CLI";
                default: return id;
            }
        }
    }

    internal sealed class FocusScreen : IDisposable
    {
        enum Kind { Input, Done, Working, Menu, Stopped, Check, Idle }

        const int Strip=28, Footer=24, Accent=8, Beacon=14, Inset=22, Pad=14;
        // Palette slots: background, rule, working accent, alert, done, muted text, title, text on the alert.
        const int Gold=0xffd166, Coral=0xff8a7a, WorkingLabel=0x9fb4c8, WorkingBars=0x7fb2e5, CalmTitle=0xc9d2db;
        const int OnAlertMuted=0x5a3300, BeaconLight=0xfff3dc;
        static readonly int[] Bars={2,4,6,8,7,5,3,5};
        readonly Dictionary<int,Font> fonts=new Dictionary<int,Font>();
        readonly SolidBrush brush=new SolidBrush(Color.White);
        readonly StringFormat line=new StringFormat(StringFormat.GenericTypographic){
            LineAlignment=StringAlignment.Near,Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.NoWrap
        };
        readonly StringFormat wrap=new StringFormat(StringFormat.GenericTypographic){
            LineAlignment=StringAlignment.Near,Trimming=StringTrimming.EllipsisWord
        };
        Graphics g;

        public void Dispose(){
            foreach(var f in fonts.Values)f.Dispose();
            brush.Dispose();line.Dispose();wrap.Dispose();
        }

        Font Bold(int px){return Face(px,true);}
        Font Plain(int px){return Face(px,false);}
        Font Face(int px,bool bold){
            Font f;
            int key=px*2+(bold?1:0);
            if(!fonts.TryGetValue(key,out f))fonts[key]=f=bold?
                Board.Face("Bahnschrift SemiBold SemiConden","Segoe UI Semibold",px):
                Board.Face("Bahnschrift SemiCondensed","Segoe UI",px);
            return f;
        }
        static int Scale(int height,double factor,int least,int most){
            return Math.Max(least,Math.Min(most,(int)Math.Round(height*factor)));
        }
        int Tall(Font f){return (int)Math.Ceiling(f.GetHeight(g));}
        int Wide(string s,Font f){return (int)Math.Ceiling(g.MeasureString(s??"",f,PointF.Empty,line).Width);}
        void Fill(int x,int y,int w,int h,int rgb){
            brush.Color=Landscape.ColorOf(rgb);
            g.FillRectangle(brush,x,y,w,h);
        }
        void Text(string s,int x,int y,int w,Font f,int rgb,StringAlignment align=StringAlignment.Near){
            line.Alignment=align;
            brush.Color=Landscape.ColorOf(rgb);
            g.DrawString(s??"",f,brush,new RectangleF(x,y,w,f.Size*1.6f),line);
            line.Alignment=StringAlignment.Near;
        }
        // Lines a title needs at this width, up to the given limit.
        int Lines(string s,Font f,int width,int limit){
            if(limit<=1)return 1;
            int chars,lines;
            g.MeasureString(s??"",f,new SizeF(width,Tall(f)*limit+1),wrap,out chars,out lines);
            return Math.Max(1,Math.Min(limit,lines));
        }

        static Kind KindOf(PanelRow row){
            if(InputPulse.Active(row))return Kind.Input;
            switch(row.Glyph){
                case Glyphs.Done: return Kind.Done;
                case Glyphs.Paused: return Kind.Menu;
                case Glyphs.Stopped: return Kind.Stopped;
                case Glyphs.Unknown: return Kind.Check;
                case Glyphs.Idle: return Kind.Idle;
                default: return Kind.Working;
            }
        }
        static string Label(Kind kind){
            switch(kind){
                case Kind.Input: return "Needs you";
                case Kind.Done: return "Done";
                case Kind.Menu: return "Menu open";
                case Kind.Stopped: return "Stopped";
                case Kind.Check: return "Check";
                case Kind.Idle: return "Idle";
                default: return "Working";
            }
        }
        // A two-second pulse sampled four times a second. It changes only the 16 px tile column
        // at the left edge: about 10 KB per step when one row fills the whole panel.
        static int Pulse(long ms,int[] p){
            int step=(int)((ms/250)%8);
            return GridArt.Blend(p[7],BeaconLight,.5+.5*Math.Cos(step*Math.PI/4));
        }

        public void Draw(Graphics graphics,PanelRow[] rows,int w,int h,List<string> widgets,Theme theme,long ms,int more,bool still){
            g=graphics;
            var p=theme.Palette;
            g.Clear(Landscape.ColorOf(p[0]));
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.None;
            int top=0;
            if(widgets.Count>0){
                top=Strip;
                int column=w/widgets.Count;
                for(int i=0;i<widgets.Count;i++)Text(widgets[i],i*column,6,column,Plain(14),p[5],StringAlignment.Center);
                Fill(0,top-1,w,1,p[1]);
            }
            var shown=rows.Where(r=>r!=null && r.Glyph!=Glyphs.Empty).Take(Focus.Most).ToArray();
            if(shown.Length==0){
                int mid=top+(h-top)/2;
                Text("All clear",0,mid-34,w,Bold(32),CalmTitle,StringAlignment.Center);
                Text("Nothing needs you",0,mid+12,w,Plain(17),p[5],StringAlignment.Center);
                return;
            }
            // The rows always share the whole panel. Two sessions get half each, three a third each.
            int footer=more>0?Footer:0;
            int available=h-top-footer;
            for(int i=0;i<shown.Length;i++){
                int y=top+i*available/shown.Length, next=top+(i+1)*available/shown.Length;
                Row(shown[i],y,w,next-y,p,ms,still,i==shown.Length-1);
            }
            if(more>0)Text("+"+more+" more",Inset,h-Footer+4,w-2*Inset,Plain(14),p[5]);
        }

        // One change over the whole panel, big enough to read in a glance. Nothing on it moves,
        // so the link stays free for the backlight.
        public void Card(Graphics graphics,PanelRow row,int w,int h,Theme theme){
            g=graphics;
            var p=theme.Palette;
            var kind=KindOf(row);
            g.Clear(Landscape.ColorOf(kind==Kind.Input?p[3]:p[4]));
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            int ink=p[7],width=w-2*Inset;
            string label=Label(kind);
            var big=Bold(Math.Min(h/3,96*width/Math.Max(1,Wide(label,Bold(96)))));
            var title=Bold(w<400?30:34);
            var small=Plain(20);
            int gap=8,titleLine=Tall(title),smallLine=Tall(small);
            int lines=Lines(row.Title,title,width,w<400?4:2);
            int y=(h-Tall(big)-lines*titleLine-smallLine-2*gap)/2;
            Text(label,Inset,y,w-Inset,big,ink);
            y+=Tall(big)+gap;
            g.DrawString(row.Title??"",title,brush,new RectangleF(Inset,y,width,lines*titleLine+1),lines>1?wrap:line);
            Text(Focus.Provider(row.Provider),Inset,y+lines*titleLine+gap,width,small,ink);
        }

        void Row(PanelRow row,int y,int w,int height,int[] p,long ms,bool still,bool last){
            var kind=KindOf(row);
            bool alert=kind==Kind.Input;
            if(alert)Fill(0,y,w,height,p[3]);
            else if(kind==Kind.Done)Fill(0,y,w,height,GridArt.Blend(p[0],p[4],.1));
            if(!alert && !last)Fill(Inset,y+height-1,w-2*Inset,1,p[1]);

            int accent;
            switch(kind){
                case Kind.Input: accent=still?p[7]:Pulse(ms,p); break;
                case Kind.Done: accent=p[4]; break;
                case Kind.Menu: case Kind.Check: accent=Gold; break;
                case Kind.Stopped: accent=Coral; break;
                case Kind.Idle: accent=p[1]; break;
                default: accent=p[2]; break;
            }
            // A small gap between bars keeps neighbouring rows of the same state apart.
            Fill(0,y,alert?Beacon:Accent,alert || last?height:height-2,accent);

            // Type grows with the row, so one or two sessions fill the panel instead of floating in it.
            var title=Bold(Scale(height,.22,17,40));
            var state=Bold(Scale(height,.13,17,26));
            var small=Plain(Scale(height,.1,14,20));
            int titleLine=Tall(title),stateLine=Tall(state),smallLine=Tall(small);
            // Portrait is too narrow for a status column, so the status moves to the provider line.
            bool narrow=w<400;
            int right=w-16, x=Inset;
            int column=narrow?0:Math.Max(112,(int)(state.Size*5.6));
            int titleWidth=right-column-x-(narrow?0:10);
            int gap=Math.Max(4,(int)(title.Size*.18));
            int sub=narrow?Math.Max(stateLine,smallLine):smallLine;
            int limit=Math.Max(1,(height-2*Pad-gap-sub)/titleLine);
            int lines=Lines(row.Title,title,titleWidth,Math.Min(2,limit));
            int block=lines*titleLine+gap+sub;
            int ty=y+(height-block)/2-2;
            int ink=alert?p[7]:kind==Kind.Idle?p[5]:p[6];
            int muted=alert?OnAlertMuted:p[5];
            brush.Color=Landscape.ColorOf(ink);
            g.DrawString(row.Title??"",title,brush,new RectangleF(x,ty,titleWidth,lines*titleLine+1),lines>1?wrap:line);
            int subTop=ty+lines*titleLine+gap;
            Text(Focus.Provider(row.Provider),x,subTop+(sub-smallLine)/2,narrow?(right-x)/2:titleWidth,small,muted);

            int labelInk;
            switch(kind){
                case Kind.Input: labelInk=p[7]; break;
                case Kind.Done: labelInk=p[4]; break;
                case Kind.Menu: case Kind.Check: labelInk=Gold; break;
                case Kind.Stopped: labelInk=Coral; break;
                case Kind.Idle: labelInk=p[5]; break;
                default: labelInk=WorkingLabel; break;
            }
            string label=Label(kind),clock=Rows.Clock(row.Elapsed);
            int labelRight,labelTop;
            if(narrow){
                int clockWidth=Wide(clock,small);
                Text(clock,right-clockWidth,subTop+(sub-smallLine)/2,clockWidth+2,small,muted);
                labelRight=right-clockWidth-8;
                labelTop=subTop+(sub-stateLine)/2;
            }else{
                int stack=stateLine+3+smallLine;
                labelTop=y+(height-stack)/2-2;
                Text(clock,right-column,labelTop+stateLine+3,column,small,muted,StringAlignment.Far);
                labelRight=right;
            }
            // Right-aligned in the same way as the time below it, so both end on one edge.
            int labelWidth=Wide(label,state);
            Text(label,labelRight-labelWidth-40,labelTop,labelWidth+40,state,labelInk,StringAlignment.Far);
            if(kind==Kind.Working){
                // Three small bars beside the label, four steps a second, so working rows look alive.
                double zoom=state.Size/17.0;
                int bar=Math.Max(2,(int)Math.Round(2*zoom)),tallest=(int)Math.Round(10*zoom);
                int bx=labelRight-labelWidth-8-bar*5, by=labelTop+(int)(stateLine*.78);
                int f=still?2:(int)(ms/250)+row.Phase;
                int tone=WorkingBars;
                for(int k=0;k<3;k++){int bh=(int)Math.Round((Bars[(f+k*3)%8]+2)*zoom);Fill(bx+k*bar*2,by-Math.Min(tallest,bh),bar,Math.Min(tallest,bh),tone);}
            }
        }
    }
}
