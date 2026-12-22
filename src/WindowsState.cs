using System;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace PipDesk
{
    // One instance per dashboard HWND. Lock is a presentation choice. Suspend wins over lock.
    internal sealed class WindowsState : IDisposable
    {
        const int WmSession=0x2B1,WmPower=0x218,WmDestroy=2,WmEndSession=0x16;
        const int Lock=7,Unlock=8,Suspend=4,Resume=7,ResumeAutomatic=18,ResumeCritical=6;
        [DllImport("kernel32.dll")]static extern uint WTSGetActiveConsoleSessionId();
        [DllImport("wtsapi32.dll")]static extern bool WTSRegisterSessionNotification(IntPtr window,int flags);
        [DllImport("wtsapi32.dll")]static extern bool WTSUnRegisterSessionNotification(IntPtr window);
        [DllImport("wtsapi32.dll")]static extern bool WTSQuerySessionInformationW(IntPtr server,int session,int info,out IntPtr data,out int bytes);
        [DllImport("wtsapi32.dll")]static extern void WTSFreeMemory(IntPtr data);

        HwndSource source;
        bool detached;
        readonly Func<bool?> query;
        IntPtr handle;
        readonly Action<bool> power;
        readonly Action<bool> session;
        public bool Registered {get;private set;}
        public bool Locked {get;private set;}
        public bool Sleeping {get;private set;}

        public WindowsState(Action<bool> onPower,Action<bool> onLock,Func<bool?> probe=null){power=onPower;session=onLock;query=probe??IsLocked;}
        public void Attach(HwndSource window){
            if(source!=null)throw new InvalidOperationException("Already attached");
            source=window;
            handle=source.Handle;
            source.AddHook(Watch);
            Registered=WTSRegisterSessionNotification(handle,0);
            SyncLock();
        }

        // WTSSessionInfoEx for this Windows session only. The level-one union is
        // eight-byte aligned. Read its flags, never retain the identity fields.
        internal static bool? IsLocked(){
            IntPtr data;int bytes;
            if(!WTSQuerySessionInformationW(IntPtr.Zero,-1,25,out data,out bytes))return null;
            try{
                if(data==IntPtr.Zero || bytes<20 || Marshal.ReadInt32(data)!=1)return null;
                uint console=WTSGetActiveConsoleSessionId();
                if(console==uint.MaxValue || console!=(uint)Marshal.ReadInt32(data,8))return true;
                if(Marshal.ReadInt32(data,12)!=0)return true; // WTSActive only
                int flags=Marshal.ReadInt32(data,16);
                return flags==0?true:flags==1?false:(bool?)null;
            }finally{WTSFreeMemory(data);}
        }
        public void SyncLock(){
            SetLocked(detached || (query()??true));
        }
        void SetLocked(bool locked){
            if(Locked==locked)return;
            Locked=locked;session(locked);
        }
        internal void Notify(int message,int code){
            if(message==WmSession){
                if(code==2 || code==4 || code==6){detached=true;SetLocked(true);}
                else if(code==Lock)SetLocked(true);
                else if(code==1 || code==3 || code==5 || code==Unlock){detached=false;SyncLock();}
            }
            // Windows is shutting down and will end this process. Without power management of its
            // own, the screen would keep showing the last picture until PipDesk runs again.
            if(message==WmEndSession && code!=0 && !Sleeping){
                Sleeping=true;
                power(true);
            }
            if(message!=WmPower)return;
            if(code==Suspend && !Sleeping){
                Sleeping=true;
                power(true);
            }else if((code==Resume || code==ResumeAutomatic || code==ResumeCritical) && Sleeping){
                SyncLock();
                Sleeping=false;
                power(false);
            }
        }
        IntPtr Watch(IntPtr hwnd,int message,IntPtr wp,IntPtr lp,ref bool handled){
            if(message==WmDestroy)Unregister();
            if(message==WmSession || message==WmPower || message==WmEndSession)Notify(message,unchecked((int)wp.ToInt64()));
            return IntPtr.Zero;
        }
        void Unregister(){
            if(Registered)WTSUnRegisterSessionNotification(handle);
            Registered=false;
        }
        public void Dispose(){
            Unregister();
            if(source!=null && !source.IsDisposed)source.RemoveHook(Watch);
            source=null;handle=IntPtr.Zero;
        }
    }
}
