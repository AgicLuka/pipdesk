using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Automation;
using System.Diagnostics;
using Microsoft.Win32;
using Drawing=System.Drawing;
using Forms=System.Windows.Forms;

namespace PipDesk
{
    internal sealed class Dashboard
    {
        public readonly Window View;
        private readonly Preferences prefs;
        private readonly Weather weather;
        private readonly Dictionary<string,TextBlock> sourceInfo=new Dictionary<string,TextBlock>();
        private bool binding,hold,searching;
        private string message;
        private WriteableBitmap preview;
        public bool Demo {get{return IsOn("Demo");}}
        public int SampleCount {get{return Demo?Math.Max(0,Combo("ExampleCount").SelectedIndex):SixGrid.Count;}}
        public bool LongerNames {get{return Demo && IsOn("LongExamples");}}
        public bool Peeking {get{return hold && View.IsActive;}}
        public Action Changed=delegate{};
        public Action Quit=delegate{},Redraw=delegate{},Clear=delegate{},TestSample=delegate{};
        public T Get<T>(string name) where T:class {return (T)View.FindName(name);}
        Button Button(string name){return Get<Button>(name);}
        TextBlock Text(string name){return Get<TextBlock>(name);}
        ComboBox Combo(string name){return Get<ComboBox>(name);}
        void Click(string name,Action act){Button(name).Click+=(s,e)=>act();}
        bool IsOn(string name){return Get<ToggleButton>(name).IsChecked==true;}
        void Set(string name,bool value){Get<ToggleButton>(name).IsChecked=value;}
        void Toggle(string name,Action<bool> apply){
            Get<ToggleButton>(name).Click+=(s,e)=>{if(!binding){apply(IsOn(name));Changed();}};
        }
        static readonly string[] tabs={"Scene","Widgets","Sources","Device"};
        static readonly string[] orientations={"Portrait","Portrait flipped","Landscape","Landscape flipped"};
        const string Run=@"Software\Microsoft\Windows\CurrentVersion\Run";
        static string SignIn {get{return "\""+Forms.Application.ExecutablePath+"\" --tray";}}
        public Dashboard(Preferences settings,Weather api) {
            prefs=settings;weather=api;
            using(var file=typeof(Dashboard).Assembly.GetManifestResourceStream("Dashboard.xaml"))
                View=(Window)XamlReader.Load(file);
            using(var logo=Landscape.Icon(128))Get<Image>("Logo").Source=Capture(logo,null);
            View.Width=Math.Min(View.Width,SystemParameters.WorkArea.Width-14);
            View.Height=Math.Min(View.Height,SystemParameters.WorkArea.Height-14);
            foreach(string tab in tabs){
                var selected=tab;
                Get<RadioButton>("Nav"+tab).Checked+=(s,e)=>{foreach(string item in tabs)Get<StackPanel>(item+"Tab").Visibility=item==selected?Visibility.Visible:Visibility.Collapsed;};
            }
            Click("HideApp",()=>View.Hide());
            Click("Quit",()=>Quit());Click("Redraw",()=>Redraw());Click("Clear",()=>Clear());
            Click("SendDemo",()=>TestSample());
            Toggle("Demo",b=>{Button("SendDemo").Visibility=b?Visibility.Visible:Visibility.Collapsed;Mode();});
            var identify=Button("Identify");
            identify.PreviewMouseLeftButtonDown+=(s,e)=>{hold=true;identify.CaptureMouse();e.Handled=true;};
            identify.PreviewMouseLeftButtonUp+=(s,e)=>{StopInspecting();identify.ReleaseMouseCapture();e.Handled=true;};
            identify.LostMouseCapture+=(s,e)=>StopInspecting();
            identify.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.Space){hold=true;e.Handled=true;}};
            identify.PreviewKeyUp+=(s,e)=>{if(e.Key==Key.Space){StopInspecting();e.Handled=true;}};
            identify.LostKeyboardFocus+=(s,e)=>StopInspecting();
            View.Deactivated+=(s,e)=>{StopInspecting();};
            Combo("Activity").ItemsSource=Layout.Animations;
            Combo("Activity").SelectionChanged+=(s,e)=>{
                if(binding)return;
                prefs.Layout.Activity=(string)Combo("Activity").SelectedItem;
                MotionHint();Changed();
            };
            Click("Export",Export);Click("Import",Import);
            Click("Reset",()=>{prefs.Layout=Layout.Default();weather.Reset();Bind();Changed();});
            Toggle("Hour12",b=>prefs.Layout.TwelveHour=b);
            Toggle("Fahrenheit",b=>prefs.Layout.Fahrenheit=b);
            Click("Search",Search);
            Get<TextBox>("City").KeyDown+=(s,e)=>{if(e.Key==Key.Enter){e.Handled=true;Search();}};
            Combo("Results").SelectionChanged+=(s,e)=>{
                var choice=Combo("Results").SelectedItem as Place;
                if(choice!=null){prefs.City=choice;message=null;weather.Reset();Changed();}
            };
            Get<System.Windows.Documents.Hyperlink>("Attribution").Click+=(s,e)=>{try{Process.Start("https://open-meteo.com/");}catch(Exception){Notice("Open https://open-meteo.com/ to see the data provider.");}};
            Click("Folder",ChooseFolder);
            Click("DefaultFolder",()=>{prefs.Folder=null;Folder();Changed();});
            Toggle("Sound",b=>prefs.Chime=b);
            Toggle("Flash",b=>prefs.NoFlash=!b);
            Combo("GridPalette").ItemsSource=new[]{"High contrast","Dark contrast","Original","Ivory"};
            Combo("GridPalette").SelectionChanged+=(s,e)=>{
                if(binding || Combo("GridPalette").SelectedIndex<0)return;
                prefs.Layout.GridPalette=(GridColors)Combo("GridPalette").SelectedIndex;
                Themes();MotionHint();Changed();
            };
            Toggle("GridMotion",b=>prefs.Layout.StillTiles=!b);
            Combo("ExampleCount").ItemsSource=Enumerable.Range(0,SixGrid.Count+1);
            Combo("ExampleCount").SelectedIndex=SixGrid.Count;
            Combo("ExampleCount").SelectionChanged+=(s,e)=>{if(Demo)Changed();};
            Get<CheckBox>("LongExamples").Click+=(s,e)=>Changed();
            Toggle("Titles",b=>{prefs.HideTitles=b;StopInspecting();});
            Toggle("MaskPanel",b=>{prefs.MaskPanel=b;});
            Get<ToggleButton>("Portable").Click+=(s,e)=>{
                bool on=IsOn("Portable");
                if(!prefs.MakePortable(on)){Set("Portable",!on);Notice("Could not update the portable layout. Check permissions and move any old settings file to a private folder.");return;}
                Notice(on?"Layout and display settings now travel with PipDesk.exe. Copy PipDesk.settings.json along with it.":"Settings are saved on this PC only.");
            };
            Toggle("AutoStart",SetRun);
            Combo("Orient").ItemsSource=orientations;
            Combo("Orient").SelectionChanged+=(s,e)=>{if(!binding){prefs.Rotation=Combo("Orient").SelectedIndex;Changed();}};
            Combo("RowCount").ItemsSource=Rows.Choices;
            Combo("RowCount").SelectionChanged+=(s,e)=>{
                if(!binding && !prefs.Layout.IsGrid && !prefs.Layout.IsFocus && Combo("RowCount").SelectedItem!=null){prefs.Layout.RowCount=(int)Combo("RowCount").SelectedItem;Changed();}
            };
            Get<Slider>("Brightness").ValueChanged+=(s,e)=>{
                Text("BrightnessValue").Text=((int)e.NewValue)+"%";
                if(!binding){prefs.Brightness=(int)e.NewValue;Changed();}
            };
            Sources();
            Bind();
        }
        private void Bind(){
            binding=true;
            Mode();Themes();Widgets();Folder();MotionHint();
            Set("Titles",prefs.HideTitles);Set("Sound",prefs.Chime);Set("Flash",!prefs.NoFlash);Set("Portable",prefs.CarryLayout);Set("MaskPanel",prefs.MaskPanel);
            Set("Hour12",prefs.Layout.TwelveHour);Set("Fahrenheit",prefs.Layout.Fahrenheit);
            try{
                using(var key=Registry.CurrentUser.OpenSubKey(Run)){
                    var cmd=key==null?"":key.GetValue("PipDesk") as string;
                    Set("AutoStart",cmd==SignIn || cmd=="\""+Forms.Application.ExecutablePath+"\"");
                }
            }catch(Exception){Get<CheckBox>("AutoStart").IsEnabled=false;}
            Get<Slider>("Brightness").Value=prefs.Brightness;
            Text("BrightnessValue").Text=prefs.Brightness+"%";
            Combo("Orient").SelectedIndex=prefs.Rotation;
            Combo("RowCount").SelectedItem=prefs.Layout.VisibleCount;
            Combo("Activity").SelectedItem=prefs.Layout.Activity;
            binding=false;
        }
        void MotionHint(){
            string sc=prefs.Layout.Theme.Scene;
            bool grid=prefs.Layout.IsGrid,focus=prefs.Layout.IsFocus;
            bool wasBinding=binding;
            binding=true;
            Combo("RowCount").SelectedItem=prefs.Layout.VisibleCount;
            Combo("RowCount").IsEnabled=!grid && !focus;
            Text("GridCountNote").Visibility=grid || focus?Visibility.Visible:Visibility.Collapsed;
            Text("GridCountNote").Text=focus?"Focus sizes its rows to what needs you, up to five. Your other themes keep their row count.":
                "This theme uses six slots. Your other themes keep their row count.";
            Get<StackPanel>("GridOptions").Visibility=grid?Visibility.Visible:Visibility.Collapsed;
            Text("ActivityLabel").Visibility=Combo("Activity").Visibility=grid || focus?Visibility.Collapsed:Visibility.Visible;
            Text("MotionHint").Visibility=grid?Visibility.Collapsed:Visibility.Visible;
            Combo("GridPalette").SelectedIndex=(int)prefs.Layout.GridPalette;
            Set("GridMotion",!prefs.Layout.StillTiles);
            binding=wasBinding;
            if(grid){
                Text("GridHint").Text=sc==SixGrid.Workshop?"A miniature worker leaves the center free for the session name.":
                    sc==SixGrid.Signal?"The state appears above the name. The provider sits below.":
                    "Each slot has its own circuit path. Read the small bars for status.";
                if(prefs.Layout.GridPalette==GridColors.HighContrast)
                    Text("GridHint").Text+=" Only requests for input use orange.";
                return;
            }
            if(focus){
                Text("MotionHint").Text="Only sessions that need you, have finished or are working get a row. Idle ones stay hidden. Orange means a session is waiting for your input.";
                return;
            }
            bool custom=sc==River.Scene || sc==Crew.Scene || sc==Board.ProScene || sc==Board.MinimalScene;
            Combo("Activity").IsEnabled=!custom;
            if(sc==Crew.Scene){
                Text("MotionHint").Text="Each session gets its own Slavic folklore monster at a desk.";
                return;
            }
            if(sc==Board.ProScene){
                Text("MotionHint").Text="Static professional layout with zero animations.";
                return;
            }
            if(sc==Board.MinimalScene){
                Text("MotionHint").Text="Clean, airy minimal layout with subtle activity indicators.";
                return;
            }
            if(sc==River.Scene){
                Text("MotionHint").Text="Drava moves with your sessions: each float is a row. While Windows is locked, the angler pours a hot drink.";
                return;
            }
            Text("MotionHint").Text=prefs.Layout.Activity=="Shuffle"?"Cycles through typing, lifting, jogging and painting." :
                prefs.Layout.Activity==CompanionArt.LockLoop?"Also plays while Windows is locked. The rows keep tracking your sessions.":
                "The rows track your sessions whatever the companion is doing.";
        }
        public void EndDemo(){
            Set("Demo",false);Button("SendDemo").Visibility=Visibility.Collapsed;Mode();
        }
        public void Protect(){
            StopInspecting();
            Get<Image>("Panel").Source=null;
            preview=null;
            
        }
        private void StopInspecting(){
            if(!hold)return;
            hold=false;
            Get<Image>("Panel").Source=null;
            preview=null;
            RevealKey(false);
        }
        static readonly string[] Legend={"Blue  working","Check  done","Orange  input","Dot  idle"};
        static readonly string[] MonoLegend={"Bars  working","Check  done","Orange  input","Pause  idle"};
        private void RevealKey(bool visible){
            Get<UniformGrid>("KeyLegend").Visibility=visible?Visibility.Visible:Visibility.Collapsed;
            Text("RestHint").Visibility=visible?Visibility.Collapsed:Visibility.Visible;
            var values=Legend;
            bool mono=prefs.Layout.IsGrid && prefs.Layout.GridPalette==GridColors.HighContrast;
            if(mono)values=MonoLegend;
            for(int i=0;i<Legend.Length;i++){
                string value=visible && i<values.Length?values[i]:"";
                if(i==0 && visible && !mono && prefs.Layout.IsGrid && prefs.Layout.GridPalette!=GridColors.Original)
                    value="Bars  working";
                var entry=Text("Key"+i);
                if(entry.Text!=value)entry.Text=value;
            }
        }
        public void Mode(){
            StopInspecting();
            Get<DockPanel>("GridExampleCount").Visibility=Get<CheckBox>("LongExamples").Visibility=Demo?Visibility.Visible:Visibility.Collapsed;
        }
        private void SetRun(bool enabled){
            try{
                using(var key=Registry.CurrentUser.CreateSubKey(Run)){
                    if(enabled)key.SetValue("PipDesk",SignIn);
                    else key.DeleteValue("PipDesk",false);
                }
            }catch(Exception){Set("AutoStart",!enabled);Notice("Windows could not change your sign-in setting.");}
        }
        private void Themes(){
            var box=Get<UniformGrid>("ThemeChoices");box.Children.Clear();
            var grids=Get<UniformGrid>("GridChoices");grids.Children.Clear();
            var themes=Theme.Stock.ToList();
            var custom=prefs.Layout.Theme;
            if(!themes.Any(t=>t.Name==custom.Name && t.Scene==custom.Scene && t.Colors.SequenceEqual(custom.Colors)))themes.Add(custom);
            foreach(var theme in themes){
                var t=theme;
                bool grid=SixGrid.Supports(t.Scene);
                var inner=new StackPanel();
                using(var bg=Board.Thumbnail(t,120,80,prefs.Layout.GridPalette)){
                    inner.Children.Add(new Image{Source=Capture(bg,null),Height=grid?66:52,Width=grid?99:86,Stretch=Stretch.UniformToFill,ClipToBounds=true});
                }
                bool selected=t.Name==custom.Name && t.Scene==custom.Scene && t.Colors.SequenceEqual(custom.Colors);
                inner.Children.Add(new TextBlock{Text=t.Name,TextAlignment=TextAlignment.Center,Margin=new Thickness(0,4,0,0),FontSize=12});
                var button=new Button{Content=inner,Padding=new Thickness(4),Margin=new Thickness(3),
                    BorderBrush=Brush(selected?0x158374:0xd9e1df),Background=Brush(selected?0xe4f3ed:0xffffff)};
                AutomationProperties.SetName(button,"Theme "+theme.Name);
                button.Click+=(s,e)=>{prefs.Layout.Theme=t;Themes();MotionHint();Changed();};
                (grid?grids:box).Children.Add(button);
            }
        }
        private static SolidColorBrush Brush(int rgb){
            return new SolidColorBrush(Color.FromRgb((byte)(rgb>>16),(byte)(rgb>>8),(byte)rgb));
        }
        private void Widgets(){
            var box=Get<StackPanel>("WidgetChoices");box.Children.Clear();
            var items=prefs.Layout.Widgets;
            foreach(var w in items){
                var widget=w;
                var row=new DockPanel{Margin=new Thickness(0,4,0,4)};
                foreach(int dir in new[]{1,-1}){
                    int step=dir,at=items.IndexOf(w);
                    var btn=new Button{Content=dir<0?"↑":"↓",Margin=new Thickness(7,0,0,0),Padding=new Thickness(10,4,10,4),
                        IsEnabled=at+dir>=0 && at+dir<items.Count};
                    AutomationProperties.SetName(btn,"Move "+w.Id+(dir<0?" left":" right"));
                    btn.Click+=(s,e)=>{items.RemoveAt(at);items.Insert(at+step,widget);Widgets();Changed();};
                    DockPanel.SetDock(btn,Dock.Right);row.Children.Add(btn);
                }
                var toggle=new CheckBox{Content=w.Id,IsChecked=w.Enabled};
                toggle.Click+=(s,e)=>{widget.Enabled=toggle.IsChecked==true;
                    if(widget.Id=="Weather"){message=null;weather.Reset();}
                    WidgetOptions();Changed();};
                row.Children.Add(toggle);box.Children.Add(row);
            }
            WidgetOptions();
        }
        void WidgetOptions(){
            Get<CheckBox>("Hour12").Visibility=prefs.Layout.Find("Clock").Enabled?Visibility.Visible:Visibility.Collapsed;
            Get<CheckBox>("Fahrenheit").Visibility=Get<StackPanel>("WeatherPanel").Visibility=prefs.Layout.Find("Weather").Enabled?Visibility.Visible:Visibility.Collapsed;
        }
        private void Sources(){
            var panel=Get<StackPanel>("SourceChoices");
            for(int i=0;i<Inputs.Names.Length;i++){
                string name=Inputs.Names[i];
                var row=new DockPanel{Margin=new Thickness(0,4,0,4)};
                var note=new TextBlock{VerticalAlignment=VerticalAlignment.Center,FontSize=12,Foreground=Brush(0x536763),Margin=new Thickness(10,0,12,0)};
                sourceInfo[name]=note;
                var toggle=new CheckBox{IsChecked=prefs.Sources.Contains(name)};
                toggle.Click+=(s,e)=>{
                    prefs.Sources=Inputs.Names.Where(n=>n==name?toggle.IsChecked==true:prefs.Sources.Contains(n)).ToArray();
                    Changed();
                };
                AutomationProperties.SetName(toggle,Inputs.Labels[i]);
                DockPanel.SetDock(toggle,Dock.Right);row.Children.Add(toggle);
                DockPanel.SetDock(note,Dock.Right);row.Children.Add(note);
                row.Children.Add(new TextBlock{Text=Inputs.Labels[i],VerticalAlignment=VerticalAlignment.Center,FontWeight=FontWeights.SemiBold});
                panel.Children.Add(row);
            }
        }
        private void Folder(){ Text("FolderLabel").Text=string.IsNullOrEmpty(prefs.Folder)?"Current Windows user":prefs.Folder; }
        private void ChooseFolder(){
            using(var dialog=new Forms.FolderBrowserDialog{Description="Choose the Claude folder containing sessions",ShowNewFolderButton=false}){
                if(dialog.ShowDialog()!=Forms.DialogResult.OK)return;
                var path=Path.Combine(dialog.SelectedPath,"sessions");
                if(!LocalFiles.Allowed(path) || !Directory.Exists(path)){Notice("Choose a local folder with a sessions subfolder and no links.");return;}
                prefs.Folder=dialog.SelectedPath;Folder();Changed();
            }
        }
        private async void Search(){
            var term=Get<TextBox>("City").Text.Trim();
            if(searching || term.Length<2){if(!searching)message="Type a city name first.";return;}
            searching=true;Button("Search").IsEnabled=false;
            message="Finding cities…";
            try{
                var results=await weather.Search(term);
                Combo("Results").ItemsSource=results;
                Combo("Results").Visibility=results.Length==0?Visibility.Collapsed:Visibility.Visible;
                message=results.Length==0?"No matches. Try a nearby city.":"Choose a result below the search field.";
            }catch(Exception){message="Search unavailable. Try again when online.";}
            finally{searching=false;Button("Search").IsEnabled=true;}
        }
        private void Export(){
            var dialog=new SaveFileDialog{FileName="PipDesk-layout.json",Filter="PipDesk layout|*.json"};
            try{if(dialog.ShowDialog(View)==true){File.WriteAllText(dialog.FileName,prefs.Layout.Export());Notice("Layout saved without location or account settings.");}}
            catch(Exception){Notice("Could not save this layout.");}
        }
        private void Import(){
            var dialog=new OpenFileDialog{Filter="PipDesk layout|*.json"};
            try{
                if(dialog.ShowDialog(View)!=true)return;
                var result=Layout.Import(Json.Read(dialog.FileName));
                prefs.Layout=result;weather.Reset();Bind();Changed();Notice("Layout loaded. Weather is off.");
            }catch(Exception){Notice("Invalid or unreadable layout. Check the file and version.");}
        }
        public void Notice(string notice){Text("Notice").Text=notice??"";}
        public void Show(){
            View.Show();View.WindowState=WindowState.Normal;View.Activate();
        }
        private static WriteableBitmap Capture(Drawing.Bitmap frame,WriteableBitmap previous){
            var output=previous;
            if(output==null || output.PixelWidth!=frame.Width || output.PixelHeight!=frame.Height)
                output=new WriteableBitmap(frame.Width,frame.Height,96,96,PixelFormats.Bgra32,null);
            var bits=frame.LockBits(new Drawing.Rectangle(0,0,frame.Width,frame.Height),Drawing.Imaging.ImageLockMode.ReadOnly,Drawing.Imaging.PixelFormat.Format32bppArgb);
            try{output.WritePixels(new Int32Rect(0,0,frame.Width,frame.Height),bits.Scan0,bits.Stride*bits.Height,bits.Stride);}
            finally{frame.UnlockBits(bits);}
            return output;
        }
        public void Render(Drawing.Bitmap frame,string connection,Dictionary<string,string> status,int hidden,int testSeconds,int total=-1){
            if(!View.IsVisible || View.WindowState==WindowState.Minimized)return;
            var image=Get<Image>("Panel");
            preview=Capture(frame,preview);
            if(image.Source!=preview){
                image.Source=preview;image.Width=frame.Width;image.Height=frame.Height;
                RenderOptions.SetBitmapScalingMode(image,frame.Width==480 && View.ActualWidth>990?BitmapScalingMode.NearestNeighbor:BitmapScalingMode.HighQuality);
            }
            if(Text("UsbStatus").Text!=connection){
                Text("UsbStatus").Text=connection;
                Get<System.Windows.Shapes.Ellipse>("UsbLed").Fill=Brush(connection.StartsWith("USB connected")?0x158472:0xd89130);
            }
            foreach(var p in status)sourceInfo[p.Key].Text=p.Value;
            RevealKey(Peeking);
            Button("SendDemo").Content=testSeconds>0?"Stop test · "+testSeconds+" s":"Test on USB · 15 s";
            Button("Clear").IsEnabled=!Demo;
            Text("PreviewHint").Text=Peeking?"Release to return to the scene. The USB display stays unchanged.":Demo?(testSeconds>0?"Sample on USB. Live tracking continues.":"Sample sessions are only shown here."):
                prefs.Sources.Length==0?"No sources selected. Choose a tool in Sources.":
                total==0?"No activity in the last 12 hours. Check Sources for availability.":
                hidden>0?hidden+(hidden==1?" session is":" sessions are")+" off screen. See all in the tray menu.":
                "Input first, then newest · Last 12 hours. Hold to inspect.";
            if(prefs.Layout.Find("Weather").Enabled)
                Text("WeatherInfo").Text=message??(prefs.City==null?"Choose a city for current conditions.":prefs.City.Name+" · "+weather.Message);
        }
    }
}
