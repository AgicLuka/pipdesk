using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PipDesk;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

static class Acceptance
{
    static int checks;
    static void Check(bool ok, string description)
    {
        if (!ok) throw new Exception(description);
        Console.WriteLine("OK  " + description);
        checks++;
    }

    static Session Sample(int pid, string state, long now, string title = "Sample task")
    {
        return new Session {
            Key = pid + "/abcdef", Tag = pid.ToString(), Title = title,
            Project = "garden", State = state, Changed = now
        };
    }

    static void MakeIcon()
    {
        var sizes=new[]{16,20,24,32,40,48,64,256};
        var images=sizes.Select(n=>{
            using(var bmp=Landscape.Icon(n))using(var data=new MemoryStream()){
                bmp.Save(data,System.Drawing.Imaging.ImageFormat.Png);
                if(n==256)bmp.Save("preview/Icon.png");
                return data.ToArray();
            }
        }).ToArray();
        using (var icon=new BinaryWriter(File.Create("preview/Pip.ico"))) {
            icon.Write((ushort)0); icon.Write((ushort)1); icon.Write((ushort)sizes.Length);
            int offset=6+16*sizes.Length;
            for(int i=0;i<sizes.Length;i++){
                byte side=(byte)(sizes[i]%256); // 256 is stored as zero
                icon.Write(new byte[]{side,side,0,0});
                icon.Write((ushort)1); icon.Write((ushort)32);
                icon.Write(images[i].Length); icon.Write(offset);
                offset+=images[i].Length;
            }
            foreach(var image in images)icon.Write(image);
        }
        using(var small=Landscape.Icon(16)){
            bool even=true;
            for(int y=0;y<16;y++)for(int x=0;x<8;x++)even&=small.GetPixel(x,y)==small.GetPixel(15-x,y);
            Check(even && small.GetPixel(4,6)!=small.GetPixel(8,6) && small.GetPixel(0,0).A<128,
                "the icon is symmetric with a clear face at tray size");
        }
    }

    // Independent decoder emulates the panel's inclusive rectangle and byte order.
    static void DeltaCheck()
    {
        var buffer=new FrameBuffer();
        using (var picture=new System.Drawing.Bitmap(480,320)) {
            var received=new ushort[480*320];
            int x=0,y=0,left=0,right=0,bottom=0;
            bool data=false;
            Action<byte[],int> capture=(b,length)=>{
                if (!data) {
                    if (length!=6 || b[5]!=197) throw new Exception("Invalid bitmap header");
                    left=x=b[0]*4+b[1]/64;
                    y=(b[1]%64)*16+b[2]/16;
                    right=(b[2]%16)*64+b[3]/4;
                    bottom=(b[3]%4)*256+b[4];
                    if (x>right || y>bottom || right>=480 || bottom>=320) throw new Exception("Invalid bounds");
                    data=true;
                } else {
                    for(int i=0;i<length;i+=2) {
                        received[y*480+x]=(ushort)(b[i]+b[i+1]*256);
                        if (++x>right) { x=left; if (++y>bottom) data=false; }
                    }
                }
            };
            buffer.Send(picture,true,capture);
            picture.SetPixel(0,0,System.Drawing.Color.Red);
            picture.SetPixel(479,319,System.Drawing.Color.Blue);
            long delta=buffer.Send(picture,false,capture);
            Check(!data && delta==524 && received[0]==0xf800 && received[received.Length-1]==31,
                  "distant changes send two small correctly positioned little-endian tiles");
            using (var g=System.Drawing.Graphics.FromImage(picture)) {
                g.FillRectangle(System.Drawing.Brushes.Lime,34,32,211,12);
                g.FillRectangle(System.Drawing.Brushes.White,64,39,86,120);
            }
            buffer.Send(picture,false,capture);
            bool correct=!data;
            for(int i=0;i<received.Length;i++) {
                var c=picture.GetPixel(i%480,i/480);
                if(received[i]!=Wire.Rgb565(c.R,c.G,c.B)) correct=false;
            }
            Check(correct,"emulated screen reconstructs all pixels after overlapping updates");
        }
    }

    // A cold start must replace old content even on controllers that ignore draws while off.
    // A suspend may only interrupt at a complete window boundary.
    static void TransferCheck(){
        using(var picture=new System.Drawing.Bitmap(480,320)){
            var segments=new List<int>();
            int remaining=0,commands=0,raw=0;
            Action<byte[],int> capture=(b,length)=>{
                if(remaining==0){
                    if(length!=6 || b[5]!=197)throw new Exception("incomplete previous image");
                    int x=b[0]*4+b[1]/64,y=b[1]%64*16+b[2]/16;
                    int x2=b[2]%16*64+b[3]/4,y2=b[3]%4*256+b[4];
                    remaining=(x2-x+1)*(y2-y+1)*2;
                    segments.Add(remaining);commands++;
                }else{remaining-=length;raw+=length;if(remaining<0)throw new Exception("excess data");}
            };
            var buffer=new FrameBuffer();
            buffer.Send(picture,true,capture);
            Check(raw==307200 && remaining==0 && commands>1 && segments.Max()<=32768,"full refresh uses complete windows below 32 KiB so suspend can interrupt safely");
            var sequence=new List<int>();int pauses=0,images=0;
            var panel=new PanelWriter((b,n)=>{
                if(n==6 || n==16){sequence.Add(b[5]);if(b[5]==197)images++;}
                if(n>=128)capture(b,n);
                else if(b[5]==197)capture(b,n);
            },ms=>pauses+=ms);
            panel.Draw(picture,2,75,()=>images>=1);
            Check(!panel.Ready && remaining==0 && images==1,"suspending during refresh stops between complete rectangles");
            panel.Off();
            Check(sequence.SequenceEqual(new[]{109,121,110,197,108}) && pauses>=260,"wake and settle before bitmap, sleep after its payload");
            int prior=raw;sequence.Clear();
            panel.Draw(picture,2,75,null);
            Check(panel.Ready && raw-prior==307200 && sequence[0]==109,"resume resends even identical content after partial transfer");
            int again=raw;panel.Draw(picture,2,75,null);
            Check(raw==again,"stationary picture sends no more pixels");
            sequence.Clear();panel.Draw(picture,2,100,null);panel.Draw(picture,2,20,null);
            Check(raw==again && sequence.SequenceEqual(new[]{110,110}),"a backlight flash sends two short commands and no pixels");
            panel.Invalidate();panel.Draw(picture,2,75,null);
            Check(raw-again==307200,"manual redraw forces complete replacement");
            bool rejected=false;
            try{panel.Draw(picture,0,75,null);}catch(ArgumentException){rejected=true;}
            Check(rejected && raw-again==307200,"wrong dimensions never enter the serial stream");
        }
    }

    static void WindowsChecks(){
        var events=new List<string>();
        bool? probe=true;
        using(var state=new WindowsState(x=>events.Add(x?"sleep":"wake"),x=>events.Add(x?"lock":"unlock"),()=>probe)){
            state.Notify(0x2b1,7);state.Notify(0x2b1,7);
            Check(state.Locked && !state.Sleeping && events.Count==1,"locking an awake PC keeps live animation enabled");
            state.Notify(0x218,4);state.Notify(0x218,4);
            Check(state.Sleeping && state.Locked && events.Last()=="sleep","sleep wins over lock");
            state.Notify(0x218,18);state.Notify(0x218,7);
            Check(!state.Sleeping && state.Locked && events.SequenceEqual(new[]{"lock","sleep","wake"}),"two resume notifications cause a single wake while locked");
            probe=false;state.Notify(0x2b1,8);state.Notify(0x2b1,9);
            Check(!state.Locked && !state.Sleeping && events.Last()=="unlock","unlock and unrelated session messages leave the user layout intact");
            state.Notify(0x218,4);state.Notify(0x2b1,7);
            Check(state.Sleeping && state.Locked,"locking during suspension cannot wake the panel");
            state.Notify(0x218,6);state.Notify(0x2b1,8);
            Check(!state.Sleeping && !state.Locked,"critical resume also recovers");
            probe=null;state.SyncLock();state.Notify(0x2b1,8);
            Check(state.Locked,"unknown lock state and unverified unlock keep protected mode");
            probe=false;state.Notify(0x2b1,4);state.SyncLock();
            Check(state.Locked,"disconnected sessions cannot expose A");
            state.Notify(0x2b1,1);
            Check(!state.Locked,"verified reconnect restores the normal screen");
        }
        events.Clear();
        using(var state=new WindowsState(x=>events.Add(x?"sleep":"wake"),x=>{},()=>false)){
            state.Notify(0x16,0);
            Check(events.Count==0,"a cancelled shutdown leaves the panel on");
            state.Notify(0x16,1);state.Notify(0x16,1);
            Check(events.SequenceEqual(new[]{"sleep"}) && state.Sleeping,"shutting Windows down turns the panel off instead of freezing its last picture");
        }
        var layout=Layout.Default();layout.Theme=Theme.Stock.Single(x=>x.Name=="Horizon");layout.Activity="Off";
        var t=new DateTime(2026,12,18);
        Func<string[],Row[]> rowsOf=states=>states.Select((x,i)=>new Row{Title="Task "+i,Glyph=Glyphs.Live(x),Elapsed=60000*i}).ToArray();
        var codes=rowsOf(new[]{"busy","idle","waiting","done"});
        Check(CompanionArt.Motion(CompanionArt.LockLoop,0)=="Weights" &&
            CompanionArt.Motion(CompanionArt.LockLoop,7999)=="Weights" &&
            CompanionArt.Motion(CompanionArt.LockLoop,8000)=="Coffee" &&
            CompanionArt.Motion(CompanionArt.LockLoop,11999)=="Coffee" &&
            CompanionArt.Motion(CompanionArt.LockLoop,12000)=="Weights","lock loop does four presses, takes a coffee break and repeats");
        using(var board=new Board())foreach(int angle in new[]{2,0}){
            using(var normal=board.Scene(codes,angle,layout,t,1000,null))
            using(var lift=board.Scene(codes,angle,layout,t,1000,null,1000))
            using(var cup=board.Scene(codes,angle,layout,t,1000,null,8000))
            using(var sip=board.Scene(codes,angle,layout,t,1000,null,10000))
            using(var restored=board.Scene(codes,angle,layout,t,1000,null)){
                if(angle==2){lift.Save("preview/Locked-Weights.png");cup.Save("preview/Locked-Coffee.png");sip.Save("preview/Locked-Sip.png");}
                Check(!Pixels(normal).SequenceEqual(Pixels(lift)) && !Pixels(lift).SequenceEqual(Pixels(cup)) &&
                    !Pixels(cup).SequenceEqual(Pixels(sip)) && Pixels(normal).SequenceEqual(Pixels(restored)) &&
                    layout.Activity=="Off","weights and coffee restore the existing selection, width "+cup.Width);
                var strip=new System.Drawing.Rectangle(0,Rows.Band,cup.Width,cup.Height-Rows.Band);
                using(var a=lift.Clone(strip,lift.PixelFormat))
                using(var b=sip.Clone(strip,sip.PixelFormat))
                using(var changed=board.Scene(rowsOf(new[]{"done","idle","waiting","done"}),angle,layout,t,1000,null,10000))
                using(var c=changed.Clone(strip,changed.PixelFormat))
                    Check(Pixels(a).SequenceEqual(Pixels(b)) && !Pixels(b).SequenceEqual(Pixels(c)),"session rows keep responding during coffee, width "+cup.Width);
            }
        }
        var task=new Tracker();
        task.Update(new[]{Sample(1,"busy",0)},10);
        task.Update(new[]{Sample(1,"idle",0)},1000);task.Update(new[]{Sample(1,"idle",0)},2500);
        Check(task.Notices==1 && task.Items.Single().State=="done","turn completion remains available to the lock scene");
    }

