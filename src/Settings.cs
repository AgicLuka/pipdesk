using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;

namespace PipDesk
{
    internal static class Json
    {
        public static T Parse<T>(string text) {
            if(text==null || text.Length>64000)throw new InvalidDataException("This file is too large.");
            using(var input=new MemoryStream(Encoding.UTF8.GetBytes(text))) {
                var result=(T)new DataContractJsonSerializer(typeof(T)).ReadObject(input);
                if(result==null)throw new InvalidDataException("Empty data.");
                return result;
            }
        }
        public static string Write<T>(T value){
            using(var output=new MemoryStream()){
                new DataContractJsonSerializer(typeof(T)).WriteObject(output,value);
                return Encoding.UTF8.GetString(output.ToArray());
            }
        }
        public static string Read(string path) {
            return LocalFiles.Text(path,64000);
        }
    }

    [DataContract]
    internal sealed class Theme
    {
        [DataMember] public string Name {get;set;}
        [DataMember] public string Scene {get;set;}
        [DataMember] public string[] Colors {get;set;}
        public int[] Palette {get;private set;}
        public void Validate(){
            // Saved 2.4 profiles and presets still carry the retired grid id.
            if(Scene=="horizon-grid"){
                Scene=SixGrid.Circuit;
                if(Name=="Horizon Grid")Name="Circuit";
            }
            if(string.IsNullOrWhiteSpace(Name) || Name.Length>16 || Name.Any(char.IsControl) ||
               !new[]{"mountains","forest","city",River.Scene,Crew.Scene,Focus.Scene,Board.ProScene,Board.MinimalScene,SixGrid.Workshop,SixGrid.Signal,SixGrid.Circuit}.Contains(Scene) || Colors==null || Colors.Length!=8)
                throw new InvalidDataException("Invalid theme.");
            Palette=Colors.Select(c=>{
                int rgb;
                if(c==null || c.Length!=6 || !int.TryParse(c,NumberStyles.AllowHexSpecifier,CultureInfo.InvariantCulture,out rgb))
                    throw new InvalidDataException("Expected a six-digit RGB color.");
                return rgb;
            }).ToArray();
        }
        public static readonly Theme[] Stock=Load();
        static Theme[] Load(){
            using(var stream=typeof(Theme).Assembly.GetManifestResourceStream("Themes.json"))
            using(var r=new StreamReader(stream)){
                var all=Json.Parse<Theme[]>(r.ReadToEnd());
                foreach(var t in all)t.Validate();
                return all;
            }
        }
    }

    [DataContract]
    internal sealed class Widget
    {
        [DataMember] public string Id {get;set;}
        [DataMember] public bool Enabled {get;set;}
    }

    // Keep imported layouts and existing users on their original setting numbers.
    internal enum GridColors { HighContrast=0, DarkContrast=1, Original=2, Ivory=3 }

    [DataContract]
    internal sealed class Layout
    {
        public static readonly string[] Kinds={"Clock","Date","Weather"};
        public static readonly string[] Animations={"Shuffle","Typing","Weights","Running","Painting",CompanionArt.LockLoop,"Off"};
        [DataMember] public int Version {get;set;}
        [DataMember] public Theme Theme {get;set;}
        [DataMember] public string Activity {get;set;}
        [DataMember] public bool TwelveHour {get;set;}
        [DataMember] public bool Fahrenheit {get;set;}
        [DataMember] public List<Widget> Widgets {get;set;}
        // Sessions on screen. Files from 2.x have no value and get the default.
        [DataMember] public int RowCount {get;set;}
        [DataMember(EmitDefaultValue=false)] public bool StillTiles {get;set;}
        [DataMember(EmitDefaultValue=false)] public GridColors GridPalette {get;set;}
        public bool IsGrid {get{return SixGrid.Supports(Theme.Scene);}}
        public bool IsFocus {get{return Theme.Scene==Focus.Scene;}}
        // The saved row count belongs to list and crew layouts. Both preview and
        // physical acknowledgments must use the number of tiles actually drawn.
        public int VisibleCount {get{return IsGrid?SixGrid.Count:IsFocus?Focus.Most:RowCount;}}
        [OnDeserializing] void Defaults(StreamingContext context){RowCount=6;}
        public Widget Find(string id){return Widgets.Single(x=>x.Id==id);}
        public static Layout Default(){
            return new Layout { Version=1,Theme=Theme.Stock[0],Activity=Animations[0],RowCount=6,
                Widgets=Kinds.Select(k=>new Widget{Id=k}).ToList() };
        }
        public void Validate(){
            if(Version!=1 || Theme==null || !Enum.IsDefined(typeof(GridColors),GridPalette) || !Animations.Contains(Activity) || !Rows.Choices.Contains(RowCount) ||
               Widgets==null || Widgets.Count!=Kinds.Length || Widgets.Any(w=>w==null) ||
               !new HashSet<string>(Widgets.Select(w=>w.Id)).SetEquals(Kinds))throw new InvalidDataException("Unsupported layout or missing widgets.");
            Theme.Validate();
        }
        public string Export(){
            var copy=Json.Parse<Layout>(Json.Write(this));
            copy.Find("Weather").Enabled=false;
            return Json.Write(copy);
        }
        public static Layout Import(string json){
            var layout=Json.Parse<Layout>(json);
            layout.Validate();
            layout.Find("Weather").Enabled=false;
            return layout;
        }
    }

    // A portable file carries presentation settings only. Never deserialize it as a profile.
    [DataContract]
    internal sealed class PortableLayout
    {
        [DataMember(IsRequired=true)] public int Format {get;set;}
        [DataMember(IsRequired=true)] public Layout Layout {get;set;}
        [DataMember(IsRequired=true)] public int Brightness {get;set;}
        [DataMember(IsRequired=true)] public int Rotation {get;set;}

