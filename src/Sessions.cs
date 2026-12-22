using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace PipDesk
{
    internal sealed class Session
    {
        public string Key, Tag, Title, Project, State;
        // The tool's own session ID, when Key also names a process. It survives closing and reopening.
        public string Id;
        public string Provider="Claude";
        public string Previous;
        public long Changed,TurnStart,TurnOrdinal;
        public bool ConfirmedEnd;
        // The turn has ended, but a command it started is still running. State says busy.
        public bool Background;
        // Monotonic milliseconds since the shown state began. Drives the one-off completion mark.
        public long Age;
        public bool Highlight;
        public Guid Notice;
        public Session Copy() { return (Session)MemberwiseClone(); }
    }

    // Only read small named process records. Never touch keys, history or transcripts.
    internal sealed class SessionReader
    {
        public readonly string Folder;
        private readonly Func<int,long,bool> live;
        // Looked up at most once per reader, and only when a session says it is idle.
        private readonly Lazy<Func<int,bool>> jobs;
        private readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength=65536, RecursionLimit=16 };

        public SessionReader(string folder, Func<int,long,bool> check, Func<Func<int,bool>> background=null)
        {
            Folder=folder;
            live=check;
            jobs=new Lazy<Func<int,bool>>(background??(()=>pid=>false));
        }

        public static string DefaultFolder()
        {
            var root=Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            if (string.IsNullOrWhiteSpace(root))
                root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),".claude");
            return Path.Combine(root,"sessions");
        }

        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr OpenProcess(uint access,bool inherit,int pid);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetProcessTimes(IntPtr process,out long creation,out long exit,out long kernel,out long user);
        [DllImport("kernel32.dll",SetLastError=true)] static extern bool GetExitCodeProcess(IntPtr process,out uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
        const uint QueryLimited=0x1000, StillActive=259;

        // Creation time as a FILETIME, or zero when the process is gone or off limits.
        internal static long Started(int pid)
        {
            IntPtr handle=OpenProcess(QueryLimited,false,pid);
            if (handle==IntPtr.Zero) return 0;
            try {
                long start,exit,kernel,user;
                return GetProcessTimes(handle,out start,out exit,out kernel,out user)?start:0;
            } finally { CloseHandle(handle); }
        }

        public static bool IsLive(int pid, long created)
        {
            if (created>0) {
                // Claude for Windows records the exact process creation FILETIME as a decimal string.
                // Limited query rights also work on elevated processes, so a session started in an
                // administrator terminal still counts. Process.StartTime asks for more and fails there.
                IntPtr handle=OpenProcess(QueryLimited,false,pid);
                if (handle==IntPtr.Zero) return false;
                try {
                    long start,exit,kernel,user;uint code;
                    return GetProcessTimes(handle,out start,out exit,out kernel,out user) && start==created &&
                        GetExitCodeProcess(handle,out code) && code==StillActive;
                } finally { CloseHandle(handle); }
            }
            try {
                using (var p=Process.GetProcessById(pid)) {
                    string name=p.ProcessName.ToLowerInvariant();
                    return (name=="claude" || name=="node" || name=="bun") && !p.HasExited;
                }
            } catch (ArgumentException) { return false; }
              catch (InvalidOperationException) { return false; }
              catch (System.ComponentModel.Win32Exception) { return false; }
        }

        private static string Clean(string value)
        {
            var text=new StringBuilder();
            bool gap=false;
            foreach (char c in value) {
                if (char.IsWhiteSpace(c) || char.IsControl(c)) { gap=true; continue; }
                if (char.GetUnicodeCategory(c)==UnicodeCategory.Format) continue;
                if (gap && text.Length!=0) text.Append(' ');
                gap=false;
                text.Append(c);
                if (text.Length>=128 && !char.IsHighSurrogate(c)) break;
            }
            return text.ToString();
        }

        private Session Parse(string file)
        {
            int pid;
            if (!int.TryParse(Path.GetFileNameWithoutExtension(file),NumberStyles.None,CultureInfo.InvariantCulture,out pid) || pid<=0) return null;
            string payload=LocalFiles.Text(file,65536);
            var fields=json.DeserializeObject(payload) as Dictionary<string,object>;
            if (fields==null) return null;
            Func<string,string> get = key => fields.ContainsKey(key) ? Convert.ToString(fields[key],CultureInfo.InvariantCulture) : "";
            string id=Clean(get("sessionId"));
            if (id.Length==0 || get("pid")!=pid.ToString(CultureInfo.InvariantCulture)) return null;
            long created,changed;
            string stamp=get("procStart");
            if((!long.TryParse(stamp,out created) || created<=0) && stamp.Length!=0)return null;
            if (!live(pid,created)) return null;
            if (!long.TryParse(get("statusUpdatedAt"),out changed)) long.TryParse(get("startedAt"),out changed);
            if(changed<0 || changed>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+300000)changed=0;
            var project=Clean(get("cwd").TrimEnd('\\','/').Split('\\','/').Last());
            var title=Clean(get("name"));
            if (project.Length==0) project="Claude";
            long prompted;
            long.TryParse(get("promptedAt"),out prompted);
            string state=get("status");
            switch (state) {
                case "busy": case "idle": break;
                case "shell": state="busy"; break;
                case "waiting": if (get("waitingFor")=="dialog open") state="dialog"; break;
                case "failed": case "cancelled": case "interrupted": case "stopped": state="stopped"; break;
                default: state="unknown"; break;
            }
            bool background=state=="idle" && jobs.Value(pid);
            if(background)state="busy";
            // A message sent while the session is already working leaves its status time alone.
            if(state=="busy" && prompted>changed && prompted<=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()+300000)changed=prompted;
            return new Session {
                Key=pid+"/"+created+"/"+id, Tag=id.Substring(0,Math.Min(4,id.Length)).ToUpperInvariant(),
                Title=title.Length>0 ? title : project, Project=project, State=state, Changed=changed, Background=background,
                // Went idle after a prompt: a finished turn, not a session that was only opened.
                Id=id, TurnStart=Math.Max(0,prompted), ConfirmedEnd=state=="idle" && prompted>0 && changed>=prompted
            };
        }

        public List<Session> Read()
        {
            var sessions=new List<Session>();
            LocalFiles.Require(Folder);
            try {
                var files=new DirectoryInfo(Folder).EnumerateFiles("*.json")
                    .Where(f=>{
                        int pid;
                        return f.Extension.Equals(".json",StringComparison.OrdinalIgnoreCase) &&
                            int.TryParse(Path.GetFileNameWithoutExtension(f.Name),NumberStyles.None,CultureInfo.InvariantCulture,out pid) &&
                            pid>0 && (f.Attributes&FileAttributes.ReparsePoint)==0 && f.Length<=65536;
                    }).Take(4096).OrderByDescending(f=>f.LastWriteTimeUtc);
                foreach(var candidate in files){
                    if(sessions.Count>=512)break;
                    string file=candidate.FullName;
                    try {
                        var s=Parse(file);
                        if (s!=null) sessions.Add(s);
                    } catch (InvalidDataException) { }
                      catch (IOException) { }
                      catch (UnauthorizedAccessException) { }
                      catch (ArgumentException) { }
                      catch (InvalidOperationException) { }
                      catch (FormatException) { }
                      catch (OverflowException) { }
                }
            } catch (IOException) { if(sessions.Count==0)throw; }
              catch (UnauthorizedAccessException) { if(sessions.Count==0)throw; }
            foreach (var group in sessions.GroupBy(s=>s.Tag).Where(g=>g.Count()>1))
                foreach (var s in group) s.Tag=s.Key.Split('/')[0];
            return sessions;
        }
    }

    internal sealed class Tracker
    {
        private class History
        {
            public Session Last;
            public string Shown,Previous;
            public long Seen, IdleSince, DoneAt, ShownSince;
            // Source time of a finish carried over from a closed process. Zero when Last has it.
            public long Finish;
            public bool Active,Detached,Continuous;
            // Last seen working in the background only.
            public bool Background;
            public Guid Notice;
            public void Drop(){Notice=Guid.Empty;Finish=0;}
        }
        // When a background command ends, Claude usually wakes up and carries on. Wait for that
        // before calling it a finish.
        const long Settle=1250, SettleBackground=10000;
        private readonly Dictionary<string,History> state=new Dictionary<string,History>();
        public List<Session> Items { get; private set; }
        // Sessions that started waiting for input or finished in the last update.
        public readonly List<Session> Raised=new List<Session>();
        public int Notices { get { return Raised.Count(s=>s.State=="done"); } }
        public int Requests { get { return Raised.Count(s=>s.State=="waiting"); } }
        readonly ClearedTurns cleared;
        readonly Func<long> wall;
        public Tracker(ClearedTurns done=null,Func<long> clock=null){
            cleared=done??new ClearedTurns();
            wall=clock??(()=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        }

        internal static int Rank(Session s)
        {
            // A blocked turn must outrank even a newly completed one.
            if (s.State=="waiting") return -1;
            if (s.Highlight && s.State=="done") return 0;
            switch(s.State) {
                case "dialog": return 1;
                case "stopped": return 2;
                case "done": return 3;
                case "unknown": return 4;
                case "busy": return 5;
                default: return 6;
            }
        }

        // Completion requires continuous positive observations. A read gap cannot
        // supply the second idle sample or complete a turn after sleep.
        public void Interrupt(){
            foreach(var h in state.Values){h.Active=false;h.IdleSince=-1;h.Continuous=false;}
        }
        public void Update(IEnumerable<Session> current,long now,string provider=null)
        {
            Raised.Clear();
            var seen=new HashSet<string>();
            var items=current.Where(s=>provider==null || s.Provider==provider).ToList();
            var live=new HashSet<string>(items.Select(s=>s.Key));
            foreach(var item in items){
                if(!seen.Add(item.Key))continue;
                History h;
                bool first=false;
                if(!state.TryGetValue(item.Key,out h)){
                    h=Reopened(item,live);
                    first=h==null;
                    if(first)h=new History{IdleSince=-1};
                    state.Add(item.Key,h);
                }
                // A question already open when PipDesk starts is on the panel, but makes no sound.
                if(item.State=="waiting" && (first?wall()-item.Changed<10000:h.Last.State!="waiting"))Raised.Add(item.Copy());
                // The source itself says a turn ended while nobody was watching. Show it quietly.
                if(first && item.State=="idle" && item.ConfirmedEnd && wall()-item.Changed<Focus.DoneFor && !cleared.Contains(item)){
                    h.DoneAt=now;h.Notice=Guid.NewGuid();
                }
                if(now-h.Seen>4000){h.Active=false;h.IdleSince=-1;h.Continuous=false;}
                // Codex can persist an entire turn between polls. Require newer
                // turn metadata on the same continuously observed thread.
                if(h.Continuous && item.ConfirmedEnd && item.State=="idle" && h.Last.TurnStart>0 &&
                   (item.TurnStart>h.Last.TurnStart || (item.TurnStart==h.Last.TurnStart && item.TurnOrdinal>h.Last.TurnOrdinal))){
                    h.Active=true;h.IdleSince=-1;h.Drop();
                }
                h.Continuous=true;
                h.Last=item.Copy();
                h.Seen=now;
                h.Detached=false;
                if(item.State!="idle")h.Background=item.Background;
                if(item.State=="busy" || item.State=="waiting"){
                    h.Active=true;h.IdleSince=-1;h.Drop();
                }else if(item.State=="idle" && h.Active){
                    if(h.IdleSince<0)h.IdleSince=now;
                    if(now-h.IdleSince>=(h.Background?SettleBackground:Settle)){
                        h.Active=h.Background=false;h.DoneAt=now;h.Notice=Guid.NewGuid();
                        var ended=item.Copy();
                        ended.State="done";ended.Notice=h.Notice;
                        Raised.Add(ended);
                    }else h.Last.State="busy";
                }else if(item.State!="idle"){
                    h.IdleSince=-1;
                    if(item.State!="dialog"){h.Active=false;h.Drop();}
                }
            }
            foreach(var key in state.Keys.Where(k=>!seen.Contains(k)).ToArray()){
                var h=state[key];
                if(provider!=null && h.Last.Provider!=provider)continue;
                h.Continuous=false;
                h.IdleSince=-1;
                if(now-h.Seen<=4000)continue;
                // Preserve confirmed, unseen finishes when their process or history disappears.
                if(h.Notice!=Guid.Empty && now-h.Seen<Focus.DoneFor){h.Detached=true;h.Last.State="idle";}
                else state.Remove(key);
            }
            foreach(var key in state.Where(p=>p.Value.Detached).OrderByDescending(p=>p.Value.DoneAt)
                .Skip(256).Select(p=>p.Key).ToArray())state.Remove(key);
            Publish(now);
        }

        // The same session under a new process. Take over its row instead of adding a second one.
        // Two live processes that share a session keep their own rows.
        History Reopened(Session item,HashSet<string> live){
            if(string.IsNullOrEmpty(item.Id))return null;
            var old=state.Where(p=>!live.Contains(p.Key) && p.Value.Last.Provider==item.Provider && p.Value.Last.Id==item.Id)
                .OrderByDescending(p=>p.Value.Seen).ToList();
            if(old.Count==0)return null;
            foreach(var p in old)state.Remove(p.Key);
            var h=old[0].Value;
            // Work cut short by closing the process is not a finish.
            h.Active=false;h.IdleSince=-1;h.Continuous=false;
            if(h.Notice!=Guid.Empty && h.Finish==0)h.Finish=h.Last.Changed;
            return h;
        }

        long published;
        void Publish(long now)
        {
            published=now;
            var result=new List<Session>();
            foreach(var h in state.Values){
                var s=h.Last.Copy();
                if(s.State=="idle" && h.Notice!=Guid.Empty){
                    s.State="done";
                    s.Notice=h.Notice;
                    if(h.Finish>0)s.Changed=h.Finish;
                    s.Highlight=now-h.DoneAt<20000;
                }
                if(h.Shown!=s.State){h.Previous=h.Shown;h.Shown=s.State;h.ShownSince=now;}
                s.Previous=h.Previous;
                s.Age=now-h.ShownSince;
                result.Add(s);
            }
            Items=result.OrderBy(Rank).ThenByDescending(s=>s.Changed).ThenBy(s=>s.Key,StringComparer.Ordinal).ToList();
        }

        public void Acknowledge(IEnumerable<Guid> shown)
        {
            var ids=new HashSet<Guid>(shown);
            ids.Remove(Guid.Empty);
            cleared.Add(state.Values.Where(h=>ids.Contains(h.Notice)).Select(h=>h.Last),wall());
            foreach(var key in state.Where(p=>ids.Contains(p.Value.Notice)).Select(p=>p.Key).ToArray()){
                if(state[key].Detached)state.Remove(key);
                else state[key].Drop();
            }
            Publish(published);
        }
        public void RemoveDisabled(string[] enabled)
        {
            foreach(var key in state.Where(p=>!enabled.Contains(p.Value.Last.Provider)).Select(p=>p.Key).ToList())state.Remove(key);
            Publish(published);
        }
    }
}
