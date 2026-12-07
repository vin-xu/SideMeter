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
        var temp=Path.Combine(root,"temp");
        var portable=Path.Combine(app,"Data");
        var user=Path.Combine(roaming,"SideMeter");
        Func<string,SettingsStorage> storage=dir=>new SettingsStorage(dir,roaming,temp);
        Expect(storage(app).Open()==portable && !Directory.Exists(roaming),"Fresh portable default");
        var sibling=Path.Combine(root,"temp-other");
        Expect(storage(sibling).Open()==Path.Combine(sibling,"Data"),"Sibling of temporary path");
        var blocked=Directory.CreateDirectory(Path.Combine(root,"blocked")).FullName;
        File.WriteAllText(Path.Combine(blocked,"Data"),"occupied");
        Expect(storage(blocked).Open()==user,"Unwritable portable folder falls back to the user folder");
        Directory.CreateDirectory(Path.Combine(user,"WebView"));
        Expect(storage(app).Open()==user,"Recognize a user profile even without settings.json");
        var selected=storage(app);
        selected.Select("portable");
        Expect(storage(app).Open()==portable,"Manual portable override survives restart");
        selected.Select("user");
        Expect(storage(app).Open()==user,"Return to existing user profile");
        selected.Select("auto");
        Expect(storage(app).Open()==user,"Return to automatic selection");
        var tempApp=Path.Combine(temp,"SideMeter");
        Directory.CreateDirectory(tempApp);
        var temporary=storage(tempApp);
        Expect(temporary.Open()==user && !Directory.Exists(Path.Combine(tempApp,"Data")),"Temporary copy");
        try { temporary.Select("portable"); throw new Exception("Temporary portable selection accepted"); }
        catch(IOException) {}
        temporary.Select("user");
        var reopened=storage(tempApp);
        Expect(reopened.Open()==user && reopened.Mode=="user","Persist user choice outside temporary app");
        var config=Path.Combine(portable,"settings.json");
        SettingsStorage.WriteAtomic(config,"first");
        SettingsStorage.WriteAtomic(config,"second");
        Expect(storage(app).Open()==portable,"Automatic mode prefers populated portable data when both folders have a profile");
        using(var locked=new FileStream(config,FileMode.Open,FileAccess.Read,FileShare.Read)) {
            try { SettingsStorage.WriteAtomic(config,"lost"); throw new Exception("Save failure was suppressed"); }
            catch(IOException) {}
        }
        Expect(File.ReadAllText(config)=="second" && Directory.GetFiles(portable,"*.tmp").Length==0,"Failed save preserves original");
        Console.WriteLine("Storage selection, existing data, restart, fallback and failed writes passed.");
    }
}