        public static string Export(Preferences p){
            return Json.Write(new PortableLayout{Format=2,Layout=Layout.Import(p.Layout.Export()),
                Rotation=p.Rotation,Brightness=p.Brightness});
        }
        public static PortableLayout Parse(string text){
            var file=Json.Parse<PortableLayout>(text);
            if(file.Format!=2 || file.Rotation<0 || file.Rotation>3 ||
                file.Brightness<10 || file.Brightness>100 || file.Layout==null)throw new InvalidDataException();
            file.Layout.Validate();
            file.Layout.Find("Weather").Enabled=false;
            return file;
        }
        public void Apply(Preferences p){
            // Weather permission comes solely from this Windows account.
            Layout.Find("Weather").Enabled=p.Layout.Find("Weather").Enabled;
            p.Layout=Layout;p.Brightness=Brightness;p.Rotation=Rotation;
        }
    }

    [DataContract]
    internal sealed class Preferences
    {
        [DataMember] public int Version {get;set;}
        [DataMember] public Layout Layout {get;set;}
        [DataMember] public string[] Sources {get;set;}
        public bool NeedsUpgrade {get;private set;}
        [DataMember] public bool Chime {get;set;}
        // Off switch for the Focus alerts. Absent in older files, which leaves them on.
        [DataMember(EmitDefaultValue=false)] public bool NoFlash {get;set;}
        [DataMember] public bool HideTitles {get;set;}
        [DataMember] public bool MaskPanel {get;set;}
        [DataMember] public int Rotation {get;set;}
        [DataMember] public int Brightness {get;set;}
        [DataMember] public string Folder {get;set;}
        [DataMember] public Place City {get;set;}
        public static Preferences Create(){
            return new Preferences{Version=1,Layout=Layout.Default(),Rotation=2,Brightness=75,Sources=new[]{"Claude","Codex","Antigravity"}};
        }
        public static readonly string LocalPath=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PipDesk","settings.json");
        public static readonly string PortablePath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"PipDesk.settings.json");
        public static bool Portable {get{return LocalFiles.Allowed(PortablePath) && File.Exists(PortablePath);}}
        public bool CarryLayout {get;private set;}
        public static Preferences LoadProfile(out string warning){
            var p=Load(LocalPath,out warning);
            if(warning==null && Portable){
                try{
                    PortableLayout.Parse(Json.Read(PortablePath)).Apply(p);
                    p.CarryLayout=true;
                }catch(Exception){p.PortableWarning=true;}
            }
            return p;
        }
        public bool PortableWarning {get;private set;}
        public bool SaveProfile(){
            if(!Save(LocalPath))return false;
            return !CarryLayout || SaveLayout();
        }
        bool SaveLayout(){
            try{
                if(!LocalFiles.Allowed(PortablePath))return false;
                if(Portable)PortableLayout.Parse(Json.Read(PortablePath));
                return Write(PortablePath,PortableLayout.Export(this));
            }catch(Exception){return false;}
        }
        public bool MakePortable(bool on){
            if(on){
                if(!SaveLayout())return false;
                CarryLayout=true;
                return true;
            }
            if(!Save(LocalPath) || !LocalFiles.Allowed(PortablePath))return false;
            try{
                if(Portable){
                    PortableLayout.Parse(Json.Read(PortablePath));
                    File.Delete(PortablePath);
                }
                CarryLayout=false;
                return true;
            }catch(Exception){return false;}
        }
        public static Preferences Load(string path,out string warning) {
            warning=null;
            var fresh=Create();
            try {
                LocalFiles.Require(path);
                if(File.Exists(path)) {
                    var p=Json.Parse<Preferences>(Json.Read(path));
                    if(p.Version!=1 || p.Layout==null || p.Brightness<10 || p.Brightness>100 || p.Rotation<0 || p.Rotation>3)
                        throw new InvalidDataException();
                    if(p.Layout.Theme!=null && p.Layout.Theme.Scene=="horizon-grid")p.NeedsUpgrade=true;
                    p.Layout.Validate();
                    if(p.Sources==null || p.Sources.Any(x=>!Inputs.Names.Contains(x)))throw new InvalidDataException();
                    if(p.City!=null && !p.City.Valid)throw new InvalidDataException();
                    return p;
                }
                using(var key=Registry.CurrentUser.OpenSubKey(@"Software\PipDesk")){
                    if(key!=null){
                        int n;
                        if(int.TryParse(key.GetValue("Rotation") as string,out n) && n>=0 && n<=3)fresh.Rotation=n;
                        if(int.TryParse(key.GetValue("Brightness") as string,out n) && n>=10 && n<=100)fresh.Brightness=n;
                        fresh.HideTitles=(key.GetValue("HideTitles") as string)=="1";
                        fresh.Chime=(key.GetValue("Chime") as string)=="1";
                        fresh.Folder=key.GetValue("ClaudeFolder") as string;
                    }
                }
            } catch(Exception) { warning="Settings unavailable. Tracking paused for this run."; fresh.Sources=new string[0]; }
            fresh.NeedsUpgrade=true;
            return fresh;
        }
        public bool Save(string path){return Write(path,Json.Write(this));}
        internal static bool Write(string path,string text){
            if(!LocalFiles.Allowed(path) || Encoding.UTF8.GetByteCount(text)>64000)return false;
            string temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(temp,text,new UTF8Encoding(false));
                if(File.Exists(path))File.Replace(temp,path,null);
                else File.Move(temp,path);
                return true;
            } catch(IOException) {return false;}
              catch(UnauthorizedAccessException) {return false;}
              finally {try {if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
        }
    }
}
