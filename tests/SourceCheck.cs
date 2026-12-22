using System;
using PipDesk;
using System.Linq;
class SourceCheck {
    static void Main(){
        var inputs=new Inputs();
        string warning;
        var prefs=Preferences.LoadProfile(out warning);
        if(warning!=null){Console.WriteLine("Local settings unavailable. No provider reads.");return;}
        var sessions=inputs.Read(prefs.Sources,prefs.Folder);
        foreach(var status in inputs.Status)
            Console.WriteLine(status.Key+" | "+status.Value+" | "+string.Join(", ",sessions.Where(s=>s.Provider==status.Key).GroupBy(s=>s.State).Select(g=>g.Count()+" "+g.Key)));
    }
}
