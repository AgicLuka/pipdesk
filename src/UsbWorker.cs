using System;
using System.Diagnostics;
using System.Drawing;
using System.Threading;

namespace PipDesk
{
    // At most one frame being sent and one waiting. Never build a backlog of old alerts.
    internal sealed class UsbWorker : IDisposable
    {
        private readonly object sync=new object();
        private readonly Thread worker;
        private readonly Stopwatch time=Stopwatch.StartNew();
        private Bitmap pending;
        private volatile int generation;
        private Guid[] next=new Guid[0],shown=new Guid[0];
        public Guid[] Shown {get{lock(sync)return (Guid[])shown.Clone();}}
        private int rotation,brightness;
        private volatile bool closing;
        private volatile bool park;
        private bool asleep,redraw;
        private volatile string status="Finding display";
        public string Status { get { return status; } }

        public UsbWorker()
        {
            worker=new Thread(Run){ IsBackground=true, Name="PipDesk USB" };
            worker.Start();
        }

        public void Submit(Bitmap frame,int angle,int level,Guid[] notices=null)
        {
            lock (sync) {
                if (closing || asleep) return;
                if (pending!=null) pending.Dispose();
                pending=(Bitmap)frame.Clone();
                next=notices??new Guid[0];
                rotation=angle;
                brightness=level;
                Monitor.Pulse(sync);
            }
        }

        // Drop queued pixels immediately and abort old transfers between complete rectangles.
        public void Protect(){
            lock(sync){
                generation++;
                shown=new Guid[0];
                Discard();
            }
        }

        public void Redraw(){
            lock(sync){redraw=true;Discard();}
        }
        void Discard(){
            if(pending!=null){pending.Dispose();pending=null;}
        }
        // Windows grants a short interval before suspension. Never block its broadcast indefinitely.
        public bool Suspend(){
            lock(sync){
                if(closing || asleep)return !park;
                asleep=true;park=true;Protect();
                Monitor.PulseAll(sync);
                long limit=time.ElapsedMilliseconds+1350;
                while(park && !closing){
                    int left=(int)(limit-time.ElapsedMilliseconds);
                    if(left<=0)break;
                    Monitor.Wait(sync,left);
                }
                return !park;
            }
        }
        public void Resume(){
            lock(sync){
                asleep=false;redraw=true;
                Monitor.PulseAll(sync);
            }
        }
        private void Run()
        {
            using (var display=new Display()) {
                while (true) {
                    int angle,level,version;
                    Guid[] notices;
                    bool refresh;
                    Bitmap frame;
                    lock (sync) {
                        while (!closing && !park && pending==null) Monitor.Wait(sync);
                        if (closing) break;
                        frame=park?null:pending;
                        if(frame!=null)pending=null;
                        version=generation;
                        notices=next;
                        angle=rotation;
                        level=brightness;
                        refresh=redraw;
                        if(frame!=null)redraw=false;
                    }
                    if(frame==null){
                        display.TurnOff();
                        display.Dispose();
                        status="Display asleep";
                        lock(sync){park=false;Monitor.PulseAll(sync);}
                        continue;
                    }
                    using (frame) {
                        if(version!=generation)continue;
                        if(refresh)display.Redraw();
                        display.Update(frame,angle,level,time.ElapsedMilliseconds,()=>park || closing || version!=generation);
                        lock(sync){
                            shown=display.Connected && version==generation?notices:new Guid[0];
                        }
                        status=display.Status;
                    }
                }
                display.TurnOff();
            }
        }

        public void Dispose()
        {
            lock (sync) {
                closing=true;
                Discard();
                Monitor.PulseAll(sync);
            }
            worker.Join(5000);
        }
    }
}
