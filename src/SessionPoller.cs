using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace PipDesk
{
    internal sealed class Reading
    {
        public string Status;
        public List<Session> Items;
    }

    // One bounded, independent read per provider. The UI thread owns all state.
    internal sealed class SessionPoller
    {
        sealed class Channel
        {
            public bool Enabled,Discard;
            public string Folder;
            public long Due,Started,NextWarning;
            public Task<Reading> Pending;
        }

        readonly Dictionary<string,Channel> channels=Inputs.Names.ToDictionary(n=>n,n=>new Channel());
        readonly Func<string,string,Task<Reading>> read;
        public readonly Dictionary<string,string> Status=Inputs.Names.ToDictionary(n=>n,n=>"Off");
        public readonly Tracker Tracker;
        // Sessions that started waiting for input or finished during the last poll.
        public readonly List<Session> Raised=new List<Session>();
        public int Requests {get{return Raised.Count(s=>s.State=="waiting");}}

        public SessionPoller(Func<string,string,Task<Reading>> reader=null,ClearedTurns cleared=null){
            read=reader??Read;
            Tracker=new Tracker(cleared);
        }
        static Task<Reading> Read(string name,string folder){
            return Task.Run(()=>{
                var inputs=new Inputs();
                var items=inputs.Read(new[]{name},folder);
                return new Reading{Status=inputs.Status[name],Items=items};
            });
        }
        public bool Configure(string[] enabled,string claudeFolder){
            bool changed=false;
            foreach(var pair in channels){
                string name=pair.Key;
                var c=pair.Value;
                string folder=name=="Claude"?claudeFolder:null;
                bool on=enabled.Contains(name);
                if(c.Enabled==on && c.Folder==folder)continue;
                c.Discard=true;c.Enabled=on;c.Folder=folder;c.Due=0;
                Status[name]=on?"Checking…":"Off";
                Tracker.RemoveDisabled(Inputs.Names.Where(n=>n!=name).ToArray());
                changed=true;
            }
            return changed;
        }
        public void Suspend(){
            foreach(var c in channels.Values){c.Discard=true;c.Due=0;}
            Tracker.Interrupt();
        }
        public int Poll(long now){
            Raised.Clear();
            foreach(var pair in channels){
                var name=pair.Key;var c=pair.Value;
                if(c.Pending!=null && c.Pending.IsCompleted){
                    var completed=c.Pending;
                    c.Pending=null;
                    if(completed.IsFaulted)completed.Exception.Handle(e=>true);
                    if(!c.Discard && c.Enabled){
                        bool late=now-c.Started>4000;
                        if(!late && completed.Status==TaskStatus.RanToCompletion){
                            Status[name]=completed.Result.Status;
                            Tracker.Update(completed.Result.Items,now,name);
                            Raised.AddRange(Tracker.Raised);
                        }else{
                            Status[name]=late?"Delayed":"Unavailable";
                            Tracker.Update(new Session[0],now,name);
                        }
                    }
                }
                if(!c.Enabled)continue;
                if(c.Pending!=null && now>=c.NextWarning){
                    c.NextWarning=now+4000;
                    Status[name]="Delayed";
                    Tracker.Update(new Session[0],now,name);
                }
                if(c.Pending==null && now>=c.Due){
                    c.Discard=false;c.Due=now+650;c.Started=now;c.NextWarning=now+4001;
                    c.Pending=read(name,c.Folder);
                }
            }
            return Raised.Count(s=>s.State=="done");
        }
    }
}
