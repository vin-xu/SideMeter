using System;
using System.IO;
using Neon;

static class StorageTests {
    static void Expect(bool condition,string message) {
        if(!condition) throw new Exception(message);
    }
    static void Main(string[] args) {
        var root=args[0];
        var app=Path.Combine(root,"app");
        var roaming=Path.Combine(root,"roaming");
        var local=Path.Combine(root,"local");
        var temp=Path.Combine(root,"temp");
        var portable=Path.Combine(app,"Data");
        var user=Path.Combine(roaming,"SideMeter");
        var legacy=Path.Combine(local,"SideMeter-1.4");
        Func<string,SettingsStorage> storage=dir=>new SettingsStorage(dir,roaming,local,temp);
        Expect(storage(app).Open()==portable && !Directory.Exists(roaming),"Fresh portable default");
        Directory.CreateDirectory(Path.Combine(legacy,"WebView"));
        Expect(storage(app).Open()==legacy,"Recognize a profile even without settings.json");
        var selected=storage(app);
        selected.Select("portable");
        Expect(storage(app).Open()==portable,"Manual portable override survives restart");
        selected.Select("user");
        Expect(storage(app).Open()==legacy,"Return to existing user profile");
        selected.Select("auto");
        Expect(storage(app).Open()==legacy,"Return to automatic selection");
        var tempApp=Path.Combine(temp,"SideMeter");
        Directory.CreateDirectory(tempApp);
        var temporary=storage(tempApp);
        Expect(temporary.Open()==legacy && !Directory.Exists(Path.Combine(tempApp,"Data")),"Temporary copy");
        try { temporary.Select("portable"); throw new Exception("Temporary portable selection accepted"); }
        catch(IOException) {}
        temporary.Select("user");
        var reopened=storage(tempApp);
        Expect(reopened.Open()==legacy && reopened.Mode=="user","Persist user choice outside temporary app");
        var other=new SettingsStorage(Path.Combine(root,"temp-other"),roaming,local+"2",temp);
        Expect(other.Open()==Path.Combine(root,"temp-other","Data"),"Sibling of temporary path");
        var blocked=Directory.CreateDirectory(Path.Combine(root,"blocked")).FullName;
        File.WriteAllText(Path.Combine(blocked,"Data"),"occupied");
        Expect(new SettingsStorage(blocked,roaming,local+"2",temp).Open()==user,"Unwritable data folder");
        var config=Path.Combine(portable,"settings.json");
        SettingsStorage.WriteAtomic(config,"first");
        SettingsStorage.WriteAtomic(config,"second");
        using(var locked=new FileStream(config,FileMode.Open,FileAccess.Read,FileShare.Read)) {
            try { SettingsStorage.WriteAtomic(config,"lost"); throw new Exception("Save failure was suppressed"); }
            catch(IOException) {}
        }
        Expect(File.ReadAllText(config)=="second" && Directory.GetFiles(portable,"*.tmp").Length==0,"Failed save preserves original");
        Console.WriteLine("Storage selection, existing data, restart, fallback and failed writes passed.");
    }
}
