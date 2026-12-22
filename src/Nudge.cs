using System;
using System.Collections.Generic;
using System.Linq;

namespace PipDesk
{
    // What the panel does right now: one session over the whole panel, or none, and how bright.
    internal struct Look
    {
        public Session Card;
        public int Level;
    }

    // Gets the panel noticed from the corner of an eye. The backlight reacts at once, while
    // repainting every pixel takes over two seconds, so a change flashes first and paints second.
    internal sealed class Nudge
    {
        // Two flashes a second. Never go above three, the limit for photosensitive viewers.
        const long Half=250, Flash=4*Half;
        // A question flashes once more when its card has been painted.
        const long Again=4000, Question=12000, Finish=7000;
        const long RemindEvery=30000, RemindFor=10*60*1000;
        const int Bright=100, Dim=20;

        // First time each open question was seen here.
        readonly Dictionary<string,long> open=new Dictionary<string,long>();
        Session card,next;
        long since,flashed;

        public Nudge(){Clear();}
        public void Clear(){
            card=next=null;
            open.Clear();
            flashed=-RemindEvery;
        }
        void Show(Session s,long now){card=s;since=flashed=now;}

        // Sessions that have just asked or finished. A question always takes the panel, and the
        // finish it interrupts, or that arrives meanwhile, follows it.
        public void Raise(IEnumerable<Session> raised,long now){
            foreach(var s in raised.OrderBy(s=>s.State=="waiting")){
                bool asking=card!=null && card.State=="waiting";
                if(s.State!="waiting" && asking){next=s;continue;}
                if(s.State=="waiting" && card!=null && !asking)next=card;
                Show(s,now);
            }
        }
        static bool Current(Session s,IList<Session> items){
            return items.Any(i=>i.Key==s.Key && i.State==s.State && i.Notice==s.Notice);
        }

        public Look At(IList<Session> items,int normal,long now){
            var waiting=items.Where(s=>s.State=="waiting").Select(s=>s.Key).ToList();
            foreach(var key in open.Keys.Except(waiting).ToArray())open.Remove(key);
            foreach(var key in waiting)if(!open.ContainsKey(key))open.Add(key,now);

            // An answered question or a cleared finish gives the panel back immediately.
            if(card!=null && (now-since>=(card.State=="waiting"?Question:Finish) || !Current(card,items)))card=null;
            if(card==null && next!=null){
                if(Current(next,items))Show(next,now);
                next=null;
            }
            if(card==null && now-flashed>=RemindEvery && open.Values.Any(first=>now-first<RemindFor))flashed=now;

            // Bright for as long as a question is open, so brightness alone says "look here".
            int level=card!=null || waiting.Count>0?Bright:normal;
            long beat=now-flashed;
            if(card!=null && card.State=="waiting" && now-since>=Again)beat=now-since-Again;
            if(beat<Flash)level=beat/Half%2==0?Bright:Math.Min(normal,Dim);
            return new Look{Card=card!=null && now-since>=Flash?card:null,Level=level};
        }
    }
}
