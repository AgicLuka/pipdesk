using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Text;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Globalization;

namespace PipDesk
{
    // Native read-only Windows SQLite. Query only the status and optional display name columns.
    internal static class LocalDb
    {
        const string Lib="winsqlite3.dll";
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_prepare_v2(IntPtr db,byte[] sql,int size,out IntPtr stmt,IntPtr tail);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int col);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_column_count(IntPtr stmt);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int sqlite3_busy_timeout(IntPtr db,int ms);
        static byte[] Utf(string s){return Encoding.UTF8.GetBytes(s+"\0");}
        public static List<string[]> Query(string path,string sql){
            LocalFiles.Require(path);
            foreach(var suffix in new[]{"-wal","-shm","-journal"})LocalFiles.Require(path+suffix);
            if(!File.Exists(path))throw new FileNotFoundException();
            IntPtr db=IntPtr.Zero,statement=IntPtr.Zero;
            try {
                string uri=new Uri(Path.GetFullPath(path)).AbsoluteUri+"?mode=ro";
                // A closed WAL database may have neither a WAL nor a shared memory file.
                // For those, use a single read-only snapshot and reopen on every poll.
                if(!File.Exists(path+"-wal") && !File.Exists(path+"-shm") && !File.Exists(path+"-journal"))uri+="&immutable=1";
                if(sqlite3_open_v2(Utf(uri),out db,1|64,IntPtr.Zero)!=0)throw new IOException("Cannot read status database.");
                // Codex and Antigravity checkpoint now and then. Wait briefly instead of skipping a poll.
                sqlite3_busy_timeout(db,250);
                if(sqlite3_prepare_v2(db,Utf(sql),-1,out statement,IntPtr.Zero)!=0)throw new InvalidDataException("Unsupported status schema.");
                var result=new List<string[]>();
                int rc;
                while((rc=sqlite3_step(statement))==100){
                    var row=new string[sqlite3_column_count(statement)];
                    for(int i=0;i<row.Length;i++)row[i]=Marshal.PtrToStringUni(sqlite3_column_text16(statement,i))??"";
                    result.Add(row);
                }
                if(rc!=101)throw new IOException("Status database is busy.");
                return result;
            } finally {
                if(statement!=IntPtr.Zero)sqlite3_finalize(statement);
                if(db!=IntPtr.Zero)sqlite3_close(db);
            }
        }
        public static string Latest(string root,string prefix){
            LocalFiles.Require(root);
            if(!Directory.Exists(root))return null;
            return Directory.EnumerateFiles(root,prefix+"_*.sqlite").Where(p=>{
                    string name=Path.GetFileNameWithoutExtension(p);
                    return name.Length>prefix.Length+1 && name.Substring(prefix.Length+1).All(char.IsDigit) && LocalFiles.Allowed(p);
                })
                .OrderByDescending(p=>Path.GetFileName(p).Length).ThenByDescending(p=>p,StringComparer.Ordinal).FirstOrDefault();
        }
    }

    internal static class OtherSources
    {
        public static Session Entry(string provider,string id,string title,string state,long changed){
            string tag=id.Substring(Math.Max(0,id.Length-4)).ToUpperInvariant();
            title=new string((title??"").Where(c=>!char.IsControl(c) && char.GetUnicodeCategory(c)!=UnicodeCategory.Format).Take(100).ToArray()).Trim();
            return new Session{ Key=provider+"/"+id, Provider=provider, Project=provider,Tag=tag, State=state,Changed=changed,
                Title=title.Length>0?title:provider+" #"+tag };
        }
        public static string CodexState(string state){
            switch(state){
                case "inProgress":case "in_progress":return "busy";
                case "completed":return "idle";
                case "failed":case "interrupted":case "cancelled":case "canceled":return "stopped";
                case "waitingForApproval":case "waitingForUserInput":case "waiting_for_approval":case "waiting_for_user_input":return "waiting";
                default:return "unknown";
            }
        }
        public static List<Session> Codex(string root,long now){
            string history=LocalDb.Latest(root,"thread_history"), state=LocalDb.Latest(root,"state");
            if(history==null || state==null)throw new FileNotFoundException();
            long since=now/1000-86400;
            var pathField=LocalDb.Query(state,"PRAGMA table_info(threads)").Any(r=>r[1]=="rollout_path")?"rollout_path":"NULL";
            var metadata=LocalDb.Query(state,"SELECT id,substr(name,1,100),updated_at,"+pathField+" FROM threads WHERE archived=0 AND source NOT IN ('exec','unknown','subagent') AND source NOT LIKE '{%' AND updated_at>="+since+" ORDER BY updated_at DESC LIMIT 128").ToDictionary(r=>r[0]);
            // Limit threads after picking the latest turn so one chat cannot crowd out its peers.
            var turns=LocalDb.Query(history,"SELECT thread_id,status,started_at,completed_at,rollout_ordinal FROM ("+
                "SELECT thread_id,status,started_at,completed_at,rollout_ordinal,row_number() OVER (PARTITION BY thread_id ORDER BY started_at DESC,rollout_ordinal DESC) AS position "+
                "FROM thread_turns WHERE started_at>="+since+" OR completed_at>="+since+") WHERE position=1 ORDER BY started_at DESC LIMIT 512");
            var list=new List<Session>();
            foreach(var t in turns){
                string[] meta;
                if(!metadata.TryGetValue(t[0],out meta))continue;
                metadata.Remove(t[0]);
                long started,ended,updated;
                if(!long.TryParse(t[2],out started) || !long.TryParse(meta[2],out updated))continue;
                long.TryParse(t[3],out ended);
                if(started<=0 || started>now/1000+300 || ended<0 || ended>now/1000+300 || updated>now/1000+300)continue;
                string status=CodexState(t[1]);
                if(!Recent(status,now,Math.Max(started,ended)*1000,updated*1000))continue;
                long activity=Math.Max(started,ended)*1000;
                if(status=="busy" || status=="idle"){
                    long question=QuestionTime(root,meta[3],t[0],started*1000,now);
                    if(question>0){status="waiting";activity=question;}
                }
                var item=Entry("Codex",t[0],meta[1],status,activity);
                item.TurnStart=started;
                item.ConfirmedEnd=long.TryParse(t[4],out item.TurnOrdinal) && status=="idle" && ended>=started;
                list.Add(item);
            }
            return list;
        }
        // Desktop can leave the SQLite turn inProgress, or finish it with an
        // asynchronous question still on screen. Only project event metadata.
        [DataContract] sealed class Record {
            [DataMember(Name="timestamp")] public string Time {get;set;}
            [DataMember(Name="type")] public string Kind {get;set;}
            [DataMember(Name="payload")] public Payload Body {get;set;}
        }
        [DataContract] sealed class Payload {
            [DataMember(Name="type")] public string Kind {get;set;}
            [DataMember(Name="role")] public string Role {get;set;}
            [DataMember(Name="name")] public string Name {get;set;}
            [DataMember(Name="call_id")] public string Id {get;set;}
        }
        internal static long QuestionTime(string root,string path,string thread,long started,long now){
            try{
                Guid id;
                if(!Guid.TryParseExact(thread,"D",out id) || string.IsNullOrEmpty(path))return 0;
                if(path.StartsWith(@"\\?\",StringComparison.Ordinal))path=path.Substring(4);
                if(!LocalFiles.Allowed(path))return 0;
                path=Path.GetFullPath(path);
                string folder=Path.GetFullPath(Path.Combine(root,"sessions"))+Path.DirectorySeparatorChar;
                if(!path.StartsWith(folder,StringComparison.OrdinalIgnoreCase) ||
                    !Path.GetFileName(path).StartsWith("rollout-",StringComparison.Ordinal) ||
                    !path.EndsWith("-"+thread+".jsonl",StringComparison.OrdinalIgnoreCase))return 0;
                var bytes=LocalFiles.Read(path,131073,true);
                var serializer=new DataContractJsonSerializer(typeof(Record));
                int begin=bytes.Length==131073?Array.IndexOf(bytes,(byte)10)+1:0;
                if(bytes.Length==131073 && begin==0)return 0;
                long pending=0;
                string synchronous=null;
                for(int end=begin;end<bytes.Length;end++){
                    if(bytes[end]!=10)continue;
                    int offset=begin,length=end-begin;
                    begin=end+1;
                    if(length<20 || length>32768)continue;
                    var head=Encoding.ASCII.GetString(bytes,offset,Math.Min(256,length));
                    if(!head.Contains("\"function_call\"") && !head.Contains("\"function_call_output\"") &&
                       !head.Contains("\"user\"") && !head.Contains("\"task_started\"") && !head.Contains("\"turn_aborted\""))continue;
                    Record record;
                    using(var line=new MemoryStream(bytes,offset,length,false)){
                        try{record=(Record)serializer.ReadObject(line);}
                        catch(SerializationException){continue;}
                    }
                    DateTimeOffset stamp;
                    if(record==null || record.Body==null || !DateTimeOffset.TryParse(record.Time,CultureInfo.InvariantCulture,
                        DateTimeStyles.AssumeUniversal,out stamp))continue;
                    long time=stamp.ToUnixTimeMilliseconds();
                    if(time<started || time>now+300000)continue;
                    var body=record.Body;
                    if(record.Kind=="event_msg" && (body.Kind=="task_started" || body.Kind=="turn_aborted")){
                        pending=0;synchronous=null;
                    }
                    if(record.Kind!="response_item")continue;
                    if(body.Kind=="message" && body.Role=="user"){pending=0;synchronous=null;}
                    if(body.Kind=="function_call" && (body.Name=="request_user_input_async" || body.Name=="request_user_input")){
                        pending=time;
                        synchronous=body.Name=="request_user_input"?body.Id:null;
                    }
                    // The async call immediately returns an acknowledgment, not a reply.
                    if(body.Kind=="function_call_output" && synchronous!=null && body.Id==synchronous)pending=0;
                }
                return pending;
            }catch(IOException){}catch(UnauthorizedAccessException){}catch(ArgumentException){}
             catch(NotSupportedException){}catch(System.Xml.XmlException){}catch(System.Security.SecurityException){}
            return 0;
        }
        internal static bool Recent(string status,long now,long changed,long lastUsed) {
            if(changed<=0 || changed>now+300000 || lastUsed>now+300000)return false;
            if(status=="busy" || status=="waiting")return now-Math.Max(changed,lastUsed)<86400000;
            return now-changed<1800000;
        }
        public static string GravityState(string value,string killed){
            if(killed=="1")return "stopped";
            switch(value){
                case "CASCADE_RUN_STATUS_IDLE":case "CASCADE_RUN_STATUS_DONE":return "idle";
                case "CASCADE_RUN_STATUS_RUNNING":return "busy";
                case "CASCADE_RUN_STATUS_WAITING_FOR_USER":return "waiting";
                case "CASCADE_RUN_STATUS_CANCELLED":case "CASCADE_RUN_STATUS_ERROR":return "stopped";
                default:return "unknown";
            }
        }
        public static List<Session> Antigravity(string root,long now){
            LocalFiles.Require(root);
            var list=new Dictionary<string,Session>();
            bool found=false,damaged=false;
            foreach(string variant in new[]{"antigravity","antigravity-cli","antigravity-ide"}){
                string path=Path.Combine(root,variant,"conversation_summaries.db");
                if(!LocalFiles.Allowed(path)){damaged=true;continue;}
                if(!File.Exists(path))continue;
                List<string[]> rows;
                try{rows=LocalDb.Query(path,"SELECT conversation_id,substr(title,1,100),status,last_modified_time,killed FROM conversation_summaries WHERE coalesce(parent_conversation_id,'')='' ORDER BY last_modified_time DESC LIMIT 128");}
                catch(Exception ex){if(!RecordError(ex))throw;damaged=true;continue;}
                found=true;
                foreach(var r in rows){
                    if(string.IsNullOrWhiteSpace(r[0]))continue;
                    DateTimeOffset timestamp;
                    if(!DateTimeOffset.TryParse(r[3],CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out timestamp))continue;
                    string kind=GravityState(r[2],r[4]);
                    long changed=timestamp.ToUnixTimeMilliseconds();
                    if(Recent(kind,now,changed,changed) && (!list.ContainsKey(r[0]) || list[r[0]].Changed<changed))
                        list[r[0]]=Entry("Antigravity",r[0],r[1],kind,changed);
                }
            }
            if(!found && damaged)throw new IOException("Session database unavailable.");
            if(!found)throw new FileNotFoundException();
            return list.Values.ToList();
        }

        // Opt-in Gemini CLI. The typed projection discards all message and tool bodies.
        [DataContract] internal class Event {
            [DataMember(Name="type")] public string Kind {get;set;}
            [DataMember(Name="toolCalls")] public Tool[] Calls {get;set;}
            [DataMember(Name="messages")] public Event[] Messages {get;set;}
        }
        [DataContract] internal class Tool {[DataMember(Name="status")] public string State {get;set;}}
        static string GeminiStatus(Event e) {
            if(e==null)return "unknown";
            if(e.Messages!=null)return e.Messages.Reverse().Select(GeminiStatus).FirstOrDefault(s=>s!=null);
            if(e.Kind=="user")return "busy";
            if(e.Kind=="error")return "stopped";
            if(e.Kind!="gemini")return e.Kind==null || e.Kind=="info" || e.Kind=="warning"?null:"unknown";
            if(e.Calls==null || e.Calls.Length==0)return "idle";
            if(e.Calls.Any(t=>t==null))return "unknown";
            if(e.Calls.Any(t=>t.State=="awaiting_approval" || t.State=="awaitingApproval" || t.State=="awaiting_approval_confirmation"))return "waiting";
            if(e.Calls.Any(t=>t.State=="cancelled" || t.State=="canceled"))return "stopped";
            return "busy";
        }

        static Event ParseEvent(byte[] data){
            var limits=new System.Xml.XmlDictionaryReaderQuotas{
                MaxDepth=32,MaxArrayLength=32768,MaxStringContentLength=4000000
            };
            using(var reader=JsonReaderWriterFactory.CreateJsonReader(data,limits)){
                var e=(Event)new DataContractJsonSerializer(typeof(Event)).ReadObject(reader);
                if(e==null || reader.Read())throw new InvalidDataException();
                return e;
            }
        }
        public static string GeminiFile(string path){
            if(path.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
                var bytes=LocalFiles.Read(path,4000000);
                return GeminiStatus(ParseEvent(bytes))??"unknown";
            }
            // One extra byte tells us if the tail starts at a line boundary. Never
            // interpret a truncated last event as the previous turn's final reply.
            var tail=LocalFiles.Read(path,65537,true);
            int start=0;
            if(tail.Length==65537){
                start=Array.IndexOf(tail,(byte)10)+1;
                if(start<=0)return "unknown";
            }
            var lines=new UTF8Encoding(false,true).GetString(tail,start,tail.Length-start).TrimStart('\uFEFF').Split('\n');
            foreach(var line in lines.Reverse().Where(x=>!string.IsNullOrWhiteSpace(x)).Take(50)){
                string kind=GeminiStatus(ParseEvent(Encoding.UTF8.GetBytes(line)));
                if(kind!=null)return kind;
            }
            return "unknown";
        }
        static bool RecordError(Exception ex){
            return ex is IOException || ex is UnauthorizedAccessException || ex is SerializationException ||
                ex is InvalidDataException || ex is System.Xml.XmlException || ex is ArgumentException ||
                ex is FormatException || ex is OverflowException || ex is InvalidOperationException;
        }
        public static List<Session> Gemini(string root,long now){
            var folder=Path.Combine(root,"tmp");
            LocalFiles.Require(folder);
            if(!Directory.Exists(folder))throw new FileNotFoundException();
            var list=new Dictionary<string,Session>(StringComparer.OrdinalIgnoreCase);
            foreach(var d in Directory.EnumerateDirectories(folder).Take(256)){
                var chats=Path.Combine(d,"chats");
                if(!LocalFiles.Allowed(chats) || !Directory.Exists(chats))continue;
                try{
                    foreach(var f in new DirectoryInfo(chats).EnumerateFiles("session-*.json*")
                        .Where(f=>(f.Attributes&FileAttributes.ReparsePoint)==0 && (f.Extension==".jsonl" || f.Extension==".json"))
                        .Take(4096).OrderByDescending(f=>f.LastWriteTimeUtc).Take(32)){
                        long changed=new DateTimeOffset(f.LastWriteTimeUtc).ToUnixTimeMilliseconds();
                        if(!Recent("busy",now,changed,changed))continue;
                        string id=Path.GetFileName(d)+"/"+Path.GetFileNameWithoutExtension(f.Name);
                        if(list.ContainsKey(id))continue;
                        string state;
                        try{state=GeminiFile(f.FullName);}
                        catch(Exception ex){if(!RecordError(ex))throw;state="unknown";}
                        if(Recent(state,now,changed,changed))list[id]=Entry("Gemini",id,"",state,changed);
                        if(list.Count>=128)return list.Values.ToList();
                    }
                }catch(Exception ex){if(!RecordError(ex))throw;}
            }
            return list.Values.ToList();
        }
    }

    internal sealed class Inputs
    {
        public static readonly string[] Names={"Claude","Codex","Gemini","Antigravity"};
        public static readonly string[] Labels={"Claude Code","Codex","Gemini CLI","Antigravity"};
        public readonly Dictionary<string,string> Status=new Dictionary<string,string>();
        private readonly string home=Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public List<Session> Read(string[] enabled,string claudeFolder) {
            var list=new List<Session>();
            var now=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            foreach(string name in Names){
                if(!enabled.Contains(name)){Status[name]="Off";continue;}
                try{
                    List<Session> found;
                    switch(name){
                        case "Claude":
                            var path=string.IsNullOrEmpty(claudeFolder)?SessionReader.DefaultFolder():Path.Combine(claudeFolder,"sessions");
                            LocalFiles.Require(path);
                            if(!Directory.Exists(path))throw new FileNotFoundException();
                            found=new SessionReader(path,SessionReader.IsLive,Jobs.Look).Read();
                            break;
                        case "Codex": found=OtherSources.Codex(Environment.GetEnvironmentVariable("CODEX_HOME")??Path.Combine(home,".codex"),now);break;
                        case "Gemini":found=OtherSources.Gemini(Path.Combine(home,".gemini"),now);break;
                        default:found=OtherSources.Antigravity(Path.Combine(home,".gemini"),now);break;
                    }
                    list.AddRange(found);
                    Status[name]=found.Count+(name=="Claude"?" local":name=="Gemini"?" estimated":" recent")+
                        (found.Any(s=>s.State=="unknown")?" · unknown":"");
                }catch(FileNotFoundException){ Status[name]="No local data"; }
                 catch(InvalidDataException){ Status[name]="Unsupported format"; }
                 catch(UnauthorizedAccessException){ Status[name]="Local access required"; }
                 catch(Exception){ Status[name]="Unavailable"; }
            }
            return list;
        }
    }
}
