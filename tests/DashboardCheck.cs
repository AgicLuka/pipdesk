using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PipDesk;

static class DashboardCheck
{
    static int checks;
    static void Check(bool success,string task){
        if(!success)throw new Exception(task);Console.WriteLine("OK  "+task);checks++;
    }
    static void Click(ButtonBase element){element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));}
    static void Capture(Dashboard d,string name,int w=1044,int h=667){
        var root=(FrameworkElement)d.View.Content;
        d.View.Width=w+16;d.View.Height=h+39;
        root.Width=w;root.Height=h;
        root.Measure(new Size(w,h));root.Arrange(new Rect(0,0,w,h));root.UpdateLayout();
        var image=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);
        image.Render(root);
        var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
        using(var file=File.Create("preview/"+name+".png"))encoder.Save(file);
    }
    [STAThread]static void Main(){
        var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
        for(int pass=0;pass<2;pass++){
            var prefs=Preferences.Create();prefs.Sources=Inputs.Names.ToArray();
            using(var weather=new Weather())
            using(var board=new Board()){
                var d=new Dashboard(prefs,weather);
                d.View.ShowActivated=false;d.View.ShowInTaskbar=false;d.View.Opacity=0;d.View.Show();
                using(var windows=new WindowsState(v=>{},v=>{})){
                    windows.Attach(System.Windows.Interop.HwndSource.FromHwnd(new System.Windows.Interop.WindowInteropHelper(d.View).Handle));
                    Check(windows.Registered && WindowsState.IsLocked().HasValue,"Windows session registration and initial state query");
                    Console.WriteLine("Current Windows session lock flag: "+windows.Locked);
                    windows.Dispose();Check(!windows.Registered,"session listener detached");
                }
                var status=new Dictionary<string,string>{{"Codex","2 recent"},{"Claude","3 local"},{"Gemini","1 recent · estimated"},{"Antigravity","No local data"}};
                long wall=1800000000000L;var sample=Companion.Samples(prefs.Sources,wall);
                var demo=d.Get<CheckBox>("Demo");demo.IsChecked=true;Click(demo);
                using(var pic=board.Scene(Rows.Live(sample,6,wall),2,prefs.Layout,DateTime.Now,1234,null))d.Render(pic,"Sample preview",status,0,0);
                Capture(d,"Dashboard");
                using(var pic=board.Scene(Rows.Live(sample,6,wall),2,prefs.Layout,DateTime.Now,1234,null)){
                    d.Render(pic,"Sample preview",status,0,0);pic.Save("preview/MultiSource.png");
                }
                d.Get<RadioButton>("NavSources").IsChecked=true;
                Capture(d,"Sources");
                Check(d.Get<UniformGrid>("KeyLegend").Visibility==Visibility.Collapsed && d.Get<TextBlock>("Key0").Text=="","no idle dashboard legend or key");
                var cli=(CheckBox)((DockPanel)d.Get<StackPanel>("SourceChoices").Children[1]).Children[0];
                cli.IsChecked=false;Click(cli);
                Check(!prefs.Sources.Contains("Codex") && Companion.Samples(prefs.Sources,wall).All(s=>s.Provider!="Codex"),"provider switch filters samples");
                d.Get<RadioButton>("NavWidgets").IsChecked=true;
                var widgets=d.Get<StackPanel>("WidgetChoices");
                foreach(DockPanel panel in widgets.Children){
                    var box=(CheckBox)panel.Children[2];box.IsChecked=true;Click(box);
                }
                Click((Button)((DockPanel)widgets.Children[0]).Children[0]);
                Check(prefs.Layout.Widgets[1].Id=="Clock" && prefs.Layout.Widgets.All(w=>w.Enabled),"widget toggles and ordering");
                Capture(d,"WidgetsTab");
                d.Get<RadioButton>("NavDevice").IsChecked=true;
                d.Get<ComboBox>("Orient").SelectedIndex=3;d.Get<Slider>("Brightness").Value=55;
                Check(prefs.Rotation==3 && prefs.Brightness==55,"brightness and orientation");
                Capture(d,"DeviceTab");
                var flash=d.Get<CheckBox>("Flash");
                Check(flash.IsChecked==true && !prefs.NoFlash,"alerts start switched on");
                flash.IsChecked=false;Click(flash);
                Check(prefs.NoFlash,"alerts can be switched off");
                flash.IsChecked=true;Click(flash);
                Check(!prefs.NoFlash,"alerts can be switched back on");
                using(var tray=new System.Windows.Forms.ToolStripMenuItem()){
                    Guid cleared=Guid.Empty;
                    var items=Companion.Samples(Inputs.Names,wall);
                    items[0].Notice=Guid.NewGuid();
                    Companion.SessionMenu(tray.DropDownItems,items,prefs,false,ids=>cleared=ids.Single());
                    tray.DropDownItems[0].PerformClick();
                    Check(cleared==items[0].Notice,"session menu clears only the indicated turn");
                    var options=Preferences.Create();                    Companion.SessionMenu(tray.DropDownItems,items,options,false,ids=>{});
                    Check(tray.DropDownItems[0].Text.Contains(items[0].Title),"the tray lists session names");
                    options.MaskPanel=true;
                    Companion.SessionMenu(tray.DropDownItems,items,options,false,ids=>{});
                    Check(!tray.DropDownItems[0].Text.Contains(items[0].Title),"hidden names stay hidden in the tray");
                    var group=Enumerable.Range(0,40).Select(i=>items[i%items.Count]).ToList();
                    Companion.SessionMenu(tray.DropDownItems,group,options,false,ids=>{});
                    Check(tray.DropDownItems.Count==3 && tray.DropDownItems.Cast<System.Windows.Forms.ToolStripMenuItem>()
                        .Sum(x=>x.DropDownItems.Count)==40,"all 40 sessions are reachable even with six USB rows");
                    Companion.SessionMenu(tray.DropDownItems,null,options,false,ids=>{});
                    Check(tray.DropDownItems.Count==1 && !tray.DropDownItems[0].Enabled,"empty tray state drops all prior snapshots");
                }
                int requests=0;d.Redraw=()=>requests++;
                Click(d.Get<Button>("Redraw"));
                Check(requests==1 && prefs.Rotation==3 && prefs.Brightness==55,"redraw without changing orientation or brightness");
                d.Get<ComboBox>("Activity").SelectedItem=CompanionArt.LockLoop;
                Check(prefs.Layout.Activity==CompanionArt.LockLoop,"lock animation is also available for preview");
                var portable=d.Get<CheckBox>("Portable");
                Check(portable.IsChecked==prefs.CarryLayout,"portable setting reflects the validated layout only");
                var mask=d.Get<CheckBox>("MaskPanel");mask.IsChecked=true;Click(mask);
                Check(prefs.MaskPanel && !prefs.HideTitles,"names can be hidden on the screen");
                var hide=d.Get<CheckBox>("Titles");hide.IsChecked=true;Click(hide);
                Check(prefs.MaskPanel && prefs.HideTitles,"PC inspection hiding is independently configurable");
                d.Protect();
                Check(d.Get<Image>("Panel").Source==null && !d.Peeking,"lock immediately clears preview and inspection");
                var count=d.Get<ComboBox>("RowCount");
                Check(prefs.Layout.Theme.Name=="Focus" && prefs.Layout.VisibleCount==Focus.Most && !count.IsEnabled &&
                    d.Get<TextBlock>("GridCountNote").Visibility==Visibility.Visible && d.Get<ComboBox>("Activity").Visibility==Visibility.Collapsed,
                    "Focus is the default and sizes its own rows");
                Click((Button)d.Get<UniformGrid>("ThemeChoices").Children[1]);
                Check(prefs.Layout.Theme.Name=="Slavic Crew" && count.IsEnabled,"list themes keep a chosen session count");
                count.SelectedItem=8;
                Check(prefs.Layout.RowCount==8,"session count changes the rows");
                count.SelectedItem=6;
                d.Get<RadioButton>("NavScene").IsChecked=true;
                d.Get<RadioButton>("NavDevice").IsChecked=true;
                Capture(d,"Compact",814,557);
                d.EndDemo();
                var themes=d.Get<UniformGrid>("ThemeChoices");
                Click((Button)themes.Children[2]);
                Check(prefs.Layout.Theme.Name=="Executive","select the Executive theme");
                Click((Button)themes.Children[3]);
                Check(prefs.Layout.Theme.Name=="Minimal","select the Minimal theme");
                Click((Button)themes.Children[7]);
                Check(prefs.Layout.Theme.Name=="Midnight","select the Midnight theme");
                Click(d.Get<Button>("Reset"));
                Check(prefs.Layout.Theme.Name=="Focus" && !prefs.Layout.Widgets.Any(w=>w.Enabled),"reset to Focus without changing providers");
                var grids=d.Get<UniformGrid>("GridChoices");
                Check(grids.Children.Count==3 && themes.Children.Count==8,"all three grids, Focus and seven previous themes are selectable");
                Click((Button)themes.Children[1]);
                count.SelectedItem=9;
                d.Get<RadioButton>("NavScene").IsChecked=true;
                Click((Button)grids.Children[0]);
                Check(prefs.Layout.Theme.Name=="Workshop" && prefs.Layout.VisibleCount==6 && prefs.Layout.RowCount==9 &&
                    (int)count.SelectedItem==6 && !count.IsEnabled && d.Get<TextBlock>("GridCountNote").Visibility==Visibility.Visible,
                    "six fixed slots preserve the list preference");
                var colors=d.Get<ComboBox>("GridPalette");
                Check(colors.SelectedIndex==0 && prefs.Layout.GridPalette==GridColors.HighContrast,"high contrast is selected by default");
                colors.SelectedIndex=1;
                Check(prefs.Layout.GridPalette==GridColors.DarkContrast && prefs.Layout.VisibleCount==6,"dark contrast keeps six slots");
                colors.SelectedIndex=2;
                Check(prefs.Layout.GridPalette==GridColors.Original,"the original grid palette remains available");
                colors.SelectedIndex=3;
                Check(prefs.Layout.GridPalette==GridColors.Ivory,"previous ivory palette available");
                colors.SelectedIndex=0;
                var motion=d.Get<CheckBox>("GridMotion");
                motion.IsChecked=false;Click(motion);
                Check(prefs.Layout.StillTiles && d.Get<ComboBox>("Activity").Visibility==Visibility.Collapsed,
                    "tile animation has its own setting");
                mask.IsChecked=false;Click(mask);
                demo.IsChecked=true;Click(demo);
                var exampleCount=d.Get<ComboBox>("ExampleCount");
                Check(!prefs.MaskPanel && d.SampleCount==6,"names can be shown again");
                exampleCount.SelectedItem=2;
                Check(d.SampleCount==2 && prefs.Layout.VisibleCount==6,"sample count changes the example only");
                var examplePair=Companion.GridSamples(Inputs.Names,wall).Take(d.SampleCount).Select(s=>Rows.FromSession(s,wall)).ToArray();
                using(var pic=board.Scene(examplePair,2,prefs.Layout,DateTime.Now,1234,null,null,false))
                    d.Render(pic,"Sample preview",status,0,0);
                Capture(d,"GridSamplePair");
                var longNames=d.Get<CheckBox>("LongExamples");
                longNames.IsChecked=true;Click(longNames);
                Check(d.LongerNames && longNames.Visibility==Visibility.Visible,"extra-long samples are available");
                var names=Companion.GridSamples(Inputs.Names,wall,d.LongerNames).Select(s=>Rows.FromSession(s,wall)).ToArray();
                using(var pic=board.Scene(names,2,prefs.Layout,DateTime.Now,1234,null))d.Render(pic,"Sample preview",status,0,0);
                Capture(d,"GridDashboard");
                Click((Button)grids.Children[1]);
                Check(prefs.Layout.Theme.Name=="Signal" && motion.IsChecked==false && prefs.Layout.StillTiles,"Signal carries the motion choice");
                Click((Button)grids.Children[2]);
                Check(prefs.Layout.Theme.Name=="Circuit" && prefs.Layout.VisibleCount==6,"Circuit is distinct from Horizon");
                d.EndDemo();
                Check(!d.LongerNames && d.SampleCount==6 && d.Get<DockPanel>("GridExampleCount").Visibility==Visibility.Collapsed && longNames.Visibility==Visibility.Collapsed,"ending the sample hides its options");
                Click((Button)themes.Children[5]);
                Check(prefs.Layout.Theme.Name=="Horizon" && prefs.Layout.VisibleCount==9 && count.IsEnabled &&
                    (int)count.SelectedItem==9 && d.Get<ComboBox>("Activity").Visibility==Visibility.Visible,
                    "a list theme restores its own row count and motion controls");
                d.View.Close();
            }
        }
        app.Shutdown();
        Console.WriteLine(checks+" dashboard checks passed.");
    }
}
