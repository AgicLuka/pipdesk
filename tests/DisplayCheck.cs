using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using PipDesk;

static class DisplayCheck
{
    static int Main(string[] args)
    {
        var layout=Layout.Default();
        var tracker=new Tracker();
        var watch=Stopwatch.StartNew();
        var sessions=Companion.Samples(Inputs.Names,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        Console.WriteLine("Identified port: "+(ScreenPort.Find()??"no matching display"));
        Console.WriteLine("Sample sessions: "+sessions.Count+" ("+string.Join(", ",sessions.GroupBy(s=>s.State).Select(g=>g.Count()+" "+g.Key))+")");
        if (!args.Contains("--send")) return 0;
        int rotation=args.Contains("--flip")?3:2;
        tracker.Update(sessions,1);
        using (var board=new Board())
        using (var device=new Display()) {
            for (int i=0;i<12;i++) {
                long time=watch.ElapsedMilliseconds;
                layout.Activity=i<6?"Typing":"Running";
                long wall=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                var live=Rows.Live(tracker.Items,layout.VisibleCount,wall,time);
                using (var picture=board.Scene(live,rotation,layout,DateTime.Now,time,null))
                    device.Update(picture,rotation,75,time);
                Console.WriteLine("Frame "+(i+1)+" | "+device.Status+" | "+device.Bytes+" bytes total | "+watch.ElapsedMilliseconds+" ms "+device.Error);
                if (!device.Connected) return 1;
                Thread.Sleep(125);
            }
        }
        return 0;
    }
}
