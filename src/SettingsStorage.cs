using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Neon {
    sealed class SettingsStorage {
        readonly string app, roaming, legacy, temp;
        readonly string appPreference, userPreference;
        internal string Mode { get; private set; }
        internal string Folder { get; private set; }

        internal SettingsStorage(string executableDirectory, string roamingRoot, string localRoot, string tempRoot) {
            app=Path.GetFullPath(executableDirectory).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            temp=Path.GetFullPath(tempRoot).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
            roaming=Path.Combine(roamingRoot,"SideMeter");
            legacy=Path.Combine(localRoot,"SideMeter-1.4");
            appPreference=Path.Combine(app,"SideMeter.storage");
            using(var sha=SHA256.Create()) {
                var id=sha.ComputeHash(Encoding.UTF8.GetBytes(app.ToUpperInvariant()));
                userPreference=Path.Combine(roaming,"Locations",BitConverter.ToString(id).Replace("-","")+".txt");
            }
            Mode="auto";
        }

        static bool Valid(string mode) { return mode=="auto" || mode=="portable" || mode=="user"; }
        static bool HasData(string path) {
            return File.Exists(Path.Combine(path,"settings.json")) || Directory.Exists(Path.Combine(path,"WebView"));
        }
        static bool Writable(string directory) {
            try {
                Directory.CreateDirectory(directory);
                var test=Path.Combine(directory,".sidemeter-"+Guid.NewGuid().ToString("N")+".tmp");
                using(new FileStream(test,FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)) {}
                return true;
            } catch(IOException) { return false; }
            catch(UnauthorizedAccessException) { return false; }
        }
        bool Temporary { get { return app.StartsWith(temp,StringComparison.OrdinalIgnoreCase); } }
        string Portable { get { return Path.Combine(app,"Data"); } }
        string UserFolder { get { return !HasData(roaming) && HasData(legacy)?legacy:roaming; } }
        internal string Open() {
            var file=File.Exists(userPreference)?userPreference:appPreference;
            Mode=File.Exists(file)?File.ReadAllText(file).Trim():"auto";
            if(!Valid(Mode)) Mode="auto";
            string user=UserFolder;
            bool preferPortable=Mode=="portable" || (Mode=="auto" && (HasData(Portable) || !HasData(user)));
            if(preferPortable && !Temporary && Writable(app) && Writable(Portable)) Folder=Portable;
            else {
                if(!Writable(user)) throw new IOException("Cannot write SideMeter settings: "+user);
                Folder=user;
            }
            return Folder;
        }
        internal void Select(string mode) {
            if(!Valid(mode)) throw new ArgumentException("Unknown storage mode.");
            if(mode=="portable" && (Temporary || !Writable(app) || !Writable(Portable)))
                throw new IOException(Portable);
            if(mode=="user" && !Writable(UserFolder)) throw new IOException(UserFolder);
            string file=File.Exists(userPreference) || Temporary || !Writable(app)?userPreference:appPreference;
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            WriteAtomic(file,mode);
            Mode=mode;
        }
        internal static void WriteAtomic(string file,string value) {
            string scratch=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(scratch,value);
                if(File.Exists(file)) File.Replace(scratch,file,null);
                else File.Move(scratch,file);
            } finally { if(File.Exists(scratch)) File.Delete(scratch); }
        }
    }
}
