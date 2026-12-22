using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace PipDesk
{
    // Drawing input has no reference to session metadata.
    internal class PanelRow
    {
        public string Title;
        public string Glyph;
        public long Age;      // ms since this glyph began, drives the one-off check draw-on
        public long Elapsed;  // ms shown in the timer column
        public int Phase;     // keeps animated rows out of lockstep

        public string Provider;
        public bool MenuOpen;
    }

    internal sealed class Row : PanelRow
    {
        public Session Source;
    }

    internal static class Glyphs
    {
        public const string Empty="empty";
        public const string Running="running",Done="done",Paused="paused",Idle="idle",Stopped="stopped",Unknown="unknown";
        // The picture for each session state.
        public static string Live(string state)
        {
            switch (state) {
                case "busy": return Running;
                case "done": return Done;
                case "waiting": case "dialog": return Paused;
                case "stopped": return Stopped;
                case "idle": return Idle;
                default: return Unknown;
            }
        }

    }

    internal static class Rows
    {
        public const int Band=112, Margin=4, Tallest=40;
        public static readonly int[] Choices={4,5,6,7,8,9,10};

        // Rows share the space under the band. More rows means shorter rows and smaller type.
        public static int Height(int count,int rotation)
        {
            int h=rotation>=2 ? 320 : 480;
            return Math.Min(Tallest,(h-Band-Margin)/Math.Max(1,count));
        }

        public static string Clock(long ms)
        {
            long s=Math.Max(0,ms/1000);
            if (s<60) return s+"s";
            if (s<3600) return s/60+"m";
            if (s<172800) return s/3600+"h";
            return Math.Min(99,s/86400)+"d";
        }

        // FNV-1a. Stable across processes and .NET versions, unlike string.GetHashCode.
        public static int Hash(string text)
        {
            uint h=2166136261;
            foreach (byte b in Encoding.UTF8.GetBytes(text)) { h^=b; h*=16777619; }
            return (int)(h & 0x7fffffff);
        }

        public static string Code(Session s)
        {
            return (Hash(s.Key)&0xffffff).ToString("X6");
        }

        // Use the source timestamp, never the time a record was polled or acknowledged.
        internal static IOrderedEnumerable<Session> Newest(IEnumerable<Session> sessions){
            return sessions.OrderByDescending(s=>s.State=="waiting").ThenByDescending(s=>s.Changed)
                .ThenBy(Tracker.Rank).ThenBy(s=>s.Key,StringComparer.Ordinal);
        }
        public static List<Session> Recent(IEnumerable<Session> sessions,long wall){
            const long horizon=12*60*60*1000L;
            if(sessions==null)return new List<Session>();
            // An unanswered question never ages out. It would leave a blocked session behind an all-clear screen.
            return Newest(sessions.Where(s=>s.Changed>0 && (s.State=="waiting" || s.Changed>wall-horizon) && s.Changed<=wall+300000)).ToList();
        }
        public static IEnumerable<Session> Visible(IEnumerable<Session> sessions,int count,long elapsed)
        {
            return Newest(sessions).Take(count);
        }

        // mask hides the names. locked hides the names and the tools as well.
        public static PanelRow[] ForPanel(Row[] rows,bool mask,bool locked=false)
        {
            return rows.Select((r,i)=>new PanelRow {
                Title=locked || (mask && r.Source==null)?"Session "+(i+1):mask?"Session "+Code(r.Source):r.Title,
                Provider=locked || r.Source==null?null:r.Source.Provider,
                MenuOpen=r.Source!=null && r.Source.State=="dialog",
                Glyph=r.Glyph,Age=r.Age,Elapsed=r.Elapsed,Phase=locked?i%8:r.Phase
            }).ToArray();
        }

        public static Guid[] Notices(Row[] visible)
        {
            return visible.Where(r=>r.Source!=null && r.Source.State=="done" && r.Source.Notice!=Guid.Empty)
                .Select(r=>r.Source.Notice).ToArray();
        }

        public static Row FromSession(Session s,long wall,bool duplicate=false){
            return new Row{
                Title=duplicate?"#"+Code(s)+"  "+s.Title:s.Title,
                Glyph=Glyphs.Live(s.State),Age=s.Age,
                Elapsed=s.Changed>0 && s.Changed<=wall ? wall-s.Changed : s.Age,
                Phase=Hash(s.Key)%8,Source=s
            };
        }
        // ordered: the caller has already sorted the list, as Focus does.
        public static Row[] Live(IList<Session> ranked,int count,long wall,long elapsed=0,bool ordered=false)
        {
            var duplicates=new HashSet<string>(ranked.GroupBy(s=>s.Provider+"|"+s.Title,StringComparer.OrdinalIgnoreCase)
                .Where(group=>group.Count()>1).Select(group=>group.Key),StringComparer.OrdinalIgnoreCase);
            return (ordered?ranked.Take(count):Visible(ranked,count,elapsed)).Select(s=>FromSession(s,wall,duplicates.Contains(s.Provider+"|"+s.Title))).ToArray();
        }
    }
}
