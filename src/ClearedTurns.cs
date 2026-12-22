using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;

namespace PipDesk
{
    // Finishes the user has already cleared, so a restart does not bring them back.
    // Holds a hash and a finish time. Never a title, a folder or a session ID.
    internal sealed class ClearedTurns
    {
        [DataContract] internal sealed class Entry
        {
            [DataMember] public int Id {get;set;}
            [DataMember] public long Finish {get;set;}
        }
        public static readonly string LocalPath=Path.Combine(Path.GetDirectoryName(Preferences.LocalPath),"cleared.json");
        readonly string path;
        List<Entry> entries=new List<Entry>();

        // Without a path the list lives in memory only.
        public ClearedTurns(string file=null){
            path=file;
            if(path==null)return;
            try{
                if(LocalFiles.Allowed(path) && File.Exists(path))
                    entries=Json.Parse<List<Entry>>(Json.Read(path)).Where(e=>e!=null).ToList();
            }catch(Exception){entries=new List<Entry>();}
        }
        static int Id(Session s){return Rows.Hash(s.Provider+"/"+(s.Id??s.Key));}
        public bool Contains(Session s){
            int id=Id(s);
            return entries.Any(e=>e.Id==id && e.Finish>=s.Changed);
        }
        public void Add(IEnumerable<Session> sessions,long wall){
            var added=sessions.Select(s=>new Entry{Id=Id(s),Finish=s.Changed}).ToList();
            if(added.Count==0)return;
            // Older finishes are never restored, so there is no need to remember them.
            entries=entries.Where(e=>wall-e.Finish<Focus.DoneFor && added.All(a=>a.Id!=e.Id)).Concat(added).ToList();
            if(path!=null)Preferences.Write(path,Json.Write(entries));
        }
    }
}
