using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace Neon {
    class Settings {
        public string Mode {get;set;} public string Screen {get;set;} public string Disk {get;set;} public bool Reserve {get;set;}
        public string Language {get;set;}
        public string Theme {get;set;}
        public WindowPlacement Window {get;set;}
        public Settings() { Mode="pro"; Reserve=true; }
    }
    class ProfileEntry { public string id {get;set;} public string name {get;set;} }
    class ProfileIndex {
        public string active {get;set;} public string basis {get;set;} public ProfileEntry[] profiles {get;set;}
    }
    static class Program {
        public const string ProductName="SideMeter 1.0.3";
        internal const string RepositoryUrl="https://github.com/vin-xu/SideMeter";
        internal static SettingsStorage Storage=new SettingsStorage(AppDomain.CurrentDomain.BaseDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),Path.GetTempPath());
        public static string Folder;
        [STAThread] static int Main(string[] args) {
            if(args.Length==2 && args[0]=="--probe") {
                try {
                    using(var sensors=new Telemetry("") {QueryFeatureLevel=true}) {
                        sensors.Read(); sensors.WaitForInventory(5000); sensors.Read(); Thread.Sleep(1200);
                        File.WriteAllText(args[1],new JavaScriptSerializer().Serialize(sensors.Read()));
                    }
                    return 0;
                } catch(IOException ex) { Console.Error.WriteLine(ex.Message); return 2; }
                catch(UnauthorizedAccessException ex) { Console.Error.WriteLine(ex.Message); return 2; }
            }
            using(var mutex=new Mutex(false,@"Local\SideMeter"))
            {
                try { if(!mutex.WaitOne(0)) return 0; } catch(AbandonedMutexException) {}
                try {
                    Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                    Folder=Storage.Open();
                    using(var bar=new Bar()) Application.Run(bar);
                } catch(Exception e) { MessageBox.Show(e.Message,ProductName); return 1; }
                finally { mutex.ReleaseMutex(); }
            }
            return 0;
        }
    }
    sealed class Bar : Form {
        string Address { get { return "https://neon.local/"+(settings.Language=="zh-CN"?"":settings.Language+"/")+"live.html"; } }
        bool showLanguageMenu;
        string T(string text) {return Language.Text(settings.Language,text);}
        readonly JavaScriptSerializer json=new JavaScriptSerializer();
        readonly string config=Path.Combine(Program.Folder,"settings.json");
        Settings settings;
        static readonly string[][] Presets={new[]{"basic","简洁"},new[]{"normal","普通"},new[]{"pro","专业版"},new[]{"advanced","全量"}};
        ProfileIndex profileIndex;
        readonly Dock dock;
        readonly NotifyIcon tray;
        readonly ContextMenuStrip menu=new ContextMenuStrip();
        readonly CancellationTokenSource stop=new CancellationTokenSource();
        readonly Telemetry sensors;
        Disk[] listedDisks;
        readonly SensorConnection hardware=new SensorConnection();
        readonly System.Windows.Forms.Timer webStartup=new System.Windows.Forms.Timer{Interval=15000};
        CoreWebView2Controller controller;
        CoreWebView2 view;
        Task loop;
        System.Collections.Generic.Dictionary<string,object> latest;
        int height=152;
        bool ready,closing,layoutPending,webFailureQueued;
        bool changingMode,windowMaximized;
        int webGeneration;
        static bool loaderConfigured;
        public Bar() {
            try { settings=json.Deserialize<Settings>(File.ReadAllText(config)); } catch { }
            if(settings==null) settings=new Settings();
            if(!Presets.Any(p=>p[0]==settings.Mode)) settings.Mode="normal";
            if(!Language.Valid(settings.Language)) settings.Language="zh-CN";
            if(settings.Theme!="light") settings.Theme="dark";
            sensors=new Telemetry(settings.Disk);
            Text=Program.ProductName; BackColor=Color.FromArgb(8,12,18);
            AutoScaleMode=AutoScaleMode.None; StartPosition=FormStartPosition.Manual;
            dock=new Dock(this);
            ApplyWindowStyle();
            if(settings.Reserve) {
                var r=Target().Bounds; Bounds=new Rectangle(r.X,r.Y,r.Width,height);
            } else RestoreWindow(null);
            SetTheme(settings.Theme);
            webStartup.Tick+=(s,e)=>QueueWebFailure();
            Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            tray=new NotifyIcon{Text=Text,Icon=Icon,Visible=true,ContextMenuStrip=menu};
            menu.Opening+=(s,e)=>BuildMenu();
            tray.DoubleClick+=(s,e)=>menu.Show(Cursor.Position);
            Shown+=async(s,e)=>{
                latest=new Dictionary<string,object>{ {"stamp",DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()} };
                WindowsMetrics.Ram(latest);
                Position();
                loop=Collect(stop.Token);
                await StartWeb();
            };
        }
        Screen Target() {
            var all=Screen.AllScreens;
            return all.FirstOrDefault(s=>s.DeviceName==settings.Screen)
                ?? all.FirstOrDefault(s=>!s.Primary && s.Bounds.Height>s.Bounds.Width)
                ?? all.FirstOrDefault(s=>!s.Primary) ?? Screen.PrimaryScreen;
        }
        protected override bool ShowWithoutActivation { get { return settings!=null && settings.Reserve; } }
        protected override CreateParams CreateParams {
            get {
                var cp=base.CreateParams;
                // Change the taskbar style in place so the WebView keeps its parent HWND.
                if(settings!=null && settings.Reserve) cp.ExStyle=(cp.ExStyle & ~0x40000) | 0x80;
                return cp;
            }
        }
        void ApplyWindowStyle() {
            MinimumSize=Size.Empty;
            FormBorderStyle=settings.Reserve?FormBorderStyle.None:FormBorderStyle.Sizable;
            TopMost=settings.Reserve;
            if(IsHandleCreated) UpdateStyles();
        }
        void RememberWindow() {
            if(settings.Reserve) return;
            var bounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
            if(bounds.Width>0 && bounds.Height>0)
                settings.Window=WindowPlacement.Capture(bounds,windowMaximized);
        }
        void RestoreWindow(Screen selected) {
            var saved=settings.Window;
            var screen=selected ?? (saved==null?null:Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==saved.Display)) ?? Target();
            int dpi=WindowPlacement.ScreenDpi(screen);
            WindowState=FormWindowState.Normal;
            MinimumSize=WindowPlacement.Minimum(dpi);
            Bounds=WindowPlacement.Restore(saved,screen,dpi);
            windowMaximized=saved!=null && saved.Maximized;
            if(windowMaximized) WindowState=FormWindowState.Maximized;
        }
        bool saveErrorShown;
        void Save() {
            try {
                SettingsStorage.WriteAtomic(config,json.Serialize(settings));
                saveErrorShown=false;
            } catch(IOException error) { ReportSaveError(error); }
            catch(UnauthorizedAccessException error) { ReportSaveError(error); }
        }
        void ReportSaveError(Exception error) {
            if(saveErrorShown) return;
            saveErrorShown=true;
            MessageBox.Show(this,T("设置已在本次运行生效，但无法保存。")+Environment.NewLine+config+
                Environment.NewLine+error.Message,Program.ProductName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        void ReceiveProfiles(string message) {
            ProfileIndex index;
            try { index=json.Deserialize<ProfileIndex>(message); } catch(ArgumentException) {return;} catch(InvalidOperationException) {return;}
            if(index==null || !Presets.Any(p=>p[0]==index.basis) || index.profiles==null) return;
            profileIndex=index;
            if(settings.Mode!=index.basis){settings.Mode=index.basis;Save();}
        }
        void AddProfileChoice(ToolStripMenuItem parent,string id,string name) {
            var item=(ToolStripMenuItem)parent.DropDownItems.Add(name.Replace("&","&&"),null,(s,e)=>TryWeb(()=>view.PostWebMessageAsString("select:"+id)));
            item.Checked=id==(profileIndex==null?settings.Mode:profileIndex.active);
        }
        void SelectDisplay(string name) {
            settings.Screen=name;
            if(settings.Reserve) dock.Unregister();
            else {
                RememberWindow();
                changingMode=true;
                try { RestoreWindow(Target()); } finally { changingMode=false; }
                RememberWindow();
            }
            Save(); Position();
        }
        string DisplayLabel(Screen screen) {
            var bounds=screen.Bounds;
            return screen.DeviceName.Substring(4)+" · "+T(screen.Primary?"主屏":"副屏")+" · "+bounds.Width+" × "+bounds.Height;
        }
        void SelectDisk(string key) {
            settings.Disk=key; sensors.PreferredDisk=key; Save();
        }
        void SetReserve(bool value) {
            if(settings.Reserve==value) {
                if(value) { dock.InvalidateRegistration(); Position(); }
                return;
            }
            changingMode=true;
            try {
                if(!settings.Reserve) RememberWindow();
                bool visible=Visible;
                if(visible) Hide();
                if(settings.Reserve) dock.Unregister();
                WindowState=FormWindowState.Normal;
                settings.Reserve=value;
                ApplyWindowStyle();
                if(!value) RestoreWindow(null);
                if(visible) Show();
            } finally { changingMode=false; }
            Save(); Position();
        }
        void SetTheme(string theme) {
            if(theme!="dark" && theme!="light") return;
            if(settings.Theme!=theme) {settings.Theme=theme;Save();}
            BackColor=SystemInformation.HighContrast?SystemColors.Window:
                theme=="light"?Color.FromArgb(246,249,250):Color.FromArgb(13,21,28);
            TryWeb(()=>{
                controller.DefaultBackgroundColor=BackColor;
                view.PostWebMessageAsJson(json.Serialize(new {theme=theme}));
            });
        }
        void SetLanguage(string code,bool showMenu) {
            if(!Language.Valid(code) || settings.Language==code || closing) return;
            settings.Language=code; Save();
            if(view==null) return;
            ready=false; lastScreenMetrics=null; showLanguageMenu=showMenu;
            webStartup.Start(); TryWeb(()=>view.Navigate(Address));
        }
        void SystemCommand(string command) {
            if(command.StartsWith("storage:")) {
                var mode=command.Substring(8);
                if(mode!="auto" && mode!="portable" && mode!="user") return;
                try { Program.Storage.Select(mode); }
                catch(IOException error) { StorageError(error); }
                catch(UnauthorizedAccessException error) { StorageError(error); }
            }
            if(command=="repository") { OpenRepository(); return; }
            if(command.StartsWith("language:")) {SetLanguage(command.Substring(9),true);return;}
            if(command=="exit"){Close();return;}
            if(command.StartsWith("theme:")) SetTheme(command.Substring(6));
            else if(command=="reserve:on" || command=="reserve:off") SetReserve(command=="reserve:on");
            else if(command.StartsWith("display:")) {
                string name=command.Substring(8);
                if(name=="" || Screen.AllScreens.Any(s=>s.DeviceName==name)) SelectDisplay(name==""?null:name);
            } else if(command.StartsWith("disk:")) {
                string key=command.Substring(5);
                if(key=="" || sensors.Disks.Any(d=>d.Key==key)) SelectDisk(key==""?null:key);
            }
            if(ready) TryWeb(SendSystemState);
        }
        void SendSystemState() {
            listedDisks=sensors.Disks;
            view.PostWebMessageAsJson(json.Serialize(new {system=new {
                language=settings.Language,languages=Language.Names,display=settings.Screen, disk=settings.Disk, reserve=settings.Reserve, theme=settings.Theme,
                storageMode=Program.Storage.Mode,storageFolder=Program.Folder,
                displays=Screen.AllScreens.Select(s=>new {key=s.DeviceName,label=DisplayLabel(s)}).ToArray(),
                disks=listedDisks.Select(d=>new {key=d.Key,label=T("磁盘")+" "+d.Number+" · "+d.Name}).ToArray()
            }}));
        }
        void StorageError(Exception error) {
            MessageBox.Show(this,T("无法使用所选位置，请检查目录和写入权限。")+Environment.NewLine+error.Message,
                Program.ProductName,MessageBoxButtons.OK,MessageBoxIcon.Warning);
        }
        void BuildMenu() {
            while(menu.Items.Count>0) { var item=menu.Items[0]; menu.Items.RemoveAt(0); item.Dispose(); }
            if(ready) {
                menu.Items.Add(T("自定义当前方案…"),null,(s,e)=>{Activate();TryWeb(()=>view.PostWebMessageAsString("customize"));});
                var modes=new ToolStripMenuItem(T("显示方案"));menu.Items.Add(modes);
                foreach(var p in Presets) AddProfileChoice(modes,p[0],T(p[1]));
                if(profileIndex!=null && profileIndex.profiles.Length>0) {
                    modes.DropDownItems.Add(new ToolStripSeparator());
                    foreach(var p in profileIndex.profiles) {
                        if(p!=null && !String.IsNullOrEmpty(p.id) && !String.IsNullOrEmpty(p.name)) AddProfileChoice(modes,p.id,p.name);
                    }
                }
            }
            menu.Items.Add(new ToolStripSeparator());
            var languages=new ToolStripMenuItem(T("语言 / Language"));menu.Items.Add(languages);
            foreach(var entry in Language.Names) {
                var choice=(ToolStripMenuItem)languages.DropDownItems.Add(entry.Value,null,(s,e)=>SetLanguage(entry.Key,false));
                choice.Checked=entry.Key==settings.Language;
            }
            var themes=new ToolStripMenuItem(T("配色主题"));menu.Items.Add(themes);
            foreach(var theme in new[]{"dark","light"}) {
                var entry=(ToolStripMenuItem)themes.DropDownItems.Add(T(theme=="light"?"浅色":"深色"),null,(s,e)=>SetTheme(theme));
                entry.Checked=settings.Theme==theme;
            }
            var displays=new ToolStripMenuItem(T("显示器")); menu.Items.Add(displays);
            var autoDisplay=(ToolStripMenuItem)displays.DropDownItems.Add(T("自动选择副屏"),null,(s,e)=>{
                SelectDisplay(null);});
            autoDisplay.Checked=!Screen.AllScreens.Any(s=>s.DeviceName==settings.Screen);
            foreach(var screen in Screen.AllScreens) {
                var entry=(ToolStripMenuItem)displays.DropDownItems.Add(DisplayLabel(screen),null,(s,e)=>{
                    SelectDisplay(screen.DeviceName);});
                entry.Checked=screen.DeviceName==settings.Screen;
            }
            var disks=new ToolStripMenuItem(T("监控硬盘")); menu.Items.Add(disks);
            var autoDisk=(ToolStripMenuItem)disks.DropDownItems.Add(T("自动选择系统盘"),null,(s,e)=>SelectDisk(null));
            autoDisk.Checked=!sensors.Disks.Any(d=>d.Key==settings.Disk);
            foreach(var disk in sensors.Disks) {
                var item=(ToolStripMenuItem)disks.DropDownItems.Add(T("磁盘")+" "+disk.Number+" · "+disk.Name,null,(s,e)=>{
                    SelectDisk(disk.Key);});
                item.Checked=settings.Disk==disk.Key;
            }
            var window=new ToolStripMenuItem(T("窗口")); menu.Items.Add(window);
            ((ToolStripMenuItem)window.DropDownItems.Add(T("独立窗口"),null,(s,e)=>SystemCommand("reserve:off"))).Checked=!settings.Reserve;
            ((ToolStripMenuItem)window.DropDownItems.Add(T("预留顶部空间"),null,(s,e)=>SystemCommand("reserve:on"))).Checked=settings.Reserve;
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(T("官方仓库")+" · Vincent Xu",null,(s,e)=>OpenRepository());
            menu.Items.Add(T("退出")+Program.ProductName,null,(s,e)=>Close());
        }
        void OpenRepository() {
            try {
                using(Process.Start(new ProcessStartInfo(Program.RepositoryUrl){UseShellExecute=true})) {}
            } catch(System.ComponentModel.Win32Exception) {
                MessageBox.Show(this,Program.RepositoryUrl,T("官方仓库"));
            } catch(InvalidOperationException) {
                MessageBox.Show(this,Program.RepositoryUrl,T("官方仓库"));
            }
        }
        static void PrepareFixedRuntime(string path) {
            int build;
            var version=Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion","CurrentBuildNumber","");
            if(!Int32.TryParse(Convert.ToString(version),out build) || build>=22000) return;
            // Windows 10 WebView2 renderers need inherited read/execute access to the fixed runtime.
            var acl=Directory.GetAccessControl(path);
            var inherit=InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            var existing=acl.GetAccessRules(true,true,typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().ToArray();
            bool changed=false;
            foreach(string sid in new[]{"S-1-15-2-1","S-1-15-2-2"}) {
                if(existing.Any(r=>r.IdentityReference.Value==sid && r.AccessControlType==AccessControlType.Allow &&
                    (r.FileSystemRights & FileSystemRights.ReadAndExecute)==FileSystemRights.ReadAndExecute &&
                    (r.InheritanceFlags & inherit)==inherit && r.PropagationFlags==PropagationFlags.None)) continue;
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid),FileSystemRights.ReadAndExecute,
                    inherit,PropagationFlags.None,AccessControlType.Allow));
                changed=true;
            }
            if(changed) Directory.SetAccessControl(path,acl);
        }
        async Task StartWeb() {
            int generation=++webGeneration;
            webStartup.Start();
            try {
                string dir=AppDomain.CurrentDomain.BaseDirectory;
                if(!loaderConfigured) {
                    CoreWebView2Environment.SetLoaderDllFolderPath(dir);
                    loaderConfigured=true;
                }
                var fixedPath=Path.Combine(dir,"WebView2Runtime");
                string browserFolder=null;
                if(File.Exists(Path.Combine(fixedPath,"msedgewebview2.exe"))) {
                    try { PrepareFixedRuntime(fixedPath); browserFolder=fixedPath; }
                    catch(UnauthorizedAccessException) { } // Read-only media can still use the system runtime.
                    catch(PlatformNotSupportedException) { }
                }
                string profile=Path.Combine(Program.Folder,"WebView");
                CoreWebView2Environment env=null;
                if(browserFolder!=null) {
                    try { env=await CoreWebView2Environment.CreateAsync(browserFolder,profile,null); }
                    catch(Exception error) { Debug.WriteLine(error.Message); }
                }
                if(closing || generation!=webGeneration) return;
                if(env==null) env=await CoreWebView2Environment.CreateAsync(null,profile,null);
                if(closing || generation!=webGeneration) return;
                var created=await env.CreateCoreWebView2ControllerAsync(Handle);
                if(closing || generation!=webGeneration) {created.Close();return;}
                controller=created;
                controller.IsVisible=false;
                controller.DefaultBackgroundColor=BackColor; controller.Bounds=ClientRectangle;
                view=controller.CoreWebView2;
                SetMemoryTarget(ContainsFocus);
                view.Settings.AreDevToolsEnabled=false; view.Settings.IsStatusBarEnabled=false; view.Settings.IsZoomControlEnabled=false;
                view.Settings.AreDefaultContextMenusEnabled=false;
                view.SetVirtualHostNameToFolderMapping("neon.local",Path.Combine(dir,"ui"),CoreWebView2HostResourceAccessKind.DenyCors);
                view.NavigationStarting+=(s,e)=>{if(e.Uri!=Address) e.Cancel=true;};
                view.NewWindowRequested+=(s,e)=>e.Handled=true;
                view.ProcessFailed+=(s,e)=>{
                    if(generation==webGeneration && (e.ProcessFailedKind==CoreWebView2ProcessFailedKind.BrowserProcessExited ||
                        e.ProcessFailedKind==CoreWebView2ProcessFailedKind.RenderProcessExited)) QueueWebFailure();
                };
                view.NavigationCompleted+=(s,e)=>{if(generation==webGeneration && !e.IsSuccess && !ready) QueueWebFailure();};
                view.WebMessageReceived+=(s,e)=>{
                    if(closing || generation!=webGeneration || e.Source!=Address) return;
                    string message;
                    try { message=e.TryGetWebMessageAsString(); } catch(ArgumentException) { return; }
                    if(message!=null) TryWeb(()=>ReceiveMessage(message));
                };
                view.Navigate(Address);
            } catch(Exception ex) {
                Debug.WriteLine(ex);
                if(!closing && generation==webGeneration) QueueWebFailure();
            }
        }
        async void EnableSensors(bool install) { await hardware.Start(install); }
        void ReceiveMessage(string msg) {
            if(msg=="system:sensors:on" || msg=="system:sensors:install") EnableSensors(msg=="system:sensors:install");
            else if(msg=="system:sensors:off") {hardware.Stop();SystemCommand("read");}
            else if(msg.StartsWith("system:")) SystemCommand(msg.Substring(7));
            else if(msg.StartsWith("profiles:")) ReceiveProfiles(msg.Substring(9));
            else if(msg=="feature:on" || msg=="feature:off") sensors.QueryFeatureLevel=msg=="feature:on";
            else if(msg=="ready") {
                webStartup.Stop(); controller.IsVisible=true;
                ready=true; Position();
                view.PostWebMessageAsJson(json.Serialize(new {initialMode=settings.Mode,theme=settings.Theme,showLanguageMenu=showLanguageMenu}));
                showLanguageMenu=false; Push();
            } else if(settings.Reserve && msg.StartsWith("height:")) {
                int value;
                if(Int32.TryParse(msg.Substring(7),out value) && value>=30 && height!=value) {height=value;Position();}
            }
        }
        bool canSetMemoryTarget=true;
        void SetMemoryTarget(bool active) {
            if(view==null || !canSetMemoryTarget || closing) return;
            try { view.MemoryUsageTargetLevel=active?CoreWebView2MemoryUsageTargetLevel.Normal:CoreWebView2MemoryUsageTargetLevel.Low; }
            catch(NotImplementedException) {canSetMemoryTarget=false;}
            catch(NotSupportedException) {canSetMemoryTarget=false;}
            catch(COMException) {canSetMemoryTarget=false;}
            catch(InvalidOperationException) {QueueWebFailure();}
        }
        protected override void OnActivated(EventArgs e) {base.OnActivated(e); SetMemoryTarget(true);}
        protected override void OnDeactivate(EventArgs e) {base.OnDeactivate(e); SetMemoryTarget(false);}
        void QueueWebFailure() {
            if(closing || webFailureQueued) return;
            webFailureQueued=true;
            BeginInvoke((Action)(async ()=>{
                if(closing) return;
                bool wasReady=ready;
                CloseWeb();
                if(!wasReady) {
                    MessageBox.Show(this,T("无法加载完整仪表盘。请确认已安装 Microsoft Edge WebView2 运行时，并检查程序的 ui 文件夹。"),Program.ProductName,MessageBoxButtons.OK,MessageBoxIcon.Error);
                    Close();
                    return;
                }
                webFailureQueued=false;
                await StartWeb();
            }));
        }
        void TryWeb(Action action) {
            if(view==null || closing || webFailureQueued) return;
            try { action(); }
            catch(COMException) { QueueWebFailure(); } catch(InvalidOperationException) { QueueWebFailure(); }
        }
        void CloseWeb() {
            ++webGeneration;
            webStartup.Stop();
            var old=controller;
            view=null; controller=null; ready=false; lastScreenMetrics=null; profileIndex=null;
            if(old!=null) try { old.Close(); } catch(COMException) {} catch(InvalidOperationException) {}
        }
        async Task Collect(CancellationToken token) {
            try {
                while(!token.IsCancellationRequested) {
                    try { latest=await Task.Run(()=>sensors.Read()); }
                    catch(Exception ex) { latest=new Dictionary<string,object>(); Debug.WriteLine(ex.Message); }
                    if(token.IsCancellationRequested) break;
                    Push();
                    await Task.Delay(1000,token);
                }
            } catch(OperationCanceledException) {} finally { sensors.Dispose(); }
        }
        void Push() {
            if(closing || !ready) return;
            var current=sensors.Disks;
            if(listedDisks!=null && current!=listedDisks) {
                var previous=listedDisks;
                listedDisks=current;
                if(current.Length!=previous.Length || current.Where((d,i)=>d.Key!=previous[i].Key || d.Number!=previous[i].Number || d.Name!=previous[i].Name).Any())
                    TryWeb(SendSystemState);
            }
            var data=latest==null?new Dictionary<string,object>():new Dictionary<string,object>(latest);
            hardware.Apply(data); Language.LocalizeSample(settings.Language,data);
            TryWeb(()=>view.PostWebMessageAsJson(json.Serialize(new {
                data=data,uptimeSeconds=WindowsMetrics.GetTickCount64()/1000UL
            })));
        }
        string lastScreenMetrics;
        void Position() {
            if(closing || changingMode || !IsHandleCreated || WindowState==FormWindowState.Minimized) return;
            var screen=settings.Reserve?Target():Screen.FromControl(this);
            var bounds=screen.Bounds;
            var dpi=Neon.Dock.WindowDpi(this);
            int limit=Math.Max(40,bounds.Height-(int)(80*dpi/96));
            dock.Set(screen,Math.Min(height,limit),settings.Reserve);
            if(!ready || view==null) return;
            var message=json.Serialize(new {screenMetrics=new {width=bounds.Width,height=bounds.Height,dpi=dpi,windowed=!settings.Reserve}});
            if(message!=lastScreenMetrics) {lastScreenMetrics=message;TryWeb(()=>view.PostWebMessageAsJson(message));}
        }
        void QueueLayout() {
            if(layoutPending || closing || changingMode || !IsHandleCreated || dock==null) return;
            layoutPending=true; BeginInvoke((Action)(()=>{layoutPending=false;Position();}));
        }
        protected override void WndProc(ref Message m) {
            base.WndProc(ref m);
            if(dock==null || closing) return;
            if(m.Msg==0x02e0 && !changingMode && !settings.Reserve) {
                MinimumSize=WindowPlacement.Minimum((int)(m.WParam.ToInt64() & 0xffff));
                if(WindowState==FormWindowState.Normal && m.LParam!=IntPtr.Zero) {
                    var r=(NativeRect)Marshal.PtrToStructure(m.LParam,typeof(NativeRect));
                    var suggested=Rectangle.FromLTRB(r.left,r.top,r.right,r.bottom);
                    if(Bounds!=suggested) Bounds=suggested;
                }
            }
            if((m.Msg==0x0219 && m.WParam.ToInt32()==7) || (m.Msg==0x0218 && m.WParam.ToInt32()==18))
                sensors.DevicesChanged();
            if(m.Msg==dock.TaskbarCreated) { dock.InvalidateRegistration();QueueLayout(); }
            if((m.Msg==dock.Message && m.WParam.ToInt32()==1) || m.Msg==0x007e || m.Msg==0x02e0) QueueLayout();
            if(m.Msg==0x0047) { dock.Notify(9); TryWeb(()=>controller.NotifyParentWindowPositionChanged()); }
            if(m.Msg==6) dock.Notify(6);
        }
        [StructLayout(LayoutKind.Sequential)] struct NativeRect { public int left,top,right,bottom; }
        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if(!changingMode && settings!=null && !settings.Reserve && WindowState!=FormWindowState.Minimized)
                windowMaximized=WindowState==FormWindowState.Maximized;
            TryWeb(()=>controller.Bounds=ClientRectangle);
        }
        protected override void OnLocationChanged(EventArgs e) {
            base.OnLocationChanged(e);
            if(ready && !settings.Reserve) QueueLayout();
        }
        protected override void OnResizeEnd(EventArgs e) {
            base.OnResizeEnd(e);
            if(!closing && !changingMode && !settings.Reserve) { RememberWindow(); Save(); }
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            if(dock!=null) { dock.Unregister(); dock.InvalidateRegistration(); }
            base.OnHandleDestroyed(e);
        }
        bool closedSampler;
        protected override async void OnFormClosing(FormClosingEventArgs e) {
            if(closing && !closedSampler) {e.Cancel=true;return;}
            if(!closing && !settings.Reserve) { RememberWindow(); Save(); }
            if(!closing && loop!=null && !loop.IsCompleted) {
                e.Cancel=true;closing=true;stop.Cancel();hardware.Stop();dock.Unregister();tray.Visible=false;
                await Task.WhenAny(loop,Task.Delay(5000));
                closedSampler=true;BeginInvoke((Action)Close);return;
            }
            closing=true;stop.Cancel(); hardware.Stop(); dock.Unregister(); tray.Visible=false; tray.Dispose();
            CloseWeb(); webStartup.Dispose(); menu.Dispose(); stop.Dispose(); if(loop==null) sensors.Dispose();
            base.OnFormClosing(e);
        }
    }
}
