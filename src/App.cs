using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Interop;
using System.Windows.Threading;
using Forms=System.Windows.Forms;
using Wpf=System.Windows;

[assembly: System.Reflection.AssemblyTitle("PipDesk Lite")]
[assembly: System.Reflection.AssemblyDescription("Portable, multi-session companion for USB35INCHIPSV2")]
[assembly: System.Reflection.AssemblyVersion("2.7.1.0")]
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace PipDesk
{
    internal static class Program
    {
        [STAThread]
        public static void Main(string[] args){
            bool first;
            using(var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\PipDesk.Show.19011",out first)){
                if(!first){show.Set();return;}
                Forms.Application.EnableVisualStyles();
                var app=new Wpf.Application{ShutdownMode=Wpf.ShutdownMode.OnExplicitShutdown};
                using(var session=new Companion(show)){
                    session.Start(args.Contains("--tray"));
                    app.Run();
                }
            }
        }
    }

    internal sealed class Companion : IDisposable
    {
        [DllImport("user32.dll")]private static extern bool UnregisterHotKey(IntPtr window,int id);
        readonly EventWaitHandle show;
        readonly Forms.NotifyIcon tray=new Forms.NotifyIcon();
        readonly Forms.ContextMenuStrip menu=new Forms.ContextMenuStrip();
        [DllImport("user32.dll")]private static extern bool DestroyIcon(IntPtr icon);
        readonly Icon icon=TrayIcon();
        // Drawn at the tray's own size. The icon Windows extracts from the program is 32 px and gets scaled down.
        static Icon TrayIcon(){
            using(var image=Landscape.Icon(Forms.SystemInformation.SmallIconSize.Width))return Icon.FromHandle(image.GetHicon());
        }
        readonly Board board=new Board();
        readonly Board overlayBoard=new Board();
        readonly Weather weather=new Weather();
        readonly Preferences prefs;
        readonly Dashboard screen;
        readonly Stopwatch time=Stopwatch.StartNew();
        readonly UsbWorker usb=new UsbWorker();
        readonly DispatcherTimer timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(125)};
        readonly WindowsState windows;
        long lockedAt,checkLock;
        readonly SessionPoller poller=new SessionPoller(null,new ClearedTurns(ClearedTurns.LocalPath));
        Tracker tracker {get{return poller.Tracker;}}
        readonly Nudge nudge=new Nudge();
        Nudge trial;
        Guid[] previewNotices=new Guid[0];
        readonly Forms.ToolStripMenuItem sessionsMenu=new Forms.ToolStripMenuItem("Sessions");
        readonly Forms.ToolStripMenuItem clearPanel=new Forms.ToolStripMenuItem("Clear shown on USB");
        Guid[] trayNotices=new Guid[0];
        string policy;
        long saveAt,testUntil;
        bool dirty,closing,canSave;
        HwndSource source;
        IntPtr handle;
        Task weatherUpdate;
        public Companion(EventWaitHandle signal){
            show=signal;
            windows=new WindowsState(Power,LockChanged);
            string warning;
            prefs=Preferences.LoadProfile(out warning);
            canSave=warning==null;
            dirty=canSave && prefs.NeedsUpgrade;
            screen=new Dashboard(prefs,weather);
            if(warning!=null)screen.Notice(warning);
            if(prefs.PortableWarning)screen.Notice("Old or invalid portable file ignored. Move it to a private folder before sharing.");
            screen.Quit=Exit;
            screen.Redraw=()=>{usb.Redraw();Tick(this,EventArgs.Empty);};
            screen.Changed=Changed;
            screen.Clear=()=>{if(!screen.Demo)Acknowledge(previewNotices);};
            screen.TestSample=()=>{trial=null;testUntil=testUntil>time.ElapsedMilliseconds?0:time.ElapsedMilliseconds+15000;};
            screen.View.Closing+=(s,e)=>{if(!closing){e.Cancel=true;screen.View.Hide();}};
            screen.View.IsVisibleChanged+=(s,e)=>{
                if(!screen.View.IsVisible){testUntil=0;screen.EndDemo();screen.Protect();previewNotices=new Guid[0];}
            };
            timer.Tick+=Tick;
        }
        public void Start(bool hidden){
            handle=new WindowInteropHelper(screen.View).EnsureHandle();
            source=HwndSource.FromHwnd(handle);
            windows.Attach(source);
            menu.Items.Add("Open dashboard",null,(s,e)=>screen.Show());
            menu.Items.Add(sessionsMenu);
            menu.Items.Add(clearPanel);
            clearPanel.Click+=(s,e)=>Acknowledge(trayNotices);
            menu.Opening+=(s,e)=>{
                if(windows.Locked || windows.Sleeping){e.Cancel=true;return;}
                trayNotices=usb.Shown;
                clearPanel.Enabled=trayNotices.Length!=0 && !screen.Demo;
                SessionMenu(sessionsMenu.DropDownItems,Rows.Recent(tracker.Items,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()),prefs,screen.Demo,Acknowledge);
            };
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Quit PipDesk",null,(s,e)=>Exit());
            tray.Icon=icon;tray.ContextMenuStrip=menu;
            tray.MouseClick+=(s,e)=>{if(e.Button==Forms.MouseButtons.Left && !windows.Locked)screen.Show();};
            tray.Visible=true;
            if(!hidden && !windows.Locked)screen.Show();
            Tick(this,EventArgs.Empty);
            timer.Start();
        }
        void Acknowledge(Guid[] notices){
            if(windows.Locked || windows.Sleeping || screen.Demo || notices.Length==0)return;
            tracker.Acknowledge(notices);
            Tick(this,EventArgs.Empty);
        }
        // Snapshot when opened so a moving list cannot redirect a click to a different turn.
        static void ClearMenu(Forms.ToolStripItemCollection items){
            while(items.Count>0){
                var item=items[0];
                items.RemoveAt(0);
                item.Dispose();
            }
        }
        internal static void SessionMenu(Forms.ToolStripItemCollection menuItems,List<Session> items,
            Preferences prefs,bool demo,Action<Guid[]> acknowledge){
            ClearMenu(menuItems);
            if(items==null || items.Count==0){menuItems.Add("No sessions detected").Enabled=false;return;}
            var page=menuItems;
            for(int i=0;i<items.Count;i++){
                if(items.Count>15 && i%15==0){
                    var section=new Forms.ToolStripMenuItem((i+1)+" – "+Math.Min(items.Count,i+15));
                    menuItems.Add(section);
                    page=section.DropDownItems;
                }
                var item=items[i];
                string label=item.Provider+"  #"+Rows.Code(item)+"   "+Board.Name(item.State);
                if(!prefs.MaskPanel && !prefs.HideTitles)
                    label+="   "+item.Title.Substring(0,Math.Min(40,item.Title.Length)).Replace("&","&&");
                var entry=new Forms.ToolStripMenuItem(label);
                Guid turn=item.Notice;
                if(turn!=Guid.Empty && !demo){
                    entry.Text+="   · Clear";
                    entry.Click+=(s,e)=>acknowledge(new[]{turn});
                }
                page.Add(entry);
            }
        }
        void Protect(){
            usb.Protect();
            board.ForgetNames();overlayBoard.ForgetNames();
            screen.Protect();
            previewNotices=trayNotices=new Guid[0];
            menu.Close();
            ClearMenu(sessionsMenu.DropDownItems);
        }
        void LockChanged(bool locked){
            if(closing)return;
            testUntil=0;
            Protect();
            checkLock=time.ElapsedMilliseconds+1500;
            if(locked){
                lockedAt=time.ElapsedMilliseconds;
                screen.EndDemo();
                if(!windows.Sleeping && source!=null)screen.View.Dispatcher.BeginInvoke(
                    DispatcherPriority.Send,new Action(()=>Tick(this,EventArgs.Empty)));
            }
        }
        void Power(bool suspend){
            if(closing)return;
            if(suspend){
                testUntil=0;
                Protect();
                screen.EndDemo();
                poller.Suspend();
                usb.Suspend();
            }else{
                usb.Resume();
                checkLock=0;
            }
        }
        void Changed(){
            dirty=true;saveAt=time.ElapsedMilliseconds+375;
            if(!screen.Demo)testUntil=0;
            if(!closing)Tick(this,EventArgs.Empty);
        }
        void Save(){
            if(!dirty || !canSave)return;
            dirty=false;
            if(!prefs.SaveProfile())screen.Notice("Could not save all settings. Check the local and portable folders.");
        }
        void Poll(long now){
            if(poller.Configure(prefs.Sources,prefs.Folder))Protect();
            int finished=poller.Poll(now);
            nudge.Raise(poller.Raised,now);
            if(!prefs.Chime)return;
            // One sound per tick. A question outranks a finish. Windows gives Exclamation and
            // Asterisk the same file by default, so a question uses Hand to sound different.
            if(poller.Requests>0)SystemSounds.Hand.Play();
            else if(finished>0)SystemSounds.Asterisk.Play();
        }
        // Sample sessions for the dashboard preview and the USB test. Ranked like the tracker's output.
        internal static List<Session> Samples(string[] enabled,long wall){
            var rows=new List<Session>();
            if(enabled.Length==0)return rows;
            string[] titles={"Checkout flow","Schema review","Mobile tests","Landing page","Release notes","Search tuning"};
            string[] states={"done","waiting","busy","busy","idle","idle"};
            long[] ago={40000,180000,720000,65000,7200000,90000000};
            for(int i=0;i<titles.Length;i++){
                var provider=enabled[i%enabled.Length];
                var s=OtherSources.Entry(provider,"demo-"+new[]{"4A21","82F6","B709","7CA1","3E52","D90C"}[i],titles[i],states[i],wall-ago[i]);
                s.Highlight=i==0;s.Age=60000;rows.Add(s);
            }
            return rows;
        }
        // Grid examples match the design preview and use only enabled tools.
        internal static List<Session> GridSamples(string[] enabled,long wall,bool longer=false){
            var rows=new List<Session>();
            if(enabled.Length==0)return rows;
            string[] names=longer?new[]{
                "Prevent duplicate charges when Stripe retries a failed payment after a network timeout",
                "Fix expired access tokens when multiple browser tabs refresh the same session at once",
                "Migrate historical order records from SQL Server to PostgreSQL without downtime",
                "Find the slowest database queries in the monthly revenue report for all active stores",
                "Prevent duplicate RabbitMQ deliveries when the background order sync worker restarts",
                "Investigate intermittent Redis cache invalidation failures in the integration test suite"
            }:new[]{
                "Fix duplicate charges when Stripe retries a failed payment",
                "Fix token refresh after signing in on another device",
                "Migrate order history from SQL Server to PostgreSQL",
                "Find slow queries in the monthly revenue report",
                "Prevent duplicate RabbitMQ messages when syncing orders",
                "Investigate intermittent Redis cache failures in integration tests"
            };
            string[] states={"busy","waiting","done","idle","busy","stopped"};
            string[] preferred={"Claude","Codex","Antigravity","Gemini","Claude","Codex"};
            int[] minutes={12,2,1,34,6,3};
            for(int i=0;i<names.Length;i++){
                string name=enabled.Contains(preferred[i])?preferred[i]:enabled[i%enabled.Length];
                var s=OtherSources.Entry(name,"example-"+i,names[i],states[i],wall-minutes[i]*60000);
                s.Age=minutes[i]*60000;
                rows.Add(s);
            }
            return rows;
        }

        internal static Row[] Listed(IList<Session> items,Layout layout,long wall,long now){
            // Focus never gives an idle session a row.
            if(layout.IsFocus)items=Focus.Pick(items,wall);
            return Rows.Live(items,layout.VisibleCount,wall,now,layout.IsFocus);
        }
        // An alert replaces the list with the one session it is about.
        static Row[] Spotlight(Session s,Row[] rows,long wall){
            return s==null?rows:new[]{rows.FirstOrDefault(r=>r.Source!=null && r.Source.Key==s.Key)??Rows.FromSession(s,wall)};
        }
        Bitmap Draw(Board renderer,Row[] rows,DateTime local,long now,int more=0,bool card=false){
            return renderer.Scene(rows,prefs.Rotation,prefs.Layout,local,now,weather.Reading,
                windows.Locked?(long?)Math.Max(0,now-lockedAt):null,prefs.MaskPanel,more,card);
        }
        internal static void SampleMark(Bitmap frame,Layout layout){
            using(var g=Graphics.FromImage(frame))
            using(var f=new Font("Segoe UI",11,FontStyle.Bold,GraphicsUnit.Pixel)){
                if(layout.IsGrid){
                    // Mark the small art area so the state, time and title remain readable.
                    int top=layout.Widgets.Any(w=>w.Enabled)?24:0;
                    var cell=SixGrid.Cell(SixGrid.Count-1,frame.Width,frame.Height,top);
                    int y=layout.Theme.Scene==SixGrid.Signal?cell.Bottom-25:cell.Top+3;
                    g.FillRectangle(Brushes.Black,cell.Right-50,y,48,21);
                    g.DrawString("SAMPLE",f,Brushes.White,cell.Right-49,y+3);
                    return;
                }
                g.FillRectangle(Brushes.Black,frame.Width-62,frame.Height-18,62,18);
                g.DrawString("SAMPLE",f,Brushes.White,frame.Width-56,frame.Height-17);
            }
        }
        void Tick(object sender,EventArgs args){
            if(closing || windows.Sleeping)return;
            long now=time.ElapsedMilliseconds;
            if(now>=checkLock){
                windows.SyncLock();
                checkLock=now+(windows.Registered?2000:1000);
            }
            var local=DateTime.Now;
            long wall=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            if(show.WaitOne(0) && !windows.Locked)screen.Show();
            if(dirty && now>=saveAt)Save();
            Poll(now);
            string currentPolicy=prefs.MaskPanel+"|"+prefs.HideTitles;
            if(currentPolicy!=policy){Protect();policy=currentPolicy;}
            if(weatherUpdate==null || weatherUpdate.IsCompleted)
                weatherUpdate=weather.Tick(prefs.Layout.Find("Weather").Enabled,prefs.City,now);
            bool sample=!windows.Locked && screen.Demo;
            bool test=sample && testUntil>now;
            string connection=usb.Status;
            string tip="PipDesk · "+connection;
            if(tray.Text!=tip)tray.Text=tip;

            var items=Rows.Recent(tracker.Items,wall);
            Row[] real=Listed(items,prefs.Layout,wall,now);
            int more=prefs.Layout.IsFocus && !windows.Locked?Math.Max(0,Focus.Pick(items,wall).Count-Focus.Most):0;
            var preview=real;
            // Alerts wait while Windows is locked.
            bool alerts=prefs.Layout.IsFocus && !prefs.NoFlash;
            var look=new Look{Level=prefs.Brightness};
            var panel=real;
            if(!alerts || windows.Locked)nudge.Clear();
            else if(!test){
                look=nudge.At(items,prefs.Brightness,now);
                panel=Spotlight(look.Card,real,wall);
            }
            if(sample){
                var samples=prefs.Layout.IsGrid?GridSamples(prefs.Sources,wall,screen.LongerNames):Samples(prefs.Sources,wall);
                preview=prefs.Layout.IsGrid?samples.Take(screen.SampleCount).Select(s=>Rows.FromSession(s,wall)).ToArray():
                    Rows.Live(prefs.Layout.IsFocus?Focus.Pick(samples,wall):samples,prefs.Layout.VisibleCount,wall,0,prefs.Layout.IsFocus);
                if(test && alerts){
                    // The USB test plays the alert for a question.
                    if(trial==null){trial=new Nudge();trial.Raise(samples.Where(s=>s.State=="waiting").Take(1),now);}
                    look=trial.At(samples,prefs.Brightness,now);
                    preview=Spotlight(look.Card,preview,wall);
                }
            }
            bool card=look.Card!=null;

            // The serial writer accepts only the scene, never the inspection overlay.
            using(var frame=test?Draw(board,preview,local,now,0,card):Draw(board,panel,local,now,more,card)){
                if(test)SampleMark(frame,prefs.Layout);
                var notices=test?new Guid[0]:Rows.Notices(panel);
                usb.Submit(frame,prefs.Rotation,look.Level,notices);
                if(windows.Locked || !screen.View.IsVisible || screen.View.WindowState==Wpf.WindowState.Minimized)return;
                using(var alternative=screen.Peeking?
                    overlayBoard.Inspect(preview,prefs.Rotation,"Your sessions",prefs.HideTitles):
                    (sample && !test?Draw(overlayBoard,preview,local,now):null)){
                    screen.Render(alternative??frame,connection,poller.Status,sample?0:items.Count-real.Count(r=>r.Source!=null),
                        test?(int)((testUntil-now+999)/1000):0,items.Count);
                    previewNotices=sample?new Guid[0]:notices;
                }
            }
        }
        void Exit(){if(!closing){closing=true;Wpf.Application.Current.Shutdown();}}
        public void Dispose(){
            closing=true;timer.Stop();timer.Tick-=Tick;Save();
            windows.Dispose();
            tray.Visible=false;tray.Dispose();menu.Dispose();DestroyIcon(icon.Handle);icon.Dispose();weather.Dispose();board.Dispose();overlayBoard.Dispose();usb.Dispose();
        }
    }
}
