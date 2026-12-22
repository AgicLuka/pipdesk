using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace PipDesk
{
    // Commands a Claude session still runs after its turn has ended. Claude marks that session
    // idle, but a test run in the background is not a finished job. Reads process names, parents
    // and start times only, never command lines.
    internal static class Jobs
    {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct Entry
        {
            public uint Size,Usage,Id;
            public IntPtr Heap;
            public uint Module,Threads,Parent;
            public int Priority;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr,SizeConst=260)] public string Name;
        }
        [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateToolhelp32Snapshot(uint flags,uint pid);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,EntryPoint="Process32FirstW")] static extern bool First(IntPtr snapshot,ref Entry entry);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,EntryPoint="Process32NextW")] static extern bool Next(IntPtr snapshot,ref Entry entry);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        // Claude runs every command through a shell. Its other helpers are not work.
        static readonly string[] Shells={"bash.exe","sh.exe","cmd.exe","powershell.exe","pwsh.exe"};
        const long Second=10000000;
        // A helper started together with the session is not a command. A command older than an
        // hour is a server somebody left running, and must not hold back finishes forever.
        const long Startup=5*Second, Longest=3600*Second;

        // Process creation times are FILETIME values.
        public static bool Counts(long command,long session,long now){
            return command>0 && session>0 && command>session+Startup && now-command<Longest;
        }

        // Direct shell children by parent process ID, from one look at the process list.
        public static ILookup<int,int> Running(){
            var found=new List<KeyValuePair<int,int>>();
            IntPtr snapshot=CreateToolhelp32Snapshot(2,0);
            if(snapshot!=new IntPtr(-1)){
                try{
                    var e=new Entry{Size=(uint)Marshal.SizeOf(typeof(Entry))};
                    for(bool more=First(snapshot,ref e);more;more=Next(snapshot,ref e))
                        if(Shells.Contains(e.Name,StringComparer.OrdinalIgnoreCase))found.Add(new KeyValuePair<int,int>((int)e.Parent,(int)e.Id));
                }finally{CloseHandle(snapshot);}
            }
            return found.ToLookup(p=>p.Key,p=>p.Value);
        }

        public static Func<int,bool> Look(){
            var shells=Running();
            long now=DateTime.UtcNow.ToFileTimeUtc();
            return pid=>shells.Contains(pid) && shells[pid].Any(c=>Counts(SessionReader.Started(c),SessionReader.Started(pid),now));
        }
    }
}
