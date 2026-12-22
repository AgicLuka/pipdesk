using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Linq;

namespace PipDesk
{
    // Keep at most one plan per visible square. Font measurements only run when
    // the actual display string or available area changes, never on every tick.
    internal sealed class GridTitles : IDisposable
    {
        internal sealed class Plan
        {
            public string Title;
            public int Width,Height,Pitch;
            public Font Face;
            public long Since;
            public string[][] Pages;
            public int PageAt(long now){return (int)(Math.Max(0,now-Since)/4000%Pages.Length);}
        }
        readonly Plan[] plans=new Plan[SixGrid.Count];
        readonly Dictionary<int,Font> fonts=new Dictionary<int,Font>();
        readonly StringFormat format=new StringFormat(StringFormat.GenericTypographic){
            FormatFlags=StringFormatFlags.NoWrap|StringFormatFlags.MeasureTrailingSpaces,
            LineAlignment=StringAlignment.Center,Trimming=StringTrimming.None
        };
        static readonly string[] Glue={"in","on","a","an","to","the","for","from","with","of","and","at"};
        internal Font Face(int size){
            Font f;
            if(!fonts.TryGetValue(size,out f)){
                f=Board.Face("Bahnschrift SemiBold SemiConden","Segoe UI Semibold",size);
                fonts.Add(size,f);
            }
            return f;
        }
        float Width(Graphics g,Font f,string text){
            return g.MeasureString(text,f,2000,format).Width;
        }
        // Split a long identifier on case changes or separators before falling
        // back to a text-element boundary. Never slice a UTF-16 surrogate pair.
        IEnumerable<string> Pieces(Graphics g,Font font,string value,int width){
            while(Width(g,font,value)>width){
                var offsets=StringInfo.ParseCombiningCharacters(value);
                if(offsets.Length<2)break;
                int lo=1,hi=offsets.Length;
                while(hi-lo>1){
                    int mid=(lo+hi)/2;
                    if(Width(g,font,value.Substring(0,offsets[mid]))<=width)lo=mid;
                    else hi=mid;
                }
                int at=offsets[lo];
                for(int j=lo;j>=1;j--){
                    int p=offsets[j];
                    if(p<at/3)break;
                    if("./\\_#-".IndexOf(value[p-1])>=0 ||
                       (char.IsUpper(value[p]) && (char.IsLower(value[p-1]) || char.IsDigit(value[p-1]) ||
                         (p+1<value.Length && char.IsLower(value[p+1]))))){at=p;break;}
                }
                yield return value.Substring(0,at);
                value=value.Substring(at);
            }
            yield return value;
        }

        string[] Wrap(Graphics g,Font font,string text,int width){
            var words=new List<string>();
            var join=new List<bool>();
            foreach(string word in text.Split(new[]{' ','\t','\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                bool continuation=false;
                foreach(var piece in Pieces(g,font,word,width)){
                    words.Add(piece);join.Add(continuation);continuation=true;
                }
            }
            int n=words.Count;
            if(n==0)return new[]{""};
            // Dynamic programming balances line lengths without splitting words
            // that fit, and discourages an article or preposition at line end.
            var cost=new double[n+1];
            var next=new int[n];
            var lines=new string[n];
            for(int i=n-1;i>=0;i--){
                cost[i]=double.MaxValue;
                string line="";
                for(int j=i;j<n;j++){
                    line+=(j==i || join[j]?"":" ")+words[j];
                    double gap=width-Width(g,font,line);
                    if(gap<0 && j>i)break;
                    double score=5100+gap*gap+cost[j+1];
                    if(Glue.Contains(words[j],StringComparer.OrdinalIgnoreCase))score+=880;
                    if(j==n-1 && gap>width*.55)score+=3000;
                    if(score<cost[i]){cost[i]=score;next[i]=j+1;lines[i]=line;}
                }
            }
            var result=new List<string>();
            for(int i=0;i<n;i=next[i])result.Add(lines[i]);
            return result.ToArray();
        }
        internal Plan Prepare(Graphics g,int slot,string title,int width,int height,long now){
            var plan=plans[slot];
            if(plan!=null && plan.Title==title && plan.Width==width && plan.Height==height)return plan;
            plan=new Plan{Title=title,Width=width,Height=height,Since=now};
            int start=title.Length<30?22:18;
            for(int size=start;size>=15;size--){
                plan.Face=Face(size);
                plan.Pitch=size+(size>=18?3:2);
                var lines=Wrap(g,plan.Face,title,width-2);
                int capacity=height/plan.Pitch;
                if(lines.Length<=capacity){
                    plan.Pages=new[]{lines};
                    break;
                }
                if(size>15)continue;
                capacity=Math.Max(1,(height-6)/plan.Pitch);
                int count=(lines.Length+capacity-1)/capacity;
                plan.Pages=new string[count][];
                for(int page=0;page<count;page++){
                    int from=lines.Length*page/count,to=lines.Length*(page+1)/count;
                    plan.Pages[page]=lines.Skip(from).Take(to-from).ToArray();
                }
            }
            plans[slot]=plan;
            return plan;
        }
        public void Draw(Graphics g,int slot,string value,Rectangle bounds,long now,SolidBrush ink){
            var plan=Prepare(g,slot,value,bounds.Width,bounds.Height,now);
            int page=plan.PageAt(now);
            var lines=plan.Pages[page];
            bool more=plan.Pages.Length>1;
            int y=bounds.Y+(bounds.Height-(more?6:0)-lines.Length*plan.Pitch)/2;
            foreach(string line in lines){
                g.DrawString(line,plan.Face,ink,new RectangleF(bounds.X,y-4,bounds.Width,plan.Pitch+8),format);
                y+=plan.Pitch;
            }
            if(more){
                int step=Math.Min(12,bounds.Width/plan.Pages.Length);
                var color=ink.Color;
                for(int j=0;j<plan.Pages.Length;j++){
                    ink.Color=j==page?color:Color.FromArgb(85,color);
                    g.FillRectangle(ink,bounds.X+j*step,bounds.Bottom-4,Math.Max(1,step-3),2);
                }
                ink.Color=color;
            }
        }
        public void Forget(int slot){plans[slot]=null;}
        public void Clear(){Array.Clear(plans,0,plans.Length);}
        public void Dispose(){
            Clear();
            foreach(var font in fonts.Values)font.Dispose();
            format.Dispose();
        }
    }
}