    [STAThread]
    static void Main()
    {
        Check(new[]{"Workshop","Signal","Circuit"}.All(n=>Theme.Stock.Count(theme=>theme.Name==n)==1),
            "Circuit replaces the repeated horizons without replacing the original Horizon");
        ContrastChecks();
        CodexQuestions();
        InputPulseChecks();
        LockedChecks();
        GridChecks();
        FocusChecks();
        PrivacyRegression();
        TrackingRegression();
        SignalChecks();
        NudgeChecks();
        BackgroundChecks();
        PollRegression();
        DatabaseRegression();
        PixelRegression();
        var clock = 1800000000000L;
        var a = Sample(1200, "busy", clock);
        var b = Sample(1201, "idle", clock);
        var c = Sample(1202, "busy", clock);
        var t = new Tracker();
        t.Update(new []{a,b,c}, clock);
        Check(t.Items.Count == 3 && t.Items.Count(x=>x.State=="busy")==2, "same project and title, independent sessions");
        Check(!t.Items.Any(x=>x.State=="done"), "idle on startup never rings");
        a.State="idle";
        b.State="waiting";
        t.Update(new []{a,b,c}, clock+400);
        Check(!t.Items.Any(x=>x.State=="done"), "short idle is debounced");
        a.State="busy";
        t.Update(new []{a,b,c}, clock+2100);
        Check(t.Items.First().Tag=="1201" && !t.Items.Any(x=>x.State=="done"), "waiting gets priority, resumed turn stays busy");
        a.State="idle";
        t.Update(new []{a,b,c}, clock+2500);
        t.Update(new []{a,b,c}, clock+4500);
        Check(t.Items[0].Tag=="1201" && t.Items[0].State=="waiting" && t.Items[1].Tag=="1200" &&
            t.Items[1].State=="done" && t.Items[2].State=="busy","waiting stays first, then the new completion, then running work");
        Check(t.Notices==1, "one completion signal");
        t.Update(new []{a,b,c}, clock+5200);
        Check(t.Notices==0, "repeated idle never repeats the alert");
        b.State="idle";
        c.State="idle";
        t.Update(new []{a,b,c}, clock+5500);
        t.Update(new []{a,b,c}, clock+7500);
        Check(t.Items.Count(x=>x.State=="done")==3 && t.Notices==2, "simultaneous finishes survive");
        a.State="busy";
        t.Update(new []{a,b,c}, clock+8100);
        Check(t.Items.Single(x=>x.Tag=="1200").State=="busy", "new work clears that session's done state");
        t.Update(new Session[0], clock+8800);
        Check(t.Items.Count==3, "tolerate a transient file replacement");
        t.Update(new Session[0], clock+17000);
        Check(t.Items.Count==2 && t.Items.All(x=>x.State=="done") && t.Notices==0, "process closure only retains previously confirmed finishes");
        t.Acknowledge(Rows.Notices(Rows.Live(t.Items,6,clock+17000)));
        Check(t.Items.Count==0,"acknowledged detached completions disappear");
        var many = Enumerable.Range(1000,13).Select(i=>Sample(i,i==1000?"busy":"idle",clock)).ToList();
        t.Update(many,clock+18000);
        var visited=new HashSet<string>();
        var top=Rows.Live(t.Items,6,clock+18000);
        Check(top.Length==6 && top[0].Source.Tag=="1000","working session first, six rows, no pages");
        Check(Rows.Height(6,2)==34 && Rows.Height(10,2)==20 && Rows.Height(4,2)==40 && Rows.Height(10,0)==36,"rows shrink to fit the chosen count");
        var legacy=System.Text.RegularExpressions.Regex.Replace(Json.Write(Layout.Default()),"\"RowCount\":\\d+,?","");
        Check(!legacy.Contains("RowCount") && Layout.Import(legacy).RowCount==6,"a 2.x preset without a session count gets six");
        var dir = Path.Combine(Path.GetTempPath(), "pip-test-" + Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try {
            var json = "{\"pid\":1234,\"sessionId\":\"a81b-test\",\"procStart\":\"134420071692692241\",\"status\":\"waiting\",\"waitingFor\":\"input needed\",\"name\":\"Review\\nlayout\",\"cwd\":\"C:\\\\work\\\\garden\"}";
            File.WriteAllText(Path.Combine(dir,"1234.json"),json);
            File.WriteAllText(Path.Combine(dir,"1234.key"),json);
            File.WriteAllText(Path.Combine(dir,"9999.json"),json);
            File.WriteAllText(Path.Combine(dir,"4567.json"),"{");
            var input = new SessionReader(dir,(pid,stamp)=>pid==1234 && stamp==134420071692692241L);
            var entry = input.Read().Single();
            Check(entry.Title=="Review layout" && entry.Project=="garden" && entry.State=="waiting", "only valid PID metadata, correct label and waiting state");
            Check(new SessionReader(dir,(pid,stamp)=>false).Read().Count==0, "dead and reused PIDs ignored");
            File.WriteAllText(Path.Combine(dir,"1234.json"),json.Replace("input needed","dialog open"));
            Check(input.Read().Single().State=="dialog", "a menu is not an approval request");
            File.WriteAllText(Path.Combine(dir,"1234.json"),json.Replace("waiting\"","future\""));
            Check(input.Read().Single().State=="unknown", "unknown status never masquerades as done");
            string original=Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
            try {
                var testFolder=Directory.CreateDirectory(Path.Combine(dir,"sessions"));
                Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",dir);
                var profile=new SessionReader(SessionReader.DefaultFolder(),SessionReader.IsLive);
                using (var me=System.Diagnostics.Process.GetCurrentProcess()) {
                    string record=json.Replace("1234",me.Id.ToString()).Replace("134420071692692241",me.StartTime.ToUniversalTime().ToFileTimeUtc().ToString());
                    string path=Path.Combine(testFolder.FullName,me.Id+".json");
                    var watcher=new Tracker();
                    File.WriteAllText(path,record.Replace("waiting\"","busy\""));
                    watcher.Update(profile.Read(),1000);
                    Check(watcher.Items.Single().State=="busy","new profile with a matching live Windows process");
                    File.WriteAllText(path,record.Replace("waiting\"","idle\""));
                    watcher.Update(profile.Read(),1500);
                    watcher.Update(profile.Read(),3500);
                    Check(watcher.Items.Single().State=="done" && watcher.Notices==1,"profile metadata through to completion alert");
                    File.WriteAllText(path,record.Replace(me.StartTime.ToUniversalTime().ToFileTimeUtc().ToString(),"1234567"));
                    Check(profile.Read().Count==0,"real process with mismatched creation time rejected");
                    File.Delete(path);
                }
                testFolder.Delete();
            } finally { Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR",original); }
        } finally {
            Directory.Delete(dir,true);
        }
        Check(BitConverter.ToString(Wire.Window(0,0,480,320))=="00-00-07-7D-3F-C5","full screen inclusive coordinates");
        Check(BitConverter.ToString(Wire.Orientation(2))=="00-00-00-00-00-79-66-01-E0-01-40-00-00-00-00-00","landscape dimensions and rotation");
        Check(Wire.Rgb565(255,0,0)==0xf800 && Wire.Rgb565(0,255,0)==0x07e0 && Wire.Rgb565(0,0,255)==0x001f,"RGB565 primaries");
        using (var board=new Board()) {
            var sample=new List<Session> {
                Sample(1320,"done",clock,"Polish the settings screen"),
                Sample(5150,"waiting",clock,"Compare the new layouts"),
                Sample(1344,"busy",clock,"Run mobile tests"),
                Sample(3002,"idle",clock,"Check album permissions"),
                Sample(4123,"idle",clock,"Restore save files")
            };
            sample[0].Project=sample[1].Project="web-shop";
            sample[0].Highlight=true;
            sample[2].Project="maple";
            sample[2].Tag="DF7A";
            var now=new DateTime(2026,12,18,19,45,0);
            var frame=new FrameBuffer();
            foreach (var state in new[]{"done","waiting","busy","idle","empty"}) {
                foreach (int rotation in new[]{2,0}) {
                    using (var bmp=board.Scene(Rows.Live(sample,6,clock+60000),rotation,Layout.Default(),now,0,null)) {
                        bmp.Save("preview/"+state+rotation+".png");
                        int bytes=0;
                        frame.Send(bmp,true,(buf,n)=>bytes+=n);
                        Check(bytes==307260 && frame.Send(bmp,false,(buf,n)=>bytes+=n)==0, state+" frame and no duplicate writes at "+bmp.Width);
                    }
                }
                if(sample.Count>0) sample.RemoveAt(0);
                if (state=="idle") sample.Clear();
            }
        }
        DeltaCheck();
        TransferCheck();
        WindowsChecks();
        ModeChecks();
        LiteChecks();
        MakeIcon();
        Console.WriteLine(checks+" checks passed.");
    }
    // Compare the actual light and dark values the panel receives after RGB565 quantization.
    static double Luminance565(System.Drawing.Color color){
        int pixel=Wire.Rgb565(color.R,color.G,color.B);
        Func<double,double> light=x=>x<=.04045?x/12.92:Math.Pow((x+.055)/1.055,2.4);
        return .2126*light((pixel>>11)/31.0)+.7152*light((pixel>>5&63)/63.0)+.0722*light((pixel&31)/31.0);
    }
    static void ContrastChecks(){
        var when=new DateTime(2026,12,19,12,0,0);
        const long wall=1800000000000L;
        var samples=Companion.GridSamples(Inputs.Names,wall);
        var idle=samples[3].Copy();idle.Title="Review project setup";idle.Provider="Claude";
        var work=samples[0].Copy();work.Title="Optimize product page performance";work.Provider="Antigravity";
        var rows=new[]{Rows.FromSession(idle,wall),Rows.FromSession(work,wall)};
        var layout=Layout.Default();
        using(var board=new Board())foreach(var theme in Theme.Stock.Where(t=>SixGrid.Supports(t.Scene))){
            layout.Theme=theme;
            using(var image=board.Scene(rows,2,layout,when,1000,null)){
                var active=image.GetPixel(163,55);var rest=image.GetPixel(3,55);var blank=image.GetPixel(323,55);
                Check(active.ToArgb()==-1 && rest.ToArgb()==System.Drawing.Color.Black.ToArgb() &&
                    blank.ToArgb()==rest.ToArgb() && image.GetPixel(400,80).ToArgb()==-1,
                    theme.Name+" white work, black idle and a white dash on black for empty slots");
            }
            var demo=samples.Select(s=>Rows.FromSession(s,wall)).ToArray();
            var variants=new List<byte[]>();
            foreach(GridColors colors in Enum.GetValues(typeof(GridColors))){
                layout.GridPalette=colors;
                var restored=Layout.Import(layout.Export());
                Check(restored.GridPalette==colors && restored.Theme.Name==theme.Name,theme.Name+" round-trip "+colors+" palette");
                using(var image=board.Scene(rows,2,layout,when,1000,null)){
                    if(theme.Scene==SixGrid.Workshop)image.Save("preview/Workshop-"+colors+".png");
                    var pixels=WirePixels(image);
                    if(variants.Any(v=>v.SequenceEqual(pixels)))throw new Exception("Duplicate grid palette");
                    variants.Add(pixels);
                }
                using(var image=board.Scene(demo,2,layout,when,1000,null)){
                    if(theme.Scene==SixGrid.Workshop && colors==GridColors.DarkContrast)image.Save("preview/Workshop-Dark-All.png");
                    if(colors!=GridColors.Original){
                        double min=100;
                        for(int i=0;i<6;i++){
                            int x=i%3*160,y=i/3*160;
                            double lo=1,hi=0;
                            for(int yy=34;yy<107;yy++)for(int xx=5;xx<155;xx++){
                                double light=Luminance565(image.GetPixel(x+xx,y+yy));
                                lo=Math.Min(lo,light);hi=Math.Max(hi,light);
                            }
                            min=Math.Min(min,(hi+.05)/(lo+.05));
                        }
                        Check(min>=9,theme.Name+" "+colors+" minimum sample title contrast in RGB565 "+min.ToString("F1")+":1");
                    }
                }
            }
            layout.GridPalette=GridColors.HighContrast;
        }
        layout.GridPalette=(GridColors)99;
        bool rejected=false;
        try{layout.Validate();}catch(InvalidDataException){rejected=true;}
        Check(rejected,"unknown grid palette rejected before rendering");
    }

    static void CodexQuestions(){
        var id=Guid.NewGuid().ToString();
        var root=Path.Combine(Path.GetTempPath(),"PipDesk-"+id);
        var folder=Directory.CreateDirectory(Path.Combine(root,"sessions"));
        var path=Path.Combine(folder.FullName,"rollout-test-"+id+".jsonl");
        long wall=1800000000000L;
        Func<string,string> line=payload=>"{\"timestamp\":\""+DateTimeOffset.FromUnixTimeMilliseconds(wall).ToString("o")+
            "\",\"type\":\"response_item\",\"payload\":{"+payload+"}}\n";
        string question=line("\"type\":\"function_call\",\"name\":\"request_user_input_async\",\"call_id\":\"a\"");
        string result=line("\"type\":\"function_call_output\",\"call_id\":\"a\",\"output\":\"accepted\"");
        try{
            File.WriteAllText(path,question+result);
            Check(OtherSources.QuestionTime(root,@"\\?\"+path,id,wall-20,wall)==wall,"async question remains pending after tool acknowledgment");
            Check(OtherSources.QuestionTime(root,path,id,wall+1,wall+2)==0 &&
                OtherSources.QuestionTime(folder.FullName,path,id,wall-20,wall)==0,"ignore older turns and files outside the session root");
            File.AppendAllText(path,line("\"type\":\"message\",\"role\":\"user\""));
            Check(OtherSources.QuestionTime(root,path,id,wall-20,wall)==0,"user reply clears the question");
            File.WriteAllText(path,question.Replace("_async","")+result+line("\"type\":\"message\",\"role\":\"assistant\",\"text\":\"request_user_input_async\""));
            Check(OtherSources.QuestionTime(root,path,id,wall-20,wall)==0,"sync result clears question and incidental text cannot trigger it");
            var group=Enumerable.Range(0,8).Select(i=>Sample(i,"busy",wall-i)).ToList();
            group[7].State="waiting";
            Check(Rows.Recent(group,wall).First()==group[7] && Rows.Visible(group,6,0).Skip(1).SequenceEqual(group.Take(5)),
                "older question outranks newer work and leaves the rest in recency order");
        }finally{File.Delete(path);folder.Delete();Directory.Delete(root);}
    }

    static void InputPulseChecks(){
        var when=new DateTime(2026,12,19,14,30,0);
        const long wall=1800000000000L;
        var waiting=Sample(301,"waiting",wall,"Confirm the deployment");
        var done=Sample(302,"done",wall,"Import order history");done.Highlight=true;
        var dialog=Sample(303,"dialog",wall,"View menu");
        Check(Tracker.Rank(waiting)<Tracker.Rank(done) && Tracker.Rank(waiting)<Tracker.Rank(dialog) &&
            Rows.Visible(new[]{done,dialog,waiting},2,0).First()==waiting,"input outranks even a fresh completion and open menus");
        var levels=Enumerable.Range(0,33).Select(i=>InputPulse.Level(i*125)).ToArray();
        Check(levels[0]==1 && levels[16]==0 && levels[32]==1 &&
            Enumerable.Range(1,16).All(i=>levels[i]<levels[i-1] && Math.Abs(levels[i]-levels[32-i])<.00001 &&
                levels[i-1]-levels[i]<.1),"a smooth, symmetric input pulse fades over two seconds each way");
        var rows=Rows.Live(new[]{waiting},6,wall);
        var other=new[]{Rows.FromSession(dialog,wall)};
        var layout=Layout.Default();
        using(var board=new Board())foreach(var theme in Theme.Stock.Where(t=>SixGrid.Supports(t.Scene))){
            layout.Theme=theme;
            layout.StillTiles=false;
            using(var peak=board.Scene(rows,2,layout,when,0,null))
            using(var soft=board.Scene(rows,2,layout,when,2000,null))
            using(var next=board.Scene(rows,2,layout,when,4000,null))
            using(var menu=board.Scene(other,2,layout,when,0,null))
            using(var later=board.Scene(other,2,layout,when,2000,null)){
                Check(soft.GetPixel(3,50).ToArgb()==unchecked((int)0xffff9400) && peak.GetPixel(3,50).G>soft.GetPixel(3,50).G+30 &&
                    new[]{6,50,120,152}.All(y=>peak.GetPixel(3,y)==peak.GetPixel(3,50) && soft.GetPixel(3,y)==soft.GetPixel(3,50)) &&
                    !WirePixels(peak).SequenceEqual(WirePixels(soft)) && WirePixels(peak).SequenceEqual(WirePixels(next)),
                    theme.Name+" pulses the entire orange card over four seconds");
                Check(WirePixels(menu).SequenceEqual(WirePixels(later)) && menu.GetPixel(3,50)!=peak.GetPixel(3,50),
                    theme.Name+" open menus never trigger the orange pulse");
            }
            var all=Enumerable.Range(1,6).Select(i=>Rows.FromSession(Sample(330+i,"waiting",wall,"Confirm change "+i),wall)).ToArray();
            foreach(bool withClock in new[]{false,true}){
                layout.Find("Clock").Enabled=withClock;
                var wire=new FrameBuffer();
                long cost=0;
                for(int f=0;f<=32;f++){
                    using(var image=board.Scene(all,2,layout,when,125*f,null)){
                        long size=wire.Send(image,f==0,(data,length)=>{});
                        if(f!=0)cost+=size;
                    }
                }
                Check(cost>0 && cost<400000,theme.Name+" six concurrent input pulses with widgets "+withClock+" use "+cost/4+" bytes/s (simulated)");
            }
            layout.Find("Clock").Enabled=false;
            layout.StillTiles=true;
            using(var still=board.Scene(rows,2,layout,when,0,null))
            using(var later=board.Scene(rows,2,layout,when,2000,null))
                Check(WirePixels(still).SequenceEqual(WirePixels(later)),theme.Name+" respects motion off");
        }
    }

    static Session Tool(int pid,string provider,string state,long changed,string title){
        var s=Sample(pid,state,changed,title);s.Provider=provider;return s;
    }

    static void FocusChecks(){
        const long wall=1800000000000L;
        const long minute=60000;
        var mixed=new List<Session>{
            Sample(1,"idle",wall-minute,"Idle since a minute"),
            Sample(2,"busy",wall-4*minute,"Long build"),
            Sample(3,"waiting",wall-10*minute,"Old question"),
            Sample(4,"done",wall-30000,"Fresh finish"),
            Sample(5,"done",wall-3*60*minute,"Finished this morning"),
            Sample(6,"stopped",wall-minute,"Just interrupted"),
            Sample(7,"stopped",wall-60*minute,"Interrupted an hour ago"),
            Sample(8,"dialog",wall-2*minute,"Menu"),
            Sample(9,"unknown",wall-45*minute,"Unreadable")
        };
        var picked=Focus.Pick(mixed,wall);
        Check(picked.Select(s=>s.Tag).SequenceEqual(new[]{"3","4","6","8","2"}),
            "Focus hides idle, old finishes and stale states, then puts input first and the newest change next");
        Check(Focus.RowHeight(1,320)==320 && Focus.RowHeight(2,320)==160 && Focus.RowHeight(3,320)==106 &&
            Focus.RowHeight(4,320)==80 && Focus.RowHeight(5,296)==59,"rows always split the whole panel, so fewer sessions get bigger rows");
        Check(Theme.Stock[0].Name=="Focus" && Layout.Default().IsFocus && Layout.Default().VisibleCount==Focus.Most,
            "Focus is the default layout with up to five rows");

        var layout=Layout.Default();
        var pair=new[]{Sample(20,"idle",wall-minute),Tool(21,"Codex","busy",wall-12*minute,"Fix flaky checkout tests"),
            Tool(22,"Claude","busy",wall-4*minute,"Refactor auth middleware")};
        var a=Companion.Listed(pair,layout,wall,0);
        Check(a.Length==2 && a.All(r=>r.Source.State=="busy") && a[0].Source.Tag=="22",
            "only the two working sessions show, newest first");
        var when=new DateTime(2026,12,20,15,0,0);
        Func<Session[],Row[]> rows=list=>list.Select(s=>Rows.FromSession(s,wall)).ToArray();
        var input=rows(new[]{Tool(30,"Claude","waiting",wall-20000,"Refactor auth middleware"),
            Tool(31,"Codex","done",wall-3*minute,"Fix flaky checkout tests"),Tool(32,"Gemini","busy",wall-minute,"Draft release notes")});
        var finished=rows(new[]{Tool(33,"Codex","done",wall-minute,"Fix flaky checkout tests"),
            Tool(34,"Claude","busy",wall-6*minute,"Refactor auth middleware")});
        var busy=rows(new[]{Tool(35,"Claude","waiting",wall-8000,"Migrate orders to PostgreSQL"),
            Tool(36,"Codex","done",wall-2*minute,"Fix flaky checkout tests"),Tool(37,"Claude","busy",wall-7*minute,"Refactor auth middleware"),
            Tool(38,"Gemini","busy",wall-9*minute,"Draft release notes"),Tool(39,"Claude","done",wall-25*minute,"Profile the report export")});
        var quiet=rows(new[]{Tool(40,"Claude","waiting",wall-20000,"Refactor auth middleware"),Tool(41,"Codex","done",wall-3*minute,"Fix flaky checkout tests")});
        using(var board=new Board()){
            using(var clear=board.Scene(new Row[0],2,layout,when,0,null))
            using(var two=board.Scene(rows(new[]{pair[2],pair[1]}),2,layout,when,0,null))
            using(var alert=board.Scene(input,2,layout,when,0,null))
            using(var done=board.Scene(finished,2,layout,when,0,null))
            using(var many=board.Scene(busy,2,layout,when,0,null,null,false,2))
            using(var tall=board.Scene(input,0,layout,when,0,null))
{
                clear.Save("preview/Focus-Clear.png");two.Save("preview/Focus-Two.png");alert.Save("preview/Focus-Input.png");
                done.Save("preview/Focus-Done.png");many.Save("preview/Focus-Busy.png");tall.Save("preview/Focus-Portrait.png");
                var orange=alert.GetPixel(300,4);
                Check(orange.R==0xff && orange.G==0x9f && orange.B==0x1c,"a session that needs you fills its whole row with orange");
                var green=done.GetPixel(300,4);
                Check(green.G>green.R+8 && green.G>green.B,"a finished session gets a green tint until it is cleared");
                Check(!Pixels(two).SequenceEqual(Pixels(clear)) && clear.GetPixel(240,4)==clear.GetPixel(2,316),
                    "the all-clear screen is calm and distinct from working rows");
            }
            using(var one=board.Scene(rows(new[]{Tool(42,"Claude","waiting",wall-20000,"Refactor auth middleware")}),2,layout,when,0,null))
            using(var two=board.Scene(rows(new[]{pair[2],pair[1]}),2,layout,when,0,null))
            using(var tall=board.Scene(rows(new[]{pair[2],pair[1]}),0,layout,when,0,null)){
                one.Save("preview/Focus-One.png");tall.Save("preview/Focus-Portrait-Two.png");
                var bottom=one.GetPixel(300,316);
                Check(bottom.R==0xff && bottom.G==0x9f && bottom.B==0x1c,"a single waiting session turns the whole panel orange");
                Check(two.GetPixel(2,317)==two.GetPixel(2,4) && two.GetPixel(2,4)!=two.GetPixel(300,4) && tall.GetPixel(2,477)==tall.GetPixel(2,4),
                    "two sessions split the full height in landscape and portrait");
            }
            using(var first=board.Scene(quiet,2,layout,when,0,null))
            using(var second=board.Scene(quiet,2,layout,when,1000,null)){
                bool beacon=false,elsewhere=false;
                for(int y=0;y<320;y++)for(int x=0;x<480;x++){
                    if(first.GetPixel(x,y)==second.GetPixel(x,y))continue;
                    if(x<16)beacon=true;else elsewhere=true;
                }
                Check(beacon && !elsewhere,"only the left beacon of a waiting row pulses");
            }
            layout.StillTiles=true;
            using(var first=board.Scene(input,2,layout,when,0,null))
            using(var second=board.Scene(input,2,layout,when,1000,null))
                Check(WirePixels(first).SequenceEqual(WirePixels(second)),"motion off holds the beacon and meters still");
            layout.StillTiles=false;
            using(var extra=board.Scene(busy,2,layout,when,0,null,null,false,2))
            using(var none=board.Scene(busy,2,layout,when,0,null))
                Check(!WirePixels(extra).SequenceEqual(WirePixels(none)),"the overflow count appears when rows run out");
            var wire=new FrameBuffer();
            long cost=0;
            for(int f=0;f<=24;f++){
                using(var image=board.Scene(input,2,layout,when,125*f,null)){
                    long size=wire.Send(image,f==0,(data,length)=>{});
                    if(f!=0)cost+=size;
                }
            }
            Check(cost/3<40000,"an alert, a finish and a working row cost "+cost/3+" bytes/s on the wire (simulated)");
        }
    }

    static void LockedChecks(){
        const long wall=1800000000000L;
        var sample=Companion.GridSamples(Inputs.Names,wall);
        var layout=Layout.Default();layout.Theme=Theme.Stock.Single(t=>t.Name=="Circuit");
        var rows=Companion.Listed(sample,layout,wall,0);
        Check(rows.Length==6 && rows[0].Source.State=="waiting" && rows.All(r=>r.Source!=null),"every row is a real session, input first");
        var locked=Rows.ForPanel(rows,false,true);
        Check(locked.Select(r=>r.Title).SequenceEqual(Enumerable.Range(1,6).Select(i=>"Session "+i)) && locked.All(r=>r.Provider==null),
            "a locked screen shows neither names nor tools");
        var masked=Rows.ForPanel(rows,true);
        Check(masked.Select((r,i)=>r.Title=="Session "+Rows.Code(rows[i].Source) && r.Provider==rows[i].Source.Provider).All(x=>x),
            "hidden names become short codes and keep the tool");
        var other=sample.Select(s=>s.Copy()).ToList();
        foreach(var s in other)s.Title="Another "+s.Title;
        var renamed=Companion.Listed(other,layout,wall,0);
        var when=new DateTime(2026,12,19,18,0,0);
        using(var board=new Board())foreach(var theme in Theme.Stock){
            layout.Theme=theme;
            var shown=rows.Take(layout.VisibleCount).ToArray();var changed=renamed.Take(layout.VisibleCount).ToArray();
            using(var a=board.Scene(shown,2,layout,when,1000,null))
            using(var b=board.Scene(changed,2,layout,when,1000,null))
            using(var c=board.Scene(shown,2,layout,when,1000,null,null,true))
            using(var d=board.Scene(changed,2,layout,when,1000,null,null,true))
            using(var e=board.Scene(shown,2,layout,when,1000,null,123))
            using(var f=board.Scene(changed,2,layout,when,1000,null,123))
                Check(!WirePixels(a).SequenceEqual(WirePixels(b)) && WirePixels(c).SequenceEqual(WirePixels(d)) && WirePixels(e).SequenceEqual(WirePixels(f)),
                    theme.Name+" shows names only while unlocked and not hidden");
        }
    }

    static void GridChecks(){
        const long wall=1800000000000L;
        var when=new DateTime(2026,12,19,14,30,0);
        var samples=Companion.GridSamples(Inputs.Names,wall);
        var longer=Companion.GridSamples(Inputs.Names,wall,true);
        var rows=samples.Select(s=>Rows.FromSession(s,wall)).ToArray();
        var extra=longer.Select(s=>Rows.FromSession(s,wall)).ToArray();
        Check(samples.Count==6 && samples.Select(x=>x.Provider).Distinct().Count()==4 &&
            Companion.GridSamples(new[]{"Gemini"},wall).All(s=>s.Provider=="Gemini") &&
            Companion.GridSamples(new string[0],wall).Count==0,"grid examples follow enabled providers including none");
        foreach(int width in new[]{320,480})foreach(int top in new[]{0,24}){
            int height=width==320?480:320;
            var cells=Enumerable.Range(0,6).Select(i=>SixGrid.Cell(i,width,height,top)).ToArray();
            Check(cells.Sum(c=>c.Width*c.Height)==width*(height-top) &&
                cells.All(c=>c.Width==160 && (top!=0 || c.Height==160) && c.Top>=top && c.Bottom<=height &&
                    c.Left>=0 && c.Right<=width && cells.Count(z=>z.IntersectsWith(c))==1),
                "six equal cells cover the display once at "+width+"px with "+top+"px reserved");
        }
        var completed=samples[0].Copy();completed.State="done";completed.Notice=Guid.NewGuid();
        var revised=Rows.Live(new[]{samples[5],completed,samples[2]},6,wall);
        Check(revised[2].Glyph==Glyphs.Done && revised[0].Source==samples[2] &&
            Rows.Notices(revised).Single()==completed.Notice,"newest activity first with current acknowledgments");
        var old=Sample(314,"busy",wall-43200000,rows[2].Title);
        var fresh=Sample(315,"idle",wall-1,rows[2].Title);
        var recent=Rows.Recent(new[]{old,fresh,samples[2],Sample(316,"busy",0),Sample(317,"busy",wall+300001)},wall);
        Check(recent.Count==2 && recent[0]==fresh && recent[1]==samples[2],"hide expired, missing and invalid times even for live sessions");
        old.Changed=wall;
        Check(Rows.Recent(new[]{old,fresh},wall+43199999).Single()==old,"new activity resurfaces until exactly twelve hours");
        using(var bitmap=new System.Drawing.Bitmap(160,160))
        using(var g=System.Drawing.Graphics.FromImage(bitmap))
        using(var titles=new GridTitles()){
            var token=string.Concat(Enumerable.Repeat("CustomerOrderService",6));
            var plan=titles.Prepare(g,0,token,142,85,1000);
            Check(plan.Pages.Length>1 && plan.PageAt(4999)==0 && plan.PageAt(5000)==1 &&
                plan.PageAt(1000+4000*plan.Pages.Length)==0 && string.Concat(plan.Pages.SelectMany(p=>p))==token &&
                plan.Pages.SelectMany(p=>p).All(line=>char.IsUpper(line[0])),
                "long identifiers retain every character across four-second pages with case-aware breaks");
            Check(titles.Prepare(g,0,token,142,85,9999)==plan &&
                titles.Prepare(g,0,token+"B",142,85,9900).Since==9900,"title cache holds the page clock until a name changes");
            titles.Clear();
            Check(titles.Prepare(g,0,token+"B",142,85,10000).Since==10000,"protected display clears all title plans");
            string unicode=string.Concat(Enumerable.Repeat("a\u0301\ud83d\ude80",26));
            var lines=titles.Prepare(g,1,unicode,140,75,0).Pages.SelectMany(p=>p).ToArray();
            Check(string.Concat(lines)==unicode && lines.All(l=>!char.IsLowSurrogate(l[0]) && l[0]!='\u0301'),
                "wrapped identifiers keep combining marks and surrogate pairs together");
        }
        var safe=samples.Select(s=>{var c=s.Copy();c.State="busy";return Rows.FromSession(c,wall);}).ToArray();
        using(var board=new Board())foreach(var theme in Theme.Stock.Where(t=>SixGrid.Supports(t.Scene))){
            var layout=Layout.Default();layout.RowCount=9;layout.Theme=theme;
            if(theme.Name=="Circuit"){
                var legacy=Layout.Import(layout.Export().Replace("Circuit","Horizon Grid").Replace("circuit","horizon-grid"));
                Check(legacy.Theme.Name=="Circuit" && legacy.Theme.Scene==theme.Scene && legacy.VisibleCount==6 &&
                    Theme.Stock.Any(t=>t.Name=="Horizon"),"older Horizon Grid presets open in Circuit while the landscape remains available");
                layout.GridPalette=GridColors.Original;
                using(var electric=board.Scene(safe,2,layout,when,1000,null)){
                    var lights=new HashSet<int>();
                    for(int i=0;i<6;i++)lights.Add(electric.GetPixel(9+160*(i%3),121+160*(i/3)).ToArgb());
                    Check(lights.Count==6,"each original Circuit square retains its color");
                }
                layout.GridPalette=GridColors.HighContrast;
            }
            var file="preview/"+theme.Name.Replace(" ","");
            Check(layout.VisibleCount==6 && layout.RowCount==9,theme.Name+" forces six while preserving the previous count");
            using(var image=board.Scene(rows,2,layout,when,1000,null)){
                image.Save(file+"-A.png");
                Check(image.GetPixel(163,50).R==255 && image.GetPixel(163,50).G>=148 && image.GetPixel(163,50).B<80,
                    theme.Name+" uses the intended attention color for a genuine request");
                using(var animated=board.Scene(rows,2,layout,when,1800,null))
                    Check(!WirePixels(image).SequenceEqual(WirePixels(animated)),theme.Name+" animates active tiles");
            }
            using(var image=board.Scene(extra,2,layout,when,1000,null))image.Save(file+"-Long.png");
            using(var image=board.Scene(rows,0,layout,when,1000,null))image.Save(file+"-Portrait.png");
            // Exercise the real RGB565 delta encoder without accessing the serial port.
            foreach(bool locked in new[]{false,true}){
                long costs=0;
                var wire=new FrameBuffer();
                for(int f=0;f<=24;f++){
                    long time=1000+f*125;
                    using(var image=board.Scene(safe,2,layout,when,time,null,locked?(long?)time:null)){
                        long size=wire.Send(image,f==0,(data,length)=>{});
                        if(f!=0)costs+=size;
                    }
                }
                Check(costs>0 && costs<300000,theme.Name+(locked?" lock":" active")+" simulated motion uses "+(costs/3)+" bytes/s at eight updates per second");
            }
            var menu=samples[1].Copy();menu.State="dialog";
            using(var image=board.Scene(new[]{Rows.FromSession(menu,wall)},2,layout,when,1000,null))
                Check(image.GetPixel(3,50).ToArgb()!=unchecked((int)0xffff9400),theme.Name+" distinguishes an open menu from an input request");
            using(var a=board.Scene(rows,2,layout,when,1000,null,null,true))
            using(var b=board.Scene(extra,2,layout,when,1000,null,null,true))
                Check(WirePixels(a).SequenceEqual(WirePixels(b)),theme.Name+" hides all six private titles");
            layout.StillTiles=true;
            var transfer=Preferences.Create();transfer.Layout=layout;
            var restored=PortableLayout.Parse(PortableLayout.Export(transfer)).Layout;
            Check(restored.VisibleCount==6 && restored.RowCount==9 && restored.StillTiles && restored.Theme.Scene==theme.Scene,
                theme.Name+" portable layout preserves motion and list settings");
            using(var a=board.Scene(rows,2,layout,when,1000,null))
            using(var b=board.Scene(rows,2,layout,when,1800,null))
                Check(WirePixels(a).SequenceEqual(WirePixels(b)),theme.Name+" can stop decorative motion");
            using(var a=board.Scene(safe,2,layout,when,1000,null,1000))
            using(var b=board.Scene(safe,2,layout,when,1000,null,10000)){
                a.Save(file+"-Lock.png");
                Check(!WirePixels(a).SequenceEqual(WirePixels(b)),theme.Name+" has both lock activities");
            }
            foreach(var widget in layout.Widgets)widget.Enabled=true;
            using(var image=board.Scene(extra,3,layout,when,1000,null)){
                image.Save(file+"-Widgets.png");
                using(var before=(System.Drawing.Bitmap)image.Clone()){
                    Companion.SampleMark(image,layout);
                    var cell=SixGrid.Cell(5,480,320,24);
                    var art=new System.Drawing.Rectangle(cell.Right-50,theme.Scene==SixGrid.Signal?cell.Bottom-25:cell.Top+3,48,21);
                    bool marked=!WirePixels(image).SequenceEqual(WirePixels(before));
                    using(var g=System.Drawing.Graphics.FromImage(before))g.DrawImage(image,art,art,System.Drawing.GraphicsUnit.Pixel);
                    Check(marked && WirePixels(image).SequenceEqual(WirePixels(before)),theme.Name+" USB sample label stays outside titles, states and timers");
                }
            }
        }
    }

    static void PrivacyRegression(){
        var x=Sample(71,"busy",0,"Customer one");
        var y=x.Copy();y.Title="A different customer";y.Project="Private";y.Provider="Codex";y.Tag="9999";
        var r=Rows.ForPanel(Rows.Live(new[]{x},6,1000),false,true);
        var q=Rows.ForPanel(Rows.Live(new[]{y},6,1000),false,true);
        Check(r.Select(z=>z.Title).SequenceEqual(q.Select(z=>z.Title)) && !r.Any(z=>z.Title==x.Title),
            "a locked screen must not reveal a real title");
        var same=x.Copy();same.Title="Changed title";
        using(var board=new Board())
        using(var before=board.Inspect(Rows.Live(new[]{x},6,1000),2,"A",true))
        using(var after=board.Inspect(Rows.Live(new[]{same},6,1000),2,"A",true))
            Check(Pixels(before).SequenceEqual(Pixels(after)),"Hide names redacts every inspection line");
        var six=Enumerable.Range(1,6).Select(i=>Sample(i,"busy",0)).ToList();
        var last=Sample(7,"waiting",0);
        six.Add(last);
        Check(Rows.Live(six,6,2)[0].Source==last,"a seventh session that needs attention goes to the top");
        var tracker=new Tracker();tracker.Update(six,1);tracker.RemoveDisabled(new[]{"Codex"});
        Check(tracker.Items.Count==0,"disabled sources disappear before the next poll");
    }
    static byte[] WirePixels(System.Drawing.Bitmap image){
        using(var stream=new MemoryStream()){
            new FrameBuffer().Send(image,true,(block,count)=>stream.Write(block,0,count));
            return stream.ToArray();
        }
    }

    static void PollRegression(){
        var blocked=new TaskCompletionSource<Reading>();
        int slowReads=0;
        var poller=new SessionPoller((name,folder)=>{
            if(name=="Gemini" && ++slowReads==1)return blocked.Task;
            var s=OtherSources.Entry(name,"local","Example","busy",50);
            return Task.FromResult(new Reading{Status="Ready",Items=new List<Session>{s}});
        });
        var enabled=new[]{"Gemini","Claude","Codex"};
        poller.Configure(enabled,null);
        poller.Poll(0);poller.Poll(200);
        Check(poller.Tracker.Items.Count==2 && !poller.Tracker.Items.Any(s=>s.Provider=="Gemini"),"a stalled reader does not block the others");
        poller.Configure(new[]{"Claude","Codex"},null);poller.Configure(enabled,null);
        blocked.SetResult(new Reading{Status="Old",Items=new List<Session>{OtherSources.Entry("Gemini","old","Old","busy",0)}});
        poller.Poll(300);
        Check(poller.Tracker.Items.Count==2 && poller.Status["Gemini"]!="Old","rapid source off/on drops in-flight results");
        poller.Poll(420);poller.Configure(enabled,@"C:\fixture");
        Check(poller.Tracker.Items.Count==2 && !poller.Tracker.Items.Any(s=>s.Provider=="Claude"),"changing Claude folder preserves other providers");
        poller.Configure(new string[0],null);
        Check(poller.Tracker.Items.Count==0 && poller.Status.Values.All(v=>v=="Off"),"all sources off immediately clears real records");
        var turn=OtherSources.Entry("Codex","x","Example","idle",1000);
        turn.TurnStart=10;turn.TurnOrdinal=1;turn.ConfirmedEnd=true;
        var tracker=new Tracker();
        tracker.Update(new[]{turn},1);
        Check(tracker.Notices==0,"a historic completed Codex turn cannot chime at startup");
        turn.TurnOrdinal=2;
        tracker.Update(new[]{turn},700);tracker.Update(new[]{turn},2200);
        Check(tracker.Notices==1 && tracker.Items[0].State=="done","a newly persisted short Codex turn between polls raises a completion");
        tracker.Acknowledge(new[]{tracker.Items[0].Notice});
        tracker.Interrupt();turn.TurnOrdinal=3;
        tracker.Update(new[]{turn},2300);tracker.Update(new[]{turn},4000);
        Check(tracker.Notices==0 && tracker.Items[0].State=="idle","short suspend cannot synthesize a completion");
    }

    // Only the test executable can create these sample databases.
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_open_v2(byte[] file,out IntPtr db,int flags,IntPtr vfs);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_exec(IntPtr db,byte[] sql,IntPtr callback,IntPtr context,IntPtr error);
    [DllImport("winsqlite3.dll",CallingConvention=CallingConvention.Cdecl)]
    static extern int sqlite3_close(IntPtr db);
    static void FixtureDb(string path,string sql){
        IntPtr db;
        if(File.Exists(path))throw new Exception("Fixture already exists");
        int rc=sqlite3_open_v2(System.Text.Encoding.UTF8.GetBytes(path+"\0"),out db,6,IntPtr.Zero);
        try{
            if(rc!=0 || sqlite3_exec(db,System.Text.Encoding.UTF8.GetBytes(sql+"\0"),IntPtr.Zero,IntPtr.Zero,IntPtr.Zero)!=0)
                throw new Exception("Cannot create fictional provider database");
        }finally{if(db!=IntPtr.Zero)sqlite3_close(db);}
    }

    static void DatabaseRegression(){
        const long now=1800000000000;
        var dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),"pip-db-"+Guid.NewGuid())).FullName;
        try{
            File.WriteAllText(Path.Combine(dir,"state_9.sqlite"),"old");
            FixtureDb(Path.Combine(dir,"state_10.sqlite"),"CREATE TABLE threads(id TEXT,name TEXT,updated_at INT,archived INT,source TEXT);"+
                "INSERT INTO threads VALUES ('a','Same',1800000000,0,'cli'),('b','Same',1799989100,0,'vscode'),('c','Old',1800000000,1,'cli'),('d','Hidden',1800000000,0,'exec');");
            FixtureDb(Path.Combine(dir,"thread_history_1.sqlite"),"CREATE TABLE thread_turns(thread_id TEXT,status TEXT,started_at INT,completed_at INT,rollout_ordinal INT);"+
                "WITH RECURSIVE seq(i) AS (SELECT 1 UNION ALL SELECT i+1 FROM seq WHERE i<600) INSERT INTO thread_turns SELECT 'a','completed',1799999900,1799999999,i FROM seq;"+
                "INSERT INTO thread_turns VALUES ('a','interrupted',1799999900,NULL,601),('b','waitingForUserInput',1799989100,NULL,1),('c','inProgress',1799999999,NULL,1),('d','inProgress',1799999999,NULL,1);");
            var list=OtherSources.Codex(dir,now);
            Check(list.Count==2 && list.Count(x=>x.State=="waiting")==1 && list.Count(x=>x.State=="stopped")==1,
                "Codex retains a three-hour prompt beside a 601-turn thread, skips archived and exec rows, resolves ties");
            Check(Rows.Live(list,6,now).Select(x=>x.Title).Distinct().Count()==2,"duplicate titles get distinguishing session codes");
            string bad=Directory.CreateDirectory(Path.Combine(dir,"antigravity")).FullName;
            string good=Directory.CreateDirectory(Path.Combine(dir,"antigravity-ide")).FullName;
            File.WriteAllText(Path.Combine(bad,"conversation_summaries.db"),"damaged database");
            FixtureDb(Path.Combine(good,"conversation_summaries.db"),"CREATE TABLE conversation_summaries(conversation_id TEXT,title TEXT,status TEXT,last_modified_time TEXT,killed INT,parent_conversation_id TEXT);"+
                "INSERT INTO conversation_summaries VALUES ('one','Sample','CASCADE_RUN_STATUS_RUNNING','2027-01-15T07:59:50Z',1,NULL),('two','Other','CASCADE_RUN_STATUS_RUNNING','2027-01-15T07:59:51Z',0,'one');");
            Check(OtherSources.Antigravity(dir,now).Single().State=="stopped","Antigravity isolates a damaged variant, a killed conversation and a child row");
            Check(!Directory.EnumerateFiles(dir,"*-wal",SearchOption.AllDirectories).Any() &&
                !Directory.EnumerateFiles(dir,"*-shm",SearchOption.AllDirectories).Any(),"closed fixture reads leave no WAL or SHM files");
        }finally{Directory.Delete(dir,true);}
    }

    static void PixelRegression(){
        var when=new DateTime(2026,12,18,16,30,0);
        var layout=Layout.Default();
        var first=Sample(99,"waiting",1000,"Private project");
        var second=Sample(103,"waiting",500,"Different client");
        second.Provider="Codex";second.Project="Other folder";
        var left=Rows.Live(new[]{first},6,2000);
        var right=Rows.Live(new[]{second},6,2000);
        int comparisons=0;
        using(var board=new Board()){
            foreach(var theme in Theme.Stock){
                layout.Theme=theme;
                var distinct=new List<byte[]>();
                foreach(var name in Inputs.Names){
                    var one=first.Copy();one.Provider=name;
                    using(var image=board.Scene(Rows.Live(new[]{one},6,2000),2,layout,when,2600,null)){
                        var pixels=WirePixels(image);
                        if(distinct.Any(x=>x.SequenceEqual(pixels)))throw new Exception("Missing "+name+" icon in "+theme.Name);
                        distinct.Add(pixels);
                    }
                }
                Check(distinct.Count==4,"four provider icons alter pixels in "+theme.Name);
                using(var a=board.Scene(left,2,layout,when,2500,null,500))
                using(var b=board.Scene(right,2,layout,when,2500,null,500))
                    Check(WirePixels(a).SequenceEqual(WirePixels(b)),theme.Name+" locked renderer rejects live metadata");
                foreach(var count in Rows.Choices)foreach(var angle in new[]{0,2})foreach(bool widgets in new[]{false,true}){
                    layout.RowCount=count;
                    foreach(var widget in layout.Widgets)widget.Enabled=widgets;
                    using(var a=board.Scene(left,angle,layout,when,2600,null,9000))
                    using(var b=board.Scene(right,angle,layout,when,2600,null,9000))
                        if(!WirePixels(a).SequenceEqual(WirePixels(b)))throw new Exception("Protected pixel mismatch "+theme.Name+" "+angle+" "+count);
                    comparisons++;
                }
            }
            var masked=first.Copy();masked.Title="New name";masked.Project="Another path";
            using(var a=board.Scene(left,2,layout,when,2500,null,null,true))
            using(var b=board.Scene(Rows.Live(new[]{masked},6,2000),2,layout,when,2500,null,null,true))
                Check(WirePixels(a).SequenceEqual(WirePixels(b)),"short codes do not change with private names");
            layout.Theme=Theme.Stock.Single(x=>x.Name=="Horizon");layout.RowCount=6;
            foreach(var widget in layout.Widgets)widget.Enabled=false;
            using(var image=board.Scene(Rows.Live(Companion.Samples(Inputs.Names,2000),6,2000),2,layout,when,2500,null,null,true))
                image.Save("preview/Hidden-Names.png");
            var changed=first.Copy();changed.Provider="Codex";
            using(var a=board.Inspect(left,2,"A",false))
            using(var b=board.Inspect(Rows.Live(new[]{changed},6,2000),2,"A",false))
                Check(!Pixels(a).SequenceEqual(Pixels(b)),"same title with different providers is distinguishable on PC");
        }
        Check(comparisons==Theme.Stock.Length*28,comparisons+" USB payload pairs match on the lock screen, "+Theme.Stock.Length+" themes, 4–10 rows, two sizes and widgets on/off");
    }

    static Session Live(int pid,string id,string state,long changed,long prompted=0){
        var s=Sample(pid,state,changed);
        s.Id=id;s.TurnStart=prompted;s.ConfirmedEnd=state=="idle" && prompted>0 && changed>=prompted;
        return s;
    }

    static void SignalChecks(){
        const long wall=1800000000000L, minute=60000;
        var layout=Layout.Default();
        // Order. One older finish and more working sessions than there are rows.
        var crowd=Enumerable.Range(1,5).Select(i=>Sample(i,"busy",wall-i*minute)).ToList();
        crowd.Add(Sample(9,"done",wall-20*minute));
        Func<Row[],string> tags=list=>string.Join(" ",list.Select(r=>r.Source.Tag));
        var rows=Companion.Listed(crowd,layout,wall,0);
        Check(tags(rows)=="1 2 3 4 9","working sessions can never push the latest finish off the panel");
        crowd.Add(Sample(10,"waiting",wall-60*minute));
        rows=Companion.Listed(crowd,layout,wall,0);
        Check(tags(rows)=="10 1 2 3 9","an old question still comes first");
        // Seven finishes, all newer than most of the work.
        var finishes=Enumerable.Range(1,7).Select(i=>Sample(i,"done",wall-i*minute)).ToList();
        finishes.AddRange(new[]{0,20,30,40}.Select((m,i)=>Sample(21+i,"busy",wall-m*minute)));
        rows=Companion.Listed(finishes,layout,wall,0);
        Check(tags(rows)=="21 1 22 23 24","a pile of finishes never hides work in progress, and the newest change is on top");
        Check(Focus.Pick(finishes,wall).Count==11,"sessions without a row still count as more");

        // Expiry.
        var overnight=Rows.Recent(new[]{Sample(1,"waiting",wall-20*60*minute),Sample(2,"busy",wall-13*60*minute)},wall);
        Check(Focus.Pick(overnight,wall).Single().Tag=="1","an unanswered question never expires, other old states still do");

        // Restart.
        var ended=Live(1,"s1","idle",wall-20*minute,wall-30*minute);
        var t=new Tracker(null,()=>wall);
        t.Update(new[]{ended,Live(2,"s2","idle",wall-minute),Live(3,"s3","idle",wall-3*60*minute,wall-4*60*minute)},1000);
        Check(t.Items.Single(s=>s.State=="done").Tag=="1" && t.Notices==0,
            "a restart quietly restores a recent finish, not an unused or old session");
        var folder=Path.Combine(Path.GetTempPath(),"pip-cleared-"+Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try{
            string file=Path.Combine(folder,"cleared.json");
            t=new Tracker(new ClearedTurns(file),()=>wall);
            t.Update(new[]{ended},1000);t.Acknowledge(t.Items.Select(s=>s.Notice));
            t=new Tracker(new ClearedTurns(file),()=>wall);
            t.Update(new[]{ended},1000);
            Check(t.Items.Single().State=="idle","a cleared finish stays cleared after a restart");
            string text=File.ReadAllText(file);
            Check(!text.Contains("s1") && !text.Contains(ended.Title) && !text.Contains(ended.Project),"the cleared list holds no session ID, title or folder");
            t=new Tracker(new ClearedTurns(file),()=>wall);
            t.Update(new[]{Live(1,"s1","idle",wall-minute,wall-2*minute)},1000);
            Check(t.Items.Single().State=="done","a later finish in a cleared session is restored");
            File.WriteAllText(file,"{bad");
            Check(!new ClearedTurns(file).Contains(ended),"a damaged cleared list is ignored");
            var record="{\"pid\":77,\"sessionId\":\"s7\",\"procStart\":\"5\",\"status\":\"idle\",\"name\":\"n\",\"cwd\":\"C:\\\\w\",\"statusUpdatedAt\":2000,\"promptedAt\":1000}";
            var reader=new SessionReader(folder,(pid,stamp)=>true);
            File.WriteAllText(Path.Combine(folder,"77.json"),record);
            var read=reader.Read().Single();
            Check(read.ConfirmedEnd && read.Id=="s7" && read.TurnStart==1000,"a Claude record shows that a prompted turn ended");
            File.WriteAllText(Path.Combine(folder,"77.json"),record.Replace(",\"promptedAt\":1000",""));
            Check(!reader.Read().Single().ConfirmedEnd,"a session that was only opened is not a finish");
            var working=record.Replace("\"idle\"","\"busy\"");
            File.WriteAllText(Path.Combine(folder,"77.json"),working.Replace("\"promptedAt\":1000","\"promptedAt\":3000"));
            long messaged=reader.Read().Single().Changed;
            File.WriteAllText(Path.Combine(folder,"77.json"),working);
            Check(messaged==3000 && reader.Read().Single().Changed==2000,"a message to a working session counts as its newest change");
        }finally{Directory.Delete(folder,true);}

        // Reopening.
        Func<Tracker> finished=()=>{
            var x=new Tracker(null,()=>wall);
            x.Update(new[]{Live(1,"s1","busy",wall-6*minute)},1000);
            x.Update(new[]{Live(1,"s1","idle",wall-5*minute)},1600);x.Update(new[]{Live(1,"s1","idle",wall-5*minute)},3000);
            return x;
        };
        t=finished();t.Update(new[]{Live(2,"s1","busy",wall)},3600);
        Check(t.Items.Single().State=="busy","a finished session reopened for more work has one row");
        t=finished();t.Update(new[]{Live(2,"s1","idle",wall)},60000);
        Check(t.Items.Single().State=="done" && t.Items[0].Changed==wall-5*minute && t.Notices==0,
            "reopening without a new turn keeps the finish and its time");
        t.Acknowledge(t.Items.Select(s=>s.Notice));
        Check(t.Items.Single().State=="idle","a finish carried into a new process can be cleared");
        t=new Tracker(null,()=>wall);t.Update(new[]{Live(1,"s1","busy",wall)},1000);
        for(long at=1600;at<9000;at+=650)t.Update(new[]{Live(2,"s1","idle",wall)},at);
        Check(t.Items.Single().State=="idle" && t.Notices==0,"closing a session mid-turn is not a finish");
        t=new Tracker(null,()=>wall);t.Update(new[]{Live(1,"s1","busy",wall),Live(2,"s1","busy",wall)},1000);
        Check(t.Items.Count==2,"two live windows on one session keep two rows");

        // Sound.
        t=new Tracker(null,()=>wall);
        t.Update(new[]{Live(1,"s1","waiting",wall-minute),Live(2,"s2","busy",wall)},1000);
        Check(t.Requests==0,"a question from before startup makes no sound");
        var asked=new[]{Live(1,"s1","waiting",wall-minute),Live(2,"s2","waiting",wall)};
        t.Update(asked,1650);int heard=t.Requests;t.Update(asked,2300);
        Check(heard==1 && t.Requests==0 && t.Notices==0,"a new question sounds exactly once");
        t.Update(new[]{asked[0],Live(2,"s2","busy",wall)},2950);t.Update(asked,3600);
        Check(t.Requests==1,"the next question in the same session sounds again");
        string state="busy";
        var poller=new SessionPoller((name,path)=>Task.FromResult(new Reading{Status="Ready",
            Items=new List<Session>{OtherSources.Entry(name,"q","Example",state,wall)}}));
        poller.Configure(new[]{"Claude","Codex"},null);
        poller.Poll(0);poller.Poll(100);state="waiting";poller.Poll(700);poller.Poll(800);heard=poller.Requests;poller.Poll(900);
        Check(heard==2 && poller.Requests==0,"questions from several tools reach the app once");
    }

    // Levels an alert goes through, sampled as often as the app draws.
    static List<int> Levels(Nudge n,IList<Session> items,int normal,long from,long to){
        var list=new List<int>();
        for(long t=from;t<to;t+=125)list.Add(n.At(items,normal,t).Level);
        return list;
    }
    static int Dips(List<int> levels){return levels.Where((v,i)=>i>0 && v<levels[i-1] && v<=20).Count();}

    static void NudgeChecks(){
        const long wall=1800000000000L, minute=60000;
        var question=Tool(1,"Claude","waiting",wall,"Refactor auth middleware");
        var finish=Tool(2,"Codex","done",wall,"Fix flaky checkout tests");finish.Notice=Guid.NewGuid();
        var work=Tool(3,"Claude","busy",wall-minute,"Draft release notes");
        var none=new List<Session>{work};

        var n=new Nudge();
        Check(Levels(n,none,20,0,60000).All(v=>v==20),"working sessions never touch the backlight");

        // A question.
        var asked=new List<Session>{question,work};
        n.Raise(new[]{question},1000);
        Check(n.At(asked,20,1000).Level==100 && n.At(asked,20,1000).Card==null,"a question lights the panel at once, before any repaint");
        Check(Dips(Levels(n,asked,20,1000,2000))==2 && n.At(asked,20,2000).Card==question,"two flashes, then the question fills the panel");
        Check(Levels(n,asked,20,2000,5000).All(v=>v==100) && Dips(Levels(n,asked,20,5000,6250))==2,"it flashes again after the card is painted");
        Check(n.At(asked,20,12900).Card==question && n.At(asked,20,13000).Card==null && n.At(asked,20,13000).Level==100,
            "the list returns after twelve seconds and stays bright");
        Check(Levels(n,asked,20,13000,31000).All(v=>v==100) && Dips(Levels(n,asked,20,31000,32250))==2 && n.At(asked,20,32500).Card==null,
            "an open question flashes again every 30 seconds");
        var later=Levels(n,asked,20,32500,15*minute);
        Check(Dips(later.Take(later.Count/2).ToList())>20 && Levels(n,asked,20,15*minute,20*minute).All(v=>v==100),
            "reminders stop after ten minutes, the brightness stays");
        Check(n.At(none,20,20*minute).Level==20,"an answer restores the normal brightness");
        n=new Nudge();n.Raise(new[]{question},0);n.At(asked,20,3000);
        Check(n.At(none,20,3125).Card==null && n.At(none,20,3125).Level==20,"answering takes the card away immediately");

        // A finish.
        var ended=new List<Session>{finish,work};
        n=new Nudge();n.Raise(new[]{finish},0);
        Check(Dips(Levels(n,ended,20,0,1000))==2 && n.At(ended,20,1000).Card==finish && n.At(ended,20,1000).Level==100,"a finish flashes and fills the panel too");
        Check(n.At(ended,20,7000).Card==null && Levels(n,ended,20,7000,5*minute).All(v=>v==20),"a finish is announced once, then the panel calms down");
        n=new Nudge();n.Raise(new[]{finish},0);n.At(ended,20,2000);
        Check(n.At(none,20,2125).Card==null,"clearing a finish takes its card away");

        // Both.
        var both=new List<Session>{question,finish,work};
        n=new Nudge();n.Raise(new[]{finish,question},0);
        Check(n.At(both,20,1000).Card==question && n.At(both,20,12000).Card==null && n.At(both,20,13000).Card==finish,"a question goes first, the finish follows it");
        n=new Nudge();n.Raise(new[]{question},0);n.At(both,20,2000);n.Raise(new[]{finish},2000);
        Check(n.At(both,20,3000).Card==question,"a finish cannot replace a question");

        // Limits.
        n=new Nudge();
        var busy=new List<int>();
        for(long t=0;t<2*minute;t+=125){
            if(t%375==0)n.Raise(new[]{question},t);
            busy.Add(n.At(asked,100,t).Level);
        }
        n=new Nudge();n.Raise(new[]{question},0);
        var full=Levels(n,asked,100,0,2*minute);
        foreach(var run in new[]{busy,full})
            Check(Enumerable.Range(0,run.Count-8).All(i=>Dips(run.Skip(i).Take(8).ToList())<=3),"never more than three flashes in any second");
        Check(Dips(full)>=4 && full.Min()==20,"a panel already at full brightness dips instead");
        n=new Nudge();
        Check(Dips(Levels(n,asked,20,0,1000))==2,"a question that was already open flashes when the app starts or unlocks");
        n.Clear();
        Check(n.At(none,20,1000).Level==20,"nothing is left over after a reset");

        // Source of the events.
        var t2=new Tracker(null,()=>wall);
        t2.Update(new[]{Live(1,"s1","busy",wall),Live(2,"s2","idle",wall-minute,wall-2*minute)},1000);
        Check(t2.Raised.Count==0 && t2.Items.Any(s=>s.State=="done"),"a finish restored at startup raises no alert");
        t2.Update(new[]{Live(1,"s1","idle",wall)},1600);t2.Update(new[]{Live(1,"s1","idle",wall)},3000);
        var raised=t2.Raised.Single();
        Check(raised.State=="done" && t2.Items.Any(s=>s.Key==raised.Key && s.Notice==raised.Notice && s.State=="done"),"an alert points at the finish on the panel");
        t2.Update(new[]{Live(1,"s1","idle",wall)},3650);
        Check(t2.Raised.Count==0,"each finish is raised once");

        // Picture.
        var layout=Layout.Default();
        var when=new DateTime(2026,12,21,15,0,0);
        Func<Session,Row[]> row=s=>new[]{Rows.FromSession(s,wall)};
        using(var board=new Board())
        using(var ask=board.Scene(row(question),2,layout,when,0,null,null,false,3,true))
        using(var done=board.Scene(row(finish),2,layout,when,0,null,null,false,3,true))
        using(var tall=board.Scene(row(question),0,layout,when,0,null,null,false,3,true)){
            ask.Save("preview/Focus-Alert-Input.png");done.Save("preview/Focus-Alert-Done.png");tall.Save("preview/Focus-Alert-Portrait.png");
            Func<System.Drawing.Bitmap,int,bool> edges=(b,rgb)=>new[]{b.GetPixel(0,0),b.GetPixel(b.Width-1,0),b.GetPixel(0,b.Height-1),b.GetPixel(b.Width-1,b.Height-1)}
                .All(c=>(c.ToArgb()&0xffffff)==rgb);
            Check(edges(ask,0xff9f1c) && edges(tall,0xff9f1c) && edges(done,0x3ddc97),"an alert colors the whole panel, orange for a question and green for a finish");
            using(var moved=board.Scene(row(question),2,layout,when.AddMinutes(9),7777,null,null,false,0,true))
                Check(WirePixels(moved).SequenceEqual(WirePixels(ask)),"an alert card stands still, so the link is free for the backlight");
            var renamed=question.Copy();renamed.Title="Something private";
            using(var a=board.Scene(row(question),2,layout,when,0,null,null,true,0,true))
            using(var b=board.Scene(row(renamed),2,layout,when,0,null,null,true,0,true))
                Check(WirePixels(a).SequenceEqual(WirePixels(b)),"hidden names stay hidden on an alert too");
            foreach(var locked in new long?[]{500})
                using(var a=board.Scene(row(question),2,layout,when,0,null,locked,false,0,true))
                using(var b=board.Scene(row(question),2,layout,when,0,null,locked))
                    Check(WirePixels(a).SequenceEqual(WirePixels(b)),"the lock screen never shows an alert card");
        }
        var prefs=Preferences.Create();
        Check(!prefs.NoFlash && !Json.Write(prefs).Contains("NoFlash"),"alerts are on by default and for older settings files");
    }

    // A turn that left a test run behind is not finished.
    static void BackgroundChecks(){
        const long wall=1800000000000L, second=10000000;
        Check(Jobs.Counts(100*second,10*second,200*second) && !Jobs.Counts(12*second,10*second,200*second),"a command counts, a helper started with the session does not");
        Check(Jobs.Counts(100*second,10*second,3690*second) && !Jobs.Counts(100*second,10*second,3701*second),"a command older than an hour is a server and no longer counts");
        Check(!Jobs.Counts(0,10*second,20*second) && !Jobs.Counts(100*second,0,200*second),"unreadable processes never count");
        int own=System.Diagnostics.Process.GetCurrentProcess().Id;
        var start=new System.Diagnostics.ProcessStartInfo("cmd.exe","/c pause"){UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,CreateNoWindow=true};
        using(var shell=System.Diagnostics.Process.Start(start)){
            Check(Jobs.Running()[own].Contains(shell.Id) && SessionReader.Started(shell.Id)>SessionReader.Started(own),"a running shell is found under the process that started it");
            shell.StandardInput.Close();
            if(!shell.WaitForExit(5000)){shell.Kill();shell.WaitForExit();}
            Check(!Jobs.Running()[own].Contains(shell.Id),"it is gone when the command ends");
        }

        var folder=Path.Combine(Path.GetTempPath(),"pip-jobs-"+Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try{
            Action<string> record=status=>File.WriteAllText(Path.Combine(folder,"77.json"),
                "{\"pid\":77,\"sessionId\":\"s7\",\"procStart\":\"5\",\"status\":\""+status+"\",\"name\":\"n\",\"cwd\":\"C:\\\\w\",\"statusUpdatedAt\":2000,\"promptedAt\":1000}");
            int looks=0;bool running=true;
            Func<Session> read=()=>new SessionReader(folder,(pid,stamp)=>true,()=>{looks++;return pid=>running && pid==77;}).Read().Single();
            record("idle");
            var s=read();
            Check(s.State=="busy" && s.Background && !s.ConfirmedEnd,"an idle session with a command still running is working");
            running=false;s=read();
            Check(s.State=="idle" && !s.Background && s.ConfirmedEnd,"without one it is idle");
            looks=0;running=true;record("busy");s=read();
            Check(s.State=="busy" && !s.Background && looks==0,"a busy session needs no look at the process list");
            record("waiting");
            Check(read().State=="waiting","a question still counts as a question while a command runs");
        }finally{Directory.Delete(folder,true);}

        Func<string,bool,Session> at=(state,background)=>{var s=Live(1,"s1",state,wall);s.Background=background;return s;};
        var t=new Tracker(null,()=>wall);
        long now=1000;
        Func<Session,int,int> run=(s,ms)=>{int n=0;for(long end=now+ms;now<end;now+=650){t.Update(new[]{s},now);n+=t.Notices;}return n;};
        run(at("busy",false),2000);
        Check(run(at("busy",true),25*60000)==0 && t.Items.Single().State=="busy","a background test run keeps its session working, however quiet it is");
        Check(run(at("idle",false),4000)==0 && t.Items.Single().State=="busy","the end of the command alone is not a finish");
        Check(run(at("busy",false),30000)==0 && t.Items.Single().State=="busy","Claude picking the result up is not a finish either");
        Check(run(at("idle",false),4000)==1 && t.Items.Single().State=="done","the turn after it finishes normally, once");
        run(at("busy",true),5000);
        Check(run(at("idle",false),9000)==0 && run(at("idle",false),3000)==1,"a command nobody picks up counts as finished after ten seconds");
    }

    static void TrackingRegression(){
        var many=Enumerable.Range(1,8).Select(i=>Sample(i,"busy",0)).ToList();
        var t=new Tracker();
        t.Update(many,0);
        foreach(var s in many)s.State="idle";
        t.Update(many,500);t.Update(many,1800);
        var shown=Rows.Notices(Rows.Live(t.Items,6,1800));
        Check(t.Notices==8 && shown.Distinct().Count()==6,"six distinct displayed notices after eight simultaneous finishes");
        t.Acknowledge(shown);
        Check(t.Items.Count(s=>s.State=="done")==2,"clear shown leaves both unseen completions intact");
        t.Acknowledge(Rows.Notices(Rows.Live(Companion.Samples(Inputs.Names,1800),6,1800)));
        Check(t.Items.Count(s=>s.State=="done")==2,"a sample cannot clear a real turn");
        many[0].State="busy";t.Update(many,2000);
        many[0].State="idle";t.Update(many,2600);t.Update(many,4000);
        t.Acknowledge(shown);
        Check(t.Items.Count(s=>s.State=="done")==3,"a stale click cannot acknowledge a new turn on the same thread");
        t.Update(new Session[0],10000);
        Check(t.Items.Count==3,"existing completion alerts survive a source outage");
        t.Update(new Session[0],1900000);
        Check(t.Items.Count==3,"a finish outlives its closed window for more than half an hour");
        t.Update(new Session[0],7300000);
        Check(t.Items.Count==0,"orphaned notices have a bounded lifetime of two hours");
        t=new Tracker();
        var one=new[]{Sample(1,"busy",0)};
        t.Update(one,2000000);one[0].State="idle";t.Update(one,2000300);
        t.Update(new Session[0],2000800);t.Update(one,2001800);
        Check(t.Notices==0 && t.Items.Single().State=="busy","a missing poll breaks the idle debounce");
        t.Update(one,2003300);
        Check(t.Notices==1,"continuous idle following a missed poll completes once");
        one[0].State="busy";t.Update(one,2004000);
        one[0].State="idle";t.Update(one,2050000);t.Update(one,2052000);
        Check(t.Notices==0 && t.Items[0].State=="idle","no invented completion after a suspend gap");
        many.Add(Sample(80,"busy",0));
        foreach(var s in many)s.State="busy";
        many.Add(Sample(91,"dialog",0));many.Add(Sample(92,"stopped",0));many.Add(Sample(93,"unknown",0));
        t.Update(many,2060000);
        var top=Rows.Live(t.Items,6,0);
        Check(top.Count(x=>x.Glyph==Glyphs.Stopped || x.Glyph==Glyphs.Paused || x.Glyph==Glyphs.Unknown)==3,"menu, stopped and unknown take priority over busy rows");
        Check(!LocalFiles.Allowed(@"\\unreachable.invalid\share\file") && !LocalFiles.Allowed(@"\\?\C:\file") &&
            !LocalFiles.Allowed("C:relative") && !LocalFiles.Allowed(@"C:\data:stream") && !LocalFiles.Allowed("../local"),
            "UNC, device, stream and relative paths rejected before filesystem probes");
        var prefs=Preferences.Create();prefs.MaskPanel=true;prefs.Sources=Inputs.Names;
        prefs.Folder=@"C:\fixture\private";prefs.City=new Place{Name="Fixture City",Lat=1.5,Lon=1.0};
        prefs.Layout.Find("Weather").Enabled=true;prefs.Layout.RowCount=9;prefs.Brightness=68;
        var portable=PortableLayout.Export(prefs);
        var other=Preferences.Create();
        PortableLayout.Parse(portable).Apply(other);
        Check(!portable.Contains("private") && !portable.Contains("Fixture City") && !portable.Contains("Gemini") &&
            !portable.Contains("MaskPanel") && !other.Layout.Find("Weather").Enabled &&
            !other.MaskPanel && other.Layout.RowCount==9 && other.Brightness==68 && !other.Sources.Contains("Gemini"),
            "portable files carry display choices only");
        bool rejected=false;
        try{PortableLayout.Parse(Json.Write(prefs));}catch(Exception){rejected=true;}
        Check(rejected,"legacy full profiles cannot be silently imported");
        var malicious=portable.Replace("\"Enabled\":false","\"Enabled\":true").Insert(1,"\"MaskPanel\":true,\"Sources\":[\"Gemini\"],");
        PortableLayout.Parse(malicious).Apply(other);
        Check(!other.MaskPanel && !other.Sources.Contains("Gemini") && !other.Layout.Find("Weather").Enabled,"sidecars cannot opt into providers, weather or name settings");
        var root=Path.Combine(Path.GetTempPath(),"pip-fixture-"+Guid.NewGuid());
        var a=Directory.CreateDirectory(Path.Combine(root,"tmp","a","chats")).FullName;
        var b=Directory.CreateDirectory(Path.Combine(root,"tmp","b","chats")).FullName;
        try{
            File.WriteAllText(Path.Combine(a,"session-aa.jsonl"),"{\"type\":\"user\"}\n");
            File.WriteAllText(Path.Combine(b,"session-aa.jsonl"),"{\"type\":\"gemini\"}\n");
            File.WriteAllText(Path.Combine(a,"session-big.jsonl"),"{\"type\":\"user\",\"text\":\""+new string('x',64500)+"\"}\n");
            File.WriteAllText(Path.Combine(a,"session-malformed.jsonl"),"{\"type\":\"gemini\"}\n{\"type\":");
            File.WriteAllText(Path.Combine(a,"session-null.json"),"{\"messages\":[null]}");
            var list=OtherSources.Gemini(root,DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Check(list.Count==5 && list.Select(s=>s.Key).Distinct().Count()==5 && list.Count(s=>s.State=="idle")==1 &&
                list.Any(s=>s.State=="busy") && list.Count(s=>s.State=="unknown")>=2,
                "Gemini isolates malformed, partial, null and long events and retains same-named sessions in different projects");
        }finally{Directory.Delete(root,true);}
    }

    static void ModeChecks(){
        var prefs=Preferences.Create();
        long wall=1800000000000L;
        var sample=Companion.Samples(Inputs.Names,wall);
        DateTime clock=new DateTime(2026,12,18,14,42,0);
        using(var board=new Board()){
            foreach(var scene in Theme.Stock)foreach(var rotation in new[]{0,2}){
                prefs.Layout.Theme=scene;
                using(var live=board.Scene(Rows.Live(sample,6,wall),rotation,prefs.Layout,clock,1000,null))
                using(var none=board.Scene(new Row[0],rotation,prefs.Layout,clock,1000,null)){
                    Check(!Pixels(live).SequenceEqual(Pixels(none)),scene.Name+" "+live.Width+" draws its sessions");
                    if(rotation==2)live.Save("preview/"+scene.Name.Replace(" ","")+".png");
                }
            }
            prefs.Layout.Theme=Theme.Stock.Single(x=>x.Scene==River.Scene);
            foreach(var hour in new[]{17,21})
                using(var a=board.Scene(Rows.Live(sample,6,wall),2,prefs.Layout,new DateTime(2026,12,18,hour,30,0),700,null))a.Save("preview/Drava-"+hour+".png");
            using(var overlay=board.Inspect(Rows.Live(sample,6,wall),2,"Your sessions",false))overlay.Save("preview/Inspect.png");
        }
        var tracking=new Tracker();
        tracking.Update(new[]{Sample(12,"busy",0)},10);
        tracking.Update(new[]{Sample(12,"stopped",0)},500);
        tracking.Update(new[]{Sample(12,"idle",0)},700);
        tracking.Update(new[]{Sample(12,"idle",0)},3100);
        Check(tracking.Items.First().Previous=="stopped" && tracking.Notices==0,"inspection shows last state and interrupted work never triggers a false completion");
        Check(Rows.Clock(0)=="0s" && Rows.Clock(59999)=="59s" && Rows.Clock(60000)=="1m" && Rows.Clock(7200000)=="2h" && Rows.Clock(4L*86400000)=="4d","timer column formatting");
    }

    static byte[] Pixels(System.Drawing.Bitmap bmp){
        using(var m=new MemoryStream()){bmp.Save(m,System.Drawing.Imaging.ImageFormat.Png);return m.ToArray();}
    }
    static void LiteChecks(){
        var defaults=Preferences.Create();
        var layout=defaults.Layout;
        var clock=new DateTime(2026,12,18,14,42,0);
        Check(!defaults.MaskPanel && Board.Widgets(layout,clock,null).Count==0,"default shows names, no time, date or network");
        long wall=1800000000000L;
        var samples=Companion.Samples(Inputs.Names,wall);
        using(var board=new Board()) {
            var rows=Rows.Live(samples,6,wall);
            for(int j=0;j<Theme.Stock.Length;j++){
                layout.Theme=Theme.Stock[j];
                bool isStatic=layout.Theme.Scene==Board.ProScene;
                if(isStatic){
                    using(var a=board.Scene(rows,2,layout,clock,1000,null))
                    using(var b=board.Scene(rows,2,layout,clock,1375,null))
                        Check(Pixels(a).SequenceEqual(Pixels(b)),layout.Theme.Name+" stays completely static with zero animations");
                    continue;
                }
                int acts=layout.IsGrid||layout.IsFocus||layout.Theme.Scene==Crew.Scene||layout.Theme.Scene==Board.MinimalScene||layout.Theme.Scene==River.Scene?1:4;
                for(int i=1;i<=acts;i++){
                    layout.Activity=Layout.Animations[i];
                    using(var a=board.Scene(rows,2,layout,clock,1000,null))
                    using(var b=board.Scene(rows,2,layout,clock,1375,null)){
                        a.Save("preview/"+layout.Theme.Name.Replace(" ","")+"-"+layout.Activity+".png");
                        Check(!Pixels(a).SequenceEqual(Pixels(b)),layout.Theme.Name+" animates "+layout.Activity);
                    }
                }
            }
            layout.Activity="Shuffle";layout.Theme=Theme.Stock[0];
            layout.Find("Clock").Enabled=layout.Find("Weather").Enabled=layout.Find("Date").Enabled=true;
            layout.Widgets.Reverse();
            var weather=Weather.Parse("{\"current\":{\"temperature_2m\":16.2,\"weather_code\":2}}");
            Check(Board.Widgets(layout,clock,weather).SequenceEqual(new[]{"16°C Cloudy","Fri 18 Dec","14:42"}),"widget ordering with weather");
            using(var p=board.Scene(Rows.Live(samples,10,wall),0,layout,clock,0,weather))p.Save("preview/Portrait.png");
            using(var p=board.Scene(rows,2,layout,clock,2000,weather))p.Save("preview/Widgets.png");
            layout.RowCount=10;
            using(var p=board.Scene(Rows.Live(samples,10,wall),2,layout,clock,2000,null))p.Save("preview/Rows-10.png");
            layout.RowCount=4;
            using(var p=board.Scene(Rows.Live(samples,4,wall),2,layout,clock,2000,null))p.Save("preview/Rows-4.png");
            layout.RowCount=6;
        }
        Check(!Layout.Import(Json.Write(layout)).Find("Weather").Enabled && !Layout.Import(layout.Export()).Find("Weather").Enabled,"import never switches on the network");
        bool rejected=false;
        try{Layout.Import(layout.Export().Replace("Weather","UnknownWidget"));}catch(InvalidDataException){rejected=true;}
        Check(rejected,"bad layout is rejected");
        var dir=Path.Combine(Path.GetTempPath(),"pip-lite-"+Guid.NewGuid());
        Directory.CreateDirectory(dir);
        try {
            var path=Path.Combine(dir,"settings.json");
            string warning;
            Check(defaults.Save(path) && Preferences.Load(path,out warning).Layout.Find("Clock").Enabled,"per-account settings persist");
            var saved=Preferences.Load(path,out warning);
            Check(!saved.NeedsUpgrade && warning==null,"saved settings load again unchanged");
            File.WriteAllText(path,Json.Write(defaults).Insert(1,"\"Unknown\":\"x\","));
            Check(Preferences.Load(path,out warning).Layout.Find("Clock").Enabled && warning==null,"settings from another version keep what this one understands");
            File.WriteAllText(path,"{bad");
            Check(Preferences.Load(path,out warning).Sources.Length==0 && warning!=null && File.ReadAllText(path)=="{bad","broken preferences fail closed without overwrite");
            File.WriteAllText(path,"{\"messages\":[{\"type\":\"user\"},{\"type\":\"gemini\"}]}");
            Check(OtherSources.GeminiFile(path)=="idle","Gemini legacy JSON detected");
            File.WriteAllText(path+"l","{\"type\":\"user\"}\n{\"type\":\"gemini\",\"toolCalls\":[{\"status\":\"awaiting_approval\"}]}\n");
            Check(OtherSources.GeminiFile(path+"l")=="waiting","Gemini JSONL tool request");
            File.AppendAllText(path+"l","{\"type\":\"gemini\"}\n{\"$set\":{\"summary\":\"ignore\"}}\n");
            Check(OtherSources.GeminiFile(path+"l")=="idle","Gemini final reply with metadata");
        } finally {Directory.Delete(dir,true);}
        Check(OtherSources.CodexState("completed")=="idle" && OtherSources.CodexState("failed")=="stopped" && OtherSources.GravityState("CASCADE_RUN_STATUS_WAITING_FOR_USER","0")=="waiting","errors and input requests distinguished");
        var multi=new Tracker();
        var set=Companion.Samples(Inputs.Names,1).Take(4).ToList();
        foreach(var s in set)s.State="busy";
        multi.Update(set,1);
        set[1].State="idle";set[2].State="stopped";set[3].State="waiting";
        multi.Update(set,650);multi.Update(set,2700);
        Check(multi.Notices==1 && multi.Items.Single(s=>s.Provider=="Codex").State=="done","only completed turn from mixed providers alerts");
        multi.Update(set,2200000);
        Check(multi.Items.Single(s=>s.Provider=="Codex").State=="done","completion persists until acknowledged");
        multi.Acknowledge(Rows.Notices(Rows.Live(multi.Items,6,2200000)));multi.Update(set,2200500);
        Check(multi.Items.Single(s=>s.Provider=="Codex").State=="idle" && multi.Notices==0,"acknowledge without affecting other sources");
        multi.RemoveDisabled(new[]{"Codex"});multi.Update(set.Where(s=>s.Provider=="Codex"),2200600);
        Check(multi.Items.Count==1 && multi.Items[0].Provider=="Codex","source removal bypasses transient read grace");
        var ws=Weather.Parse("{\"current\":{\"temperature_2m\":0,\"weather_code\":71}}");
        Check(ws.Describe(true)=="32°F Snow","weather unit conversion and condition");
    }
}
