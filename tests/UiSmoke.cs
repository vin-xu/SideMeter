using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Run the shipping window, navigation bridge and sampler with a disposable user profile.
internal static class UiSmoke {
    const BindingFlags Fields = BindingFlags.NonPublic | BindingFlags.Instance;
    static CoreWebView2 view;
    static int status = 1;
    static readonly JavaScriptSerializer json = new JavaScriptSerializer();
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode)]
    static extern IntPtr GetModuleHandle(string module);

    [STAThread]
    static int Main(string[] args) {
        var app = Assembly.LoadFrom(args[0]);
        if(args[2]=="startup") { CheckCpuFallback(app); CheckWindowsGpu(app); }
        var program = app.GetType("Neon.Program", true);
        var folder=args[1];
        program.GetField("Folder").SetValue(null,folder);
        if(args[2]!="previous-save") {
            var storage=program.GetField("Storage",BindingFlags.Static|BindingFlags.NonPublic);
            var isolated=Activator.CreateInstance(storage.FieldType,BindingFlags.Instance|BindingFlags.NonPublic,null,
                new object[]{Path.Combine(folder,"app"),Path.Combine(folder,"roaming"),Path.Combine(folder,"temp")},null);
            storage.SetValue(null,isolated);
            if(args[2]=="upgrade") {
                folder=(string)storage.FieldType.GetMethod("Open",BindingFlags.NonPublic|BindingFlags.Instance).Invoke(isolated,null);
                program.GetField("Folder").SetValue(null,folder);
            }
        }
        if(args[2]=="duplicate-launch")
            return (int)app.EntryPoint.Invoke(null,new object[]{new string[0]});
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var type=app.GetType("Neon.Bar",true);
        using (var bar = (Form)Activator.CreateInstance(type)) {
            bar.Opacity = 0.01;
            if(args[2]!="workarea" && args[2]!="window-restart") bar.TopMost = false;
            bar.Shown += async (s, e) => {
                try {
                    var clock = Stopwatch.StartNew();
                    while (view == null && clock.Elapsed.TotalSeconds < 30) {
                        view = (CoreWebView2)bar.GetType().GetField("view", Fields).GetValue(bar);
                        if (view == null) await Task.Delay(100);
                    }
                    if (view == null) throw new Exception("WebView2 startup timed out");
                    await Until("typeof library !== 'undefined' && library && latest.stamp && latest.ramTotal > 0");
                    if(args[2]=="languages" || args[2]=="language-restart") {
                        await CheckLanguages(bar,args[2]=="language-restart");
                        status=0;bar.Close();return;
                    }
                    if(args[2]=="workarea") {
                        await CheckWorkArea(bar);
                        await CheckDiskSelection(bar);
                        await CheckIndependentWindow(bar,folder);
                        status=0;bar.Close();return;
                    }
                    if(args[2]=="window-restart") {
                        await Until("windowed");
                        if(bar.WindowState!=FormWindowState.Maximized) throw new Exception("Maximized window state was lost on restart.");
                        bar.WindowState=FormWindowState.Normal;
                        var saved=json.Deserialize<int[]>(File.ReadAllText(Path.Combine(folder,"expected-bounds.json")));
                        var b=bar.Bounds;
                        if(new[]{b.X,b.Y,b.Width,b.Height}.Where((n,i)=>Math.Abs(n-saved[i])>2).Any())
                            throw new Exception("Restored bounds mismatch: "+b+" expected "+String.Join(",",saved));
                        Console.WriteLine("Window monitor, position, size and maximized state survived restart.");
                        status=0;bar.Close();return;
                    }
                    if(args[2]=="startup" || args[2]=="create") {
                        await Script("systemToggle.click();systemPage.querySelector('[data-group=reserve]').click()");
                        await Until("systemState && [...systemOptions.children].map(b=>b.dataset.command).join()==='reserve:on,reserve:off'");
                        await Script("systemToggle.click()");
                        type.GetMethod("BuildMenu",Fields).Invoke(bar,null);
                        var trayMenu=(ContextMenuStrip)type.GetField("menu",Fields).GetValue(bar);
                        if(trayMenu.Items.Cast<ToolStripItem>().Any(i=>i.Text.Contains("常驻面板") || i.Text.Contains("打开完整仪表盘")))
                            throw new Exception("Obsolete dashboard switch in tray menu.");
                        if(args[2]=="startup") {
                            await Script("systemToggle.click();systemPage.querySelector('[data-group=sensors]').click()");
                            await Until("systemOptions.querySelector('[data-command=\"sensors:on\"]') && latest.sensorStatus==='未启用'");
                            if(!Directory.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"HardwareSensors"))) {
                                await Script("systemOptions.querySelector('[data-command=\"sensors:on\"]').click()");
                                await Until("latest.sensorStatus.includes('重新解压') && !latest.sensorActive && latest.ramTotal>0");
                            }
                            else if(Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\PawnIO","Type",null)==null) {
                                await Script("systemOptions.querySelector('[data-command=\"sensors:on\"]').click()");
                                await Until("latest.sensorSetup==='confirm' && systemOptions.querySelector('[data-command=\"sensors:install\"]') && !latest.sensorActive");
                                await Script("systemOptions.querySelector('[data-command=\"sensors:off\"]').click()");
                                await Until("latest.sensorSetup==='idle' && systemOptions.querySelector('[data-command=\"sensors:on\"]').textContent==='启用硬件传感器' && latest.ramTotal>0");
                            }
                            status=0;bar.Close();return;
                        }
                    }
                    if(args[2]=="previous-save" || args[2]=="upgrade") {
                        if(args[2]=="previous-save")
                            await Script("profileToggle.click();profileName.value='Upgrade portrait';document.querySelector('#profile-copy').click()");
                        await Until("currentProfile()?.name==='Upgrade portrait'");
                        await Script("setSystemPage(true)");
                        await Until("systemState && systemState.reserve===false");
                        if(args[2]=="upgrade") await Until("windowed && !viewportBox.classList.contains('fitted-screen')");
                        Console.WriteLine("Previous-release settings and named profile verified.");
                        status=0;bar.Close();return;
                    }
                    while(GetModuleHandle("NeonMetrics.dll")==IntPtr.Zero && clock.Elapsed.TotalSeconds<30) await Task.Delay(100);
                    if (GetModuleHandle("NeonMetrics.dll") == IntPtr.Zero) throw new Exception("Native sensors failed to load.");
                    if (args[2] == "restore") {
                        await Until("document.documentElement.dataset.theme==='light' && getComputedStyle(document.documentElement).colorScheme==='light'");
                        await Until("currentProfile()?.name === 'Smoke profile'");
                        await Until(@"(()=>{const p=library.profiles.find(p=>p.name==='Legacy 130');
                            return p?.prefs.scale===100 && p.prefs.order[0]==='gpu' && p.prefs.hidden.includes('net') && p.prefs.density==='compact';
                        })()");
                        Console.WriteLine("Saved profile restored after process restart.");
                    } else {
                        await CheckLayouts();
                        await CheckProportionalScaling();
                        await CheckPortraitMenus();
                        await CheckLiveRowHeights();
                        string clockReset = await Script(@"(() => {
                            drawTrends({stamp:20000,gpu:'clock-test',engine3D:20},true);
                            drawTrends({stamp:19000,gpu:'clock-test',engine3D:10},true);
                            const points=tracks.get('engine3D').points;
                            return points.length===1 && points[0][0]===19000;
                        })()");
                        if (clockReset != "true") throw new Exception("Trend retained samples after a clock rollback.");
                        foreach (string mode in new[] {"basic","normal","pro","advanced"}) {
                            await Script("document.querySelector('[data-mode-choice=" + mode + "]').click()");
                            await Until("library.active === '" + mode + "' && strip.querySelectorAll('.module').length === 5");
                            if(mode=="pro") {
                                await Until("strip.querySelector('#card-gpu [data-field=vramPair]') && !strip.querySelector('#card-gpu [data-trend=vram]')");
                                await Until("[['diskReadTotal','磁盘本轮读取'],['diskWriteTotal','磁盘本轮写入'],['rxTotal','接口本轮接收'],['txTotal','接口本轮写入']].every(([id,label])=>strip.querySelector('[data-field='+id+']')?.closest('dd')?.previousElementSibling?.textContent===label)");
                            }
                            await Until("cpuSystemFields.every(([,id])=>Boolean(strip.querySelector('#card-cpu [data-field='+id+']'))===(activeMode==='advanced'))");
                        }
                        await Until("['processCount','threadCount','handleCount','uptimeSeconds'].every(id=>Boolean(strip.querySelector('#card-cpu [data-field='+id+']')?.textContent.match(/[0-9]/)))");
                        await Script("systemToggle.click()");
                        await Until("!systemPage.hidden && systemState?.displays.length > 0 && systemState.reserve === false");
                        await Script("systemToggle.click(); strip.querySelector('.more-disk').click()");
                        await Until("!detail.hidden");
                        await Script("strip.querySelector('.more-disk').click(); profileToggle.click(); profileName.value='Smoke profile'; document.querySelector('#profile-copy').click()");
                        await Until("currentProfile()?.name === 'Smoke profile' && !editor.hidden");
                        await CheckModeResets();
                        await CheckBatchProfiles();
                        await Script(@"(()=>{const stored=JSON.parse(localStorage.getItem(profileStoreKey)), p=structuredClone(stored.profiles.find(p=>p.id===stored.active));
                            p.id='p-'+crypto.randomUUID();p.name='Legacy 130';
                            Object.assign(p.prefs,{scale:130,order:['gpu','cpu','ram','disk','net'],hidden:['net'],density:'compact'});
                            stored.profiles.push(p);localStorage.setItem(profileStoreKey,JSON.stringify(stored));
                        })()");
                        await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                            "{\"width\":960,\"height\":1000,\"deviceScaleFactor\":1.5,\"mobile\":false}");
                        await Script("adaptDisplay({width:1440,height:2560,dpi:144})");
                        await Script("setLibrary(false,false);setEditor(false,false);arrangeRows()");
                        await Until("strip.querySelector('.module').getBoundingClientRect().width>0");
                        await SettleLayout();
                        const string widths="[...strip.querySelectorAll('.module')].map(c=>Math.round(c.getBoundingClientRect().width)).join()";
                        string before=await Script(widths);
                        await Script("systemToggle.click();systemPage.querySelector('[data-group=theme]').click()");
                        await Until("systemOptions.querySelector('[data-command=\"theme:light\"]')");
                        await Script("systemOptions.querySelector('[data-command=\"theme:light\"]').click()");
                        await Until("systemState.theme==='light' && document.documentElement.dataset.theme==='light'");
                        await Script("systemToggle.click()");
                        await SettleLayout();
                        string after=await Script(widths);
                        if(before!=after) throw new Exception("Changing the palette moved the cards: "+before+" / "+after);
                        await view.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
                        Console.WriteLine("Live samples, four presets, device menu, disk detail, profile creation and undo passed.");
                    }
                    if (args[2]=="restore") {
                        // Terminate only the renderer belonging to this test's unique user-data directory.
                        var renderer=view.Environment.GetProcessInfos().First(info=>info.Kind==CoreWebView2ProcessKind.Renderer);
                        using(var child=Process.GetProcessById(renderer.ProcessId)) child.Kill();
                        var timeout=Stopwatch.StartNew();
                        while(ReferenceEquals(view,type.GetField("view",Fields).GetValue(bar)) || !(bool)type.GetField("ready",Fields).GetValue(bar)) {
                            if(timeout.Elapsed.TotalSeconds>30) throw new TimeoutException("Full interface did not recover.");
                            await Task.Delay(100);
                        }
                        view=(CoreWebView2)type.GetField("view",Fields).GetValue(bar);
                        await Until("currentProfile()?.name === 'Smoke profile' && latest.ramTotal>0");
                        Console.WriteLine("Dashboard restored after renderer exit.");
                    }
                    if (args.Length>3 && args[3].Length>0) await Preview(args[3],false);
                    if (args.Length>4 && args[4].Length>0) await Preview(args[4],true);
                    if (args.Length>5 && args[5].Length>0) await Preview(args[5],true,2160);
                    if (args.Length>6 && args[6].Length>0) await Preview(args[6],true,1080,true);
                    // Close through the UI-to-native command used by the product.
                    if (await Script("systemPage.hidden") == "true") await Script("systemToggle.click()");
                    await Until("!systemPage.hidden");
                    await Script("setTimeout(() => systemPage.querySelector('[data-command=exit]').click(), 25)");
                    status = 0;
                } catch (Exception ex) {
                    Console.Error.WriteLine(ex.Message);
                    bar.Close();
                }
            };
            Application.Run(bar);
        }
        return status;
    }

    static Task<string> Script(string source) { return view.ExecuteScriptAsync(source); }
    static async Task CheckDiskSelection(Form bar) {
        await Script("systemPage.querySelector('[data-group=disk]').click()");
        await Until("systemOptions.querySelector('button[data-command=\"disk:\"]')");
        var sampler=bar.GetType().GetField("sensors",Fields).GetValue(bar);
        var inventory=sampler.GetType().GetProperty("Disks");
        var clock=Stopwatch.StartNew();
        while(((Array)inventory.GetValue(sampler,null)).Length==0 && clock.ElapsedMilliseconds<15000) await Task.Delay(100);
        if(((Array)inventory.GetValue(sampler,null)).Length<2) {
            Console.WriteLine("Fewer than two physical disks; skipping the multi-disk menu check.");
            return;
        }
        await Until("systemState.disks.length>=2 && systemOptions.children.length>=3");
        var keys=json.Deserialize<string[]>(await Script("systemState.disks.map(d=>d.key)")).Take(2).ToArray();
        foreach(string key in new[]{keys[0],keys[1],keys[0]}) {
            await Script("[...systemOptions.children].find(b=>b.dataset.command==="+json.Serialize("disk:"+key)+").click()");
            await Until("systemState.disk==="+json.Serialize(key)+" && latest.chosenDisk===systemState.disk && latest.disk");
            await Until("!latest.volumes || strip.querySelector('[data-device=disk] [data-field=volumes]')?.textContent===latest.volumes");
            Console.WriteLine("Menu selected "+await Script("[latest.disk,latest.volumes]"));
        }
    }
    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo {
        public int size;
        public RectangleEdges bounds, work;
        public uint flags;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct RectangleEdges { public int left, top, right, bottom; }
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)] static extern int GetWindowLong(IntPtr window,int index);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);

    static void CheckWindowStyle(Form bar,bool reserved) {
        int style=GetWindowLong(bar.Handle,-20);
        if(bar.TopMost!=reserved || ((style & 0x80)!=0)!=reserved || ((style & 0x40000)!=0)==reserved ||
           bar.FormBorderStyle!=(reserved?FormBorderStyle.None:FormBorderStyle.Sizable))
            throw new Exception("Unexpected frame/taskbar style: "+style.ToString("X")+" "+bar.FormBorderStyle);
    }
    static async Task CheckIndependentWindow(Form bar,string folder) {
        await Script("setSystemPage(false);selectProfile('advanced')");
        await Until("windowed && activeMode==='advanced' && strip.querySelectorAll('.module').length===5");
        foreach(var screen in Screen.AllScreens) {
            var work=screen.WorkingArea;
            bar.Location=new Point(work.Left+35,work.Top+45);
            await Task.Delay(200);
            // Crossing to a lower DPI can briefly leave most of a large window on the original screen.
            bar.Bounds=new Rectangle(work.Left+35,work.Top+45,Math.Min(work.Width-40,520),Math.Min(work.Height-50,400));
            if(Screen.FromControl(bar).DeviceName!=screen.DeviceName) throw new Exception("Window could not move to "+screen.DeviceName);
            double scale=GetDpiForWindow(bar.Handle)/96.0;
            await Until("Math.abs(devicePixelRatio-"+json.Serialize(scale)+")<0.02");
            foreach(int width in new[]{340,740,1100}) {
                int pixels=Math.Min(work.Width-40,(int)Math.Round(width*scale));
                bar.Size=new Size(pixels,Math.Min(work.Height-50,(int)Math.Round(340*scale)));
                var desired=bar.Bounds;
                int css=(int)Math.Round(bar.ClientSize.Width/scale);
                await Until("Math.abs(innerWidth-"+css+")<3 && !viewportBox.classList.contains('fitted-screen')");
                await Until(@"(()=>{const cards=[...strip.querySelectorAll('.module')],rows=[...strip.children];
                    return cards.map(c=>c.dataset.device).join()===preferences.order.join() &&
                        document.documentElement.scrollWidth<=innerWidth+1 && rows.every(r=>!r.style.height) &&
                        cards.every(c=>c.getBoundingClientRect().right<=innerWidth+1) &&
                        (innerWidth<490 ? rows.length===5 : innerWidth<660 || rows.length<5);
                })()");
                if(width==340) {
                    await Until("document.scrollingElement.scrollHeight>innerHeight && [...strip.querySelectorAll('.module')].every(c=>c.scrollHeight<=c.clientHeight+2)");
                    await Script("scrollTo(0,document.scrollingElement.scrollHeight)");
                    await Until("scrollY>0 && strip.lastElementChild.getBoundingClientRect().bottom<=innerHeight+2");
                    await Script("scrollTo(0,0)");
                }
                await Script("bridge.postMessage('height:999')");
                await Task.Delay(100);
                if(bar.Bounds!=desired) throw new Exception("Web content moved or resized the independent window.");
                Console.WriteLine("Independent window: {0} at {1}%: client {2} CSS px, {3} rows",screen.DeviceName,scale*100,css,await Script("strip.children.length"));
            }
        }
        await CheckWindowScaling();
        var area=Screen.FromControl(bar).WorkingArea;
        double dpi=GetDpiForWindow(bar.Handle)/96.0;
        bar.Bounds=new Rectangle(area.Left+51,area.Top+63,Math.Min(area.Width-65,(int)(620*dpi)),Math.Min(area.Height-77,(int)(370*dpi)));
        var b=bar.Bounds;
        File.WriteAllText(Path.Combine(folder,"expected-bounds.json"),json.Serialize(new[]{b.X,b.Y,b.Width,b.Height}));
        bar.WindowState=FormWindowState.Minimized;
        bar.WindowState=FormWindowState.Normal;
        if(bar.Bounds!=b) throw new Exception("Window moved after minimizing and restoring.");
        bar.WindowState=FormWindowState.Maximized;
        await Until("windowed && document.documentElement.scrollWidth<=innerWidth+1");
    }
    static async Task CheckWindowScaling() {
        const string withinWidth="[...panel.querySelectorAll('.module,.bar-tools button,#system-page button')].every(e=>{const b=e.getBoundingClientRect();return !b.width || (b.left>=-1 && b.right<=innerWidth+1);}) && document.documentElement.scrollWidth<=innerWidth+1";
        await Script("preferences.order=['net','disk','ram','gpu','cpu'];preferences.hidden=['ram'];layout(activeMode)");
        foreach(double scale in new[]{1.0,1.25,1.5,2.0,2.5}) {
            foreach(var viewport in new[]{new Size(302,210),new Size(650,950),new Size(1400,280)}) {
                await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                    json.Serialize(new {width=viewport.Width,height=viewport.Height,deviceScaleFactor=scale,mobile=false}));
                await SettleLayout();
                var actual=json.Deserialize<double[]>(await Script("[innerWidth,devicePixelRatio]"));
                if(Math.Abs(actual[0]-viewport.Width)>1 || Math.Abs(actual[1]-scale)>0.01)
                    throw new Exception("WebView emulation requested "+viewport.Width+" CSS px at "+scale+"x, received "+String.Join(",",actual));
                foreach(int zoom in new[]{85,100}) {
                    await Script("preferences.scale="+zoom+";arrangeRows()");
                    await Until("windowed && stripZoom==="+json.Serialize(zoom/100.0)+" && "+withinWidth+
                        " && [...strip.querySelectorAll('.module')].map(c=>c.dataset.device).join()==='net,disk,gpu,cpu'"+
                        (viewport.Width<400?" && strip.children.length===4":viewport.Width>1200?" && strip.children.length===1":" && strip.children.length===2"));
                }
                await Script("setSystemPage(true);systemPage.querySelector('[data-group=reserve]').click()");
                await Until("systemState?.reserve===false && "+withinWidth);
                await Script("setSystemPage(false)");
            }
        }
        await view.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
        Console.WriteLine("Window layouts passed at five emulated display scales, two profile sizes and three aspect ratios, with custom card order and visibility.");
    }

    static int WorkTop(IntPtr monitor) {
        var info=new MonitorInfo {size=Marshal.SizeOf(typeof(MonitorInfo))};
        if(!GetMonitorInfo(monitor,ref info)) throw new InvalidOperationException("Cannot read monitor work area.");
        return info.work.top;
    }
    static async Task CheckWorkArea(Form bar) {
        await Script("setSystemPage(true);systemPage.querySelector('[data-group=reserve]').click()");
        await Until("systemState?.reserve===false && systemOptions.querySelector('[data-command=\"reserve:on\"]')");
        var monitor=MonitorFromWindow(bar.Handle,2);
        var handle=bar.Handle;
        var originalBounds=bar.Bounds;
        CheckWindowStyle(bar,false);
        int initial=WorkTop(monitor);
        var bounds=Screen.FromHandle(bar.Handle).Bounds;
        using(var app=new Form {Text="SideMeter work area test",Opacity=0.01,ShowInTaskbar=false,
            StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(bounds.Left+30,initial+30,320,240)}) {
            app.Show();
            app.WindowState=FormWindowState.Maximized;
            await Task.Delay(250);
            int initialWindowTop=app.Top;
            await Script("systemOptions.querySelector('[data-command=\"reserve:on\"]').click()");
            await Until("systemState?.reserve===true");
            CheckWindowStyle(bar,true);
            var clock=Stopwatch.StartNew();
            while(clock.ElapsedMilliseconds<5000 && (WorkTop(monitor)<=initial || WorkTop(monitor)!=bar.Bottom ||
                  Math.Abs((app.Top-initialWindowTop)-(WorkTop(monitor)-initial))>2)) await Task.Delay(50);
            int reserved=WorkTop(monitor);
            bool followed=reserved>initial && reserved==bar.Bottom && Math.Abs((app.Top-initialWindowTop)-(reserved-initial))<=2;
            Console.WriteLine("Reserve on: monitor {0}, baseline {1}, work top {2}, bar {3}, maximized top {4} -> {5}",
                bounds,initial,reserved,bar.Bounds,initialWindowTop,app.Top);
            // Explorer can send TaskbarCreated while it still owns this window's registration.
            SendMessage(bar.Handle,RegisterWindowMessage("TaskbarCreated"),IntPtr.Zero,IntPtr.Zero);
            await Task.Delay(250);
            await Script("systemOptions.querySelector('[data-command=\"reserve:off\"]').click()");
            await Until("systemState?.reserve===false");
            CheckWindowStyle(bar,false);
            if(bar.Handle!=handle || bar.Bounds!=originalBounds) throw new Exception("Switching modes lost the WebView parent or original window bounds: "+originalBounds+" -> "+bar.Bounds);
            var release=Stopwatch.StartNew();
            while(release.ElapsedMilliseconds<5000 && (WorkTop(monitor)!=initial || app.Top!=initialWindowTop)) await Task.Delay(50);
            Console.WriteLine("Reserve off: work top {0}, maximized top {1}",WorkTop(monitor),app.Top);
            if(!followed) throw new Exception("Reserved work area or maximized window did not follow the bar.");
            if(WorkTop(monitor)!=initial || app.Top!=initialWindowTop) throw new Exception("Floating mode did not release the work area.");
        }
    }
    static async Task CheckLanguages(Form bar,bool restart) {
        const string profile="中文 한글 日本語";
        if(restart) {
            await Until("document.documentElement.lang==='ja' && currentProfile()?.name==='中文 한글 日本語' && latest.ramTotal>0");
            Console.WriteLine("Japanese selection and user-defined profile name survived restart.");
            return;
        }
        await Script("profileToggle.click();profileName.value='中文 한글 日本語';document.querySelector('#profile-copy').click();setEditor(false);");
        await Until("currentProfile()?.name==='中文 한글 日本語'");
        await Script("setSystemPage(true);systemPage.querySelector('[data-group=language]').click()");
        var type=bar.GetType();
        foreach(var row in new[]{
            new[]{"en","Memory","Hardware sensors","Enable hardware sensors","Language","Display profiles","Ethernet"},
            new[]{"ko","메모리","하드웨어 센서","하드웨어 센서 활성화","언어 / Language","표시 프로필","이더넷"},
            new[]{"zh-CN","内存","硬件传感器","启用硬件传感器","语言 / Language","显示方案","以太网"},
            new[]{"ja","メモリ","ハードウェアセンサー","ハードウェアセンサーを有効にする","言語 / Language","表示プロファイル","イーサネット"}}) {
            string code=row[0];
            if(code=="ja") {
                type.GetMethod("BuildMenu",Fields).Invoke(bar,null);
                var tray=(ContextMenuStrip)type.GetField("menu",Fields).GetValue(bar);
                var languages=tray.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="语言 / Language");
                languages.DropDownItems.OfType<ToolStripMenuItem>().Single(i=>i.Text=="日本語").PerformClick();
            } else {
                await Until("systemState && systemOptions.querySelector('[data-command=\"language:"+code+"\"]')");
                await Script("systemOptions.querySelector('[data-command=\"language:"+code+"\"]').click()");
            }
            await Until("document.documentElement.lang==='"+code+"' && typeof library!=='undefined' && currentProfile()?.name==="+json.Serialize(profile)+" && latest.ramTotal>0");
            await Until("strip.querySelector('.ram h2')?.textContent==="+json.Serialize(row[1]));
            if(code=="en") {
                await Until("Object.values(modeLabels).every(n=>taken(n)&&taken(n.toLowerCase()))");
                await Script("setSystemPage(true);systemPage.querySelector('[data-group=storage]').click()");
                await Until("systemOptions.querySelector('[data-command=\"storage:user\"]')");
                await Script("systemOptions.querySelector('[data-command=\"storage:user\"]').click()");
                await Until("systemState.storageMode==='user' && systemOptions.textContent.includes(systemState.storageFolder)");
            }
            var localize=type.Assembly.GetType("Neon.Language").GetMethod("LocalizeSample");
            foreach(var names in new[]{new[]{"以太网",row[6]},new[]{"Ethernet 2",row[6]+" 2"},new[]{"工作室以太网","工作室以太网"}}) {
                var sample=new Dictionary<string,object>{{"network",names[0]},{"linkMbps",1000}};
                localize.Invoke(null,new object[]{code,sample});
                if((string)sample["network"]!=names[0]) throw new Exception("Changed adapter identity");
                string check="(()=>{const f=format("+json.Serialize(sample)+");return f.network==="+json.Serialize(names[1])+" && f.networkLine==="+json.Serialize(names[1]+" · 1000 Mbps")+"})()";
                if(await Script(check)!="true") throw new Exception("Network label mismatch: "+code+" "+names[0]);
            }
            await Script("if(!systemPage.hidden)systemToggle.click()");
            await Until("systemPage.hidden && systemToggle.querySelector('svg[aria-hidden=true]')?.getBoundingClientRect().width>0 && document.getElementById('system-menu-label').textContent.length>0");
            await Script("systemToggle.querySelector('svg').dispatchEvent(new MouseEvent('click',{bubbles:true}));");
            await Until("!systemPage.hidden && systemToggle.querySelector('svg').getBoundingClientRect().width>0");
            await Script("systemPage.querySelector('[data-group=sensors]').click()");
            await Until("systemPage.querySelector('[data-group=sensors]').textContent==="+json.Serialize(row[2])+
                " && systemOptions.querySelector('[data-command=\"sensors:on\"]')?.textContent==="+json.Serialize(row[3]));
            type.GetMethod("BuildMenu",Fields).Invoke(bar,null);
            var menu=(ContextMenuStrip)type.GetField("menu",Fields).GetValue(bar);
            await Script("systemPage.querySelector('[data-group=about]').click()");
            await Until("systemOptions.querySelector('[data-command=repository]') && systemOptions.textContent.includes('Vincent Xu')");
            await CheckSystemRows();
            var repositoryLabel=json.Deserialize<string>(await Script("systemOptions.querySelector('[data-command=repository]').textContent"));
            if(!menu.Items.OfType<ToolStripMenuItem>().Any(i=>i.Text==repositoryLabel+" · Vincent Xu"))
                throw new Exception("Repository menu mismatch: "+code);
            if(!menu.Items.OfType<ToolStripMenuItem>().Any(i=>i.Text==row[4]) ||
               !menu.Items.OfType<ToolStripMenuItem>().Any(i=>i.Text==row[5])) throw new Exception("Tray language mismatch: "+code);
            await Script("systemPage.querySelector('[data-group=language]').click()");
            await Until("systemOptions.querySelector('[data-command=\"language:"+code+"\"]')?.getAttribute('aria-pressed')==='true'");
        }
        Console.WriteLine("All four languages, live data, sensor controls, tray and profile names passed.");
    }
    static Task<string> SettleLayout() {
        return view.CallDevToolsProtocolMethodAsync("Runtime.evaluate",json.Serialize(new {
            expression="new Promise(resolve=>requestAnimationFrame(()=>requestAnimationFrame(()=>resolve(true))))",
            awaitPromise=true,returnByValue=true
        }));
    }
    static void CheckWindowsGpu(Assembly app) {
        // Supply an empty sample so this path is exercised even on machines with NVML.
        using(var sensors=(IDisposable)Activator.CreateInstance(app.GetType("Neon.AdvancedSensors",true))) {
            var read=sensors.GetType().GetMethod("ReadGpu");
            var data=new Dictionary<string,object>();
            read.Invoke(sensors,new object[]{data,false});
            System.Threading.Thread.Sleep(200);
            data.Clear();
            read.Invoke(sensors,new object[]{data,false});
            foreach(var key in new[]{"gpuLoad","engine3D","engineCopy","encode","decode"}) {
                if(data.ContainsKey(key) && !(Convert.ToDouble(data[key])>=0 && Convert.ToDouble(data[key])<=100))
                    throw new Exception("Invalid Windows GPU percentage: "+key);
            }
            Console.WriteLine("Windows graphics path, available fields: "+String.Join(", ",data.Keys));
        }
    }
    static void CheckCpuFallback(Assembly app) {
        var groupCount=app.GetType("Neon.WindowsMetrics",true).GetMethod("GetActiveProcessorGroupCount",
            BindingFlags.NonPublic|BindingFlags.Static);
        if((ushort)groupCount.Invoke(null,null)!=1) return;
        var counter=Activator.CreateInstance(app.GetType("Neon.CpuTimes",true));
        var read=counter.GetType().GetMethod("Read");
        var sample=new Dictionary<string,object>();
        read.Invoke(counter,new object[]{sample});
        System.Threading.Thread.Sleep(150);
        read.Invoke(counter,new object[]{sample});
        if(!sample.ContainsKey("cpuLoad") || !(Convert.ToDouble(sample["cpuLoad"])>=0 && Convert.ToDouble(sample["cpuLoad"])<=100))
            throw new Exception("CPU utilization missing without a PDH reading.");
    }
    static async Task Until(string condition) {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed.TotalSeconds < 30) {
            if (await Script("Boolean(" + condition + ")") == "true") return;
            await Task.Delay(100);
        }
        throw new Exception("UI condition timed out: " + condition);
    }
    static async Task CheckLayouts() {
        await Script("selectProfile('pro')");
        int checkedLayouts=0;
        foreach (var screen in new[] {new Size(1080,1920),new Size(1200,1920),new Size(1440,2560),
            new Size(1600,2560),new Size(2160,3840),new Size(1920,1080),new Size(3840,2160),new Size(3440,1440),
            new Size(1079,1920),new Size(800,480),new Size(480,800)}) {
            foreach (double scale in new[] {1.0,1.25,1.5,2.0,2.5}) {
                var viewport = new {
                    width=(int)Math.Round(screen.Width / scale), height=Math.Min(600,(int)(screen.Height/scale)-80),
                    deviceScaleFactor=scale, mobile=false
                };
                await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", json.Serialize(viewport));
                await Script("adaptDisplay(" + json.Serialize(new {width=screen.Width,height=screen.Height,dpi=96*scale}) + ")");
                await Until(@"(() => {
                    const cards=[...strip.querySelectorAll('.module')], rows=[...strip.children];
                    const counts=rows.map(row=>row.querySelectorAll('.module').length);
                    return cards.length===5 && document.documentElement.scrollWidth<=innerWidth+1
                        && cards.every(el=>{const r=el.getBoundingClientRect();return r.left>=-1 && r.right<=innerWidth+1 && r.width>=Math.min(115,innerWidth*.13);})
                        && Math.max(...counts)-Math.min(...counts)<=1
                        && strip.querySelectorAll('.splitter').length===5-rows.length
                        && (displayWidth>=1080 ? rows.length===1 && cards.every(c=>c.offsetTop===cards[0].offsetTop) : innerWidth>600 || rows.length>=2);
                })()");
                if((screen.Width==3840 || screen.Width==480) && (scale==1 || scale==2)) {
                    await Script("selectProfile('advanced');setEditor(true);document.querySelector('[data-tab=modules]').click()");
                    await Until(@"[...content.querySelectorAll('.module-option')].every(option=>{
                        const box=option.getBoundingClientRect();
                        return box.width>0 && [...option.children].every(child=>{
                            const r=child.getBoundingClientRect();
                            return r.left>=box.left-1 && r.right<=box.right+1 && r.width>0;
                        });
                    }) && content.querySelectorAll('.module-option').length===5");
                    await Script("setEditor(false);selectProfile('pro')");
                }
                if((screen.Width==1080 || screen.Width==1440 || screen.Width==2160) && scale>=1.5) {
                    string checkedModes=await Script(@"(() => {
                        for(const mode of ['basic','normal','pro','advanced']) for(const size of [85,100]){
                            preferences=defaults(mode);preferences.scale=size;layout(mode);update(mode,latest);
                            const cards=[...strip.querySelectorAll('.module')];
                            const clipped=cards.find(c=>c.scrollWidth>c.clientWidth+2);
                            const aligned=mode==='basic' || cards.every(c=>{const h=c.querySelector('header'),name=h.querySelector('h2').getBoundingClientRect();
                                return [...h.children].every(child=>{const r=child.getBoundingClientRect();return r.height===0 || r.top<name.bottom && r.bottom>name.top;});
                            });
                            if(cards.length!==5 || strip.children.length!==1 || clipped || !aligned)
                                return [mode,size,innerWidth,clipped?.className,clipped?.scrollWidth,clipped?.clientWidth];
                        }
                        preferences=defaults('pro');preferences.order.reverse();preferences.hidden=['ram','net'];
                        layout('pro');
                        const visible=[...strip.querySelectorAll('.module')].map(c=>c.dataset.device);
                        const kept=visible.join()==='disk,gpu,cpu' && strip.children.length===1 && strip.querySelectorAll('.splitter').length===2;
                        selectProfile('pro');return kept;
                    })()");
                    if(checkedModes!="true") throw new Exception("Single-row preset overflow or hidden/order regression: "+checkedModes);
                }
                checkedLayouts++;
            }
        }
        await Script("systemToggle.click()");
        await Until("!systemPage.hidden && systemState?.displays.length");
        await CheckSystemRows();
        await Until("(()=>{ const b=systemPage.querySelector('[data-command=exit]'); b.scrollIntoView({block:'center'}); const r=b.getBoundingClientRect(); return document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)===b; })()");
        await Script("systemToggle.click(); document.querySelector('#edit-toggle').click(); document.querySelector('[data-tab=appearance]').click()");
        await Until("!editor.hidden && document.documentElement.scrollWidth <= innerWidth+1");
        await Until(@"!editor.querySelector('[data-scale], [data-density], #type-size') && editor.querySelector('#type-color') &&
            ['basic','normal','pro','advanced'].every(mode=>[115,130,200].every(scale=>{
                const p=normalizePreferences(mode,{scale,order:['gpu','cpu'],hidden:['ram']});
                return p.scale===100 && p.order[0]==='gpu' && p.hidden.includes('ram');
            }))");
        await Script("document.querySelector('#edit-done').click()");
        await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
            "{\"width\":1200,\"height\":1920,\"deviceScaleFactor\":1,\"mobile\":false}");
        await Script("adaptDisplay({width:1200,height:1920,dpi:96})");
        await Until(@"viewportBox.clientWidth===1200 && Math.abs(panel.getBoundingClientRect().width-1200)<0.1 &&
            strip.querySelector('.splitter[aria-valuenow]')");
        string resized=await Script(@"(() => {
            const mode=activeMode, count=library.profiles.length;
            const widths=()=>[...strip.querySelectorAll('.module')].map(c=>c.getBoundingClientRect().width);
            const initial=widths();
            if(initial.length!==5 || Math.max(...initial)-Math.min(...initial)>1) return initial;
            const h=strip.querySelector('.splitter'), card=h.previousElementSibling;
            const before=card.getBoundingClientRect().width;
            h.dispatchEvent(new KeyboardEvent('keydown',{key:'ArrowRight',bubbles:true}));
            const adjusted=widths();
            if(adjusted[0]<=before || currentProfile() || library.profiles.length!==count) return {before,adjusted,active:library.active};
            selectProfile('basic');
            const basic=widths();
            if(Math.max(...basic)-Math.min(...basic)>1) return basic;
            selectProfile(mode);
            initializeProfiles(mode);
            const restored=widths();
            return restored.every((w,i)=>Math.abs(w-adjusted[i])<0.1) && library.profiles.length===count ||
                {adjusted,restored,count,profiles:library.profiles.length,viewport:viewportBox.clientWidth};
        })()");
        if(resized!="true") throw new Exception("Equal widths or in-place preset saving failed: "+resized);
        await view.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride", "{}");
        await Script("adaptDisplay({width:screen.width*devicePixelRatio,height:screen.height*devicePixelRatio,dpi:96*devicePixelRatio})");
        Console.WriteLine("{0} real WebView2 layouts, narrow-screen menu and editor passed.",checkedLayouts);
    }

    static async Task CheckProportionalScaling() {
        await Script("bridge.removeEventListener('message',receiveHostMessage);selectProfile('pro')");
        foreach(bool portrait in new[]{true,false}) {
            double[] reference=null;
            foreach(int multiplier in new[]{1,2}) foreach(double dpi in new[]{1.0,1.5,2.0}) {
                int width=(portrait?1080:1920)*multiplier,height=(portrait?1920:1080)*multiplier;
                await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                    json.Serialize(new{width=(int)(width/dpi),height=700,deviceScaleFactor=dpi,mobile=false}));
                await Script("adaptDisplay("+json.Serialize(new{width=width,height=height,dpi=96*dpi})+")");
                await Script(@"update('pro',{stamp:1200,cpuLoad:26,gpuLoad:46,cpuFan:1890,cpuTemp:52,gpuTemp:62,
                    ramUsed:12.4,ramTotal:32,diskRead:80,diskWrite:12,diskTemp:38,rx:4.2,tx:.35})");
                await SettleLayout();
                string measurements=await Script(@"(()=>{
                    const width=viewportBox.clientWidth, row=strip.getBoundingClientRect();
                    const values=[];
                    for(const selector of ['.cpu h2','.cpu [data-field=cpuFan]','.cpu [data-field=cpuTemp]',
                        '.cpu [data-field=cpuLoad]','.gpu [data-field=gpuLoad]','.ram .number','.disk [data-field=diskRead]',
                        '.net [data-field=tx]','.net [data-field=tx] small']){
                        const node=strip.querySelector(selector),r=node.getBoundingClientRect();
                        values.push((r.left-row.left)/width,(r.top-row.top)/width,parseFloat(getComputedStyle(node).fontSize)*stripZoom/width);
                    }
                    return values;
                })()");
                var measured=json.Deserialize<double[]>(measurements);
                if(measured==null || measured.Length!=27) throw new Exception("Unable to measure text and units at "+width);
                // 4K portrait has larger default readings. Check the size change
                // against 1080p, then use its own geometry for cross-DPI checks.
                if(portrait && multiplier==2 && dpi==1.0) {
                    for(int i=2;i<measured.Length;i+=3)
                        if(Math.Abs(measured[i]/reference[i]-1.2)>.02) throw new Exception("4K portrait font ratio at "+i+": "+measured[i]/reference[i]);
                    reference=measured;
                }
                if(reference==null) reference=measured;
                else for(int i=0;i<measured.Length;i++) {
                    // Glyph hinting differs by raster density. Font size uses a tighter tolerance than glyph bounds.
                    double tolerance=i%3==2?.0002:.006;
                    if(Math.Abs(measured[i]-reference[i])>tolerance) throw new Exception("Proportion mismatch at "+width+" px, DPI "+dpi+", value "+i+": "+reference[i]+" / "+measured[i]);
                }
            }
        }
        Console.WriteLine("1080p/4K portrait and landscape layouts retained text positions and relative font sizes at three Windows scales.");
        await Script("setEditor(true,false);document.querySelector('[data-tab=appearance]').click();adaptDisplay({width:2160,height:3840,dpi:192})");
        string editorSize=null;
        foreach(int viewportHeight in new[]{180,1500,180}) {
            await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
                json.Serialize(new{width=1080,height=viewportHeight,deviceScaleFactor=2,mobile=false}));
            await SettleLayout();
            bool overflow=await Script("document.scrollingElement.scrollHeight>innerHeight")=="true";
            if(overflow!=(viewportHeight==180)) throw new Exception("Expected the editor to cross the page scrolling threshold.");
            string size=await Script("[viewportBox.clientWidth,Math.ceil(panel.getBoundingClientRect().height*devicePixelRatio),lastHeightPixels]");
            if(editorSize!=null && editorSize!=size) throw new Exception("Viewport height changed the editor layout: "+editorSize+" / "+size);
            editorSize=size;
        }
        await Script("document.querySelector('[data-tab=modules]').click();setEditor(false,false)");
        await view.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
        await Script("bridge.addEventListener('message',receiveHostMessage);adaptDisplay({width:screen.width*devicePixelRatio,height:screen.height*devicePixelRatio,dpi:96*devicePixelRatio})");
    }

    static async Task CheckSystemRows() {
        await Until("!systemPage.hidden && systemState");
        string result=await Script(@"(()=>{
            const groups=systemPage.querySelector('.system-groups');
            const selected=groups.querySelector('[aria-pressed=true]');
            const bounds=e=>e.getBoundingClientRect();
            const top=bounds(groups), height=bounds(groups.querySelector('button')).height;
            let firstTop;
            try {
                for(const group of groups.querySelectorAll('button')) {
                    group.click();
                    const row=bounds(systemOptions);
                    const buttons=[...systemOptions.querySelectorAll('button')];
                    if(row.top<=top.bottom || Math.abs(row.left-top.left)>1)
                        return group.dataset.group+' submenu alignment';
                    if([...groups.children,...buttons].some(b=>Math.abs(bounds(b).height-height)>1))
                        return group.dataset.group+' inconsistent button heights';
                    if(!buttons.length) continue;
                    const first=bounds(buttons[0]);
                    if(Math.abs(first.left-top.left)>1 || (firstTop!==undefined && Math.abs(first.top-firstTop)>1))
                        return group.dataset.group+' first option moved';
                    firstTop=first.top;
                    if(buttons.some(b=>bounds(b).right>row.right+1)) return group.dataset.group+' overflow';
                    if([...systemOptions.querySelectorAll('p')].some(p=>bounds(p).top<bounds(buttons[buttons.length-1]).bottom-1))
                        return group.dataset.group+' text overlaps options';
                }
                return true;
            } finally { selected.click(); }
        })()");
        if(result!="true") throw new Exception("System menu rows: "+result);
    }

    static async Task CheckPortraitMenus() {
        await Script("selectProfile('pro')");
        foreach(var screen in new[]{new Size(2160,3840),new Size(3840,2160),new Size(1080,1920),new Size(1440,2560)}) {
            double boost=screen.Width==2160?1.5:screen.Width==1440?1+1.0/6:1;
            foreach(double dpi in new[]{1.0,1.75,2.0}) {
                await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",json.Serialize(new{
                    width=(int)Math.Round(screen.Width/dpi),height=600,deviceScaleFactor=dpi,mobile=false
                }));
                await Script("adaptDisplay("+json.Serialize(new{width=screen.Width,height=screen.Height,dpi=96*dpi})+")");
                await Script("setEditor(true,false);document.querySelector('[data-tab=modules]').click()");
                foreach(string area in new[]{".bar-tools","#editor","#profile-panel","#system-page"}) {
                    if(area=="#profile-panel") await Script("setLibrary(true,false)");
                    if(area=="#system-page") {
                        await Script("setSystemPage(true,false)");
                        await CheckSystemRows();
                    }
                    await SettleLayout();
                    string result=await Script(@"(()=>{
                        const root=document.querySelector('"+area+@"');
                        const box=root.getBoundingClientRect();
                        if(root===systemPage){
                            const exit=root.querySelector('[data-command=exit]').getBoundingClientRect(), menu=systemToggle.getBoundingClientRect();
                            if(root.querySelector('[data-group=defaults]') || Math.abs(exit.right-menu.right)>1 || exit.top<menu.bottom) return false;
                        }
                        const expectedFont="+((screen.Width==2160)?"10.8":"12")+@";
                        if(Math.abs(parseFloat(getComputedStyle(root.querySelector('button')).fontSize)-expectedFont)>.02)return false;
                        const controls=[...root.querySelectorAll('button,input')].filter(e=>e.getClientRects().length);
                        return box.width>0 && controls.length>0 && controls.every(e=>{
                            const r=e.getBoundingClientRect();
                            const scale=r.width/e.offsetWidth/stripZoom;
                            return Math.abs(scale-Math.max(1/stripZoom,"+json.Serialize(boost)+@"))<0.08 &&
                                r.left>=box.left-1 && r.right<=box.right+1 && e.scrollWidth<=e.clientWidth+1;
                        }) && document.documentElement.scrollWidth<=innerWidth+1;
                    })()");
                    if(result!="true") {
                        string sizes=await Script("(()=>{let p=document.querySelector('"+area+"');return {width:p.clientWidth,font:getComputedStyle(p.querySelector('button')).fontSize,zoom:stripZoom,page:[innerWidth,document.documentElement.scrollWidth],controls:[...p.querySelectorAll('input,button')].filter(e=>e.getClientRects().length).map(e=>[e.id||e.type,e.clientWidth,e.scrollWidth,e.getBoundingClientRect().width/e.offsetWidth/stripZoom])}})()");
                        throw new Exception("Menu scale or overflow: "+area+" at "+screen+" DPI "+dpi+" "+sizes);
                    }
                }
                await Script("setSystemPage(false,false)");
            }
        }
        await view.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
        await Script("adaptDisplay({width:screen.width*devicePixelRatio,height:screen.height*devicePixelRatio,dpi:96*devicePixelRatio})");
        await Script("setEditor(true,false);document.querySelector('[data-tab=appearance]').click()");
        string migrated=await Script(@"(()=>{
            const original=localStorage.getItem(profileStoreKey), old=JSON.parse(original);
            try {
                const profile=makeProfile('旧字号','pro',defaults('pro'));
                profile.prefs.type={menu:{size:24},primary:{size:40,color:'#82EAD0'},thermal:{size:28},secondary:{size:16}};
                old.profiles.push(profile);old.active=profile.id;
                old.presets.basic={...defaults('basic'),type:{menu:{size:24}}};
                localStorage.setItem(profileStoreKey,JSON.stringify(old));initializeProfiles('pro');
                const saved=JSON.parse(localStorage.getItem(profileStoreKey));
                return saved.active===profile.id && !saved.presets.basic &&
                    JSON.stringify(saved.profiles.find(p=>p.id===profile.id).prefs.type)===JSON.stringify({primary:{color:'#82EAD0'}}) &&
                    panel.style.getPropertyValue('--primary-color')==='#82EAD0' && !content.querySelector('#type-size');
            } finally {localStorage.setItem(profileStoreKey,original);initializeProfiles('pro');}
        })()");
        if(migrated!="true") throw new Exception("Old font sizes or reading colors failed to migrate.");
        await Script("setEditor(false,false)");
        Console.WriteLine("Automatic sizing, menu alignment and legacy font settings migration passed.");
    }

    static async Task CheckModeResets() {
        string result=await Script(@"(()=>{
            const modes=Object.keys(modeLabels), personal=library.active;
            for(const mode of modes){
                selectProfile(mode);setEditor(true,false);editor.querySelector('[data-tab=modules]').click();
                content.querySelector('[data-visible=net]').click();
            }
            const stored=()=>JSON.parse(localStorage.getItem(profileStoreKey));
            const saved=stored();
            for(const mode of modes){
                selectProfile(mode);setEditor(true,false);
                const button=editor.querySelector('#edit-reset');
                button.click();
                const after=stored();
                if(after.active!==mode || after.presets[mode] || JSON.stringify(after.profiles)!==JSON.stringify(saved.profiles)) return mode+' isolation';
                if(modes.some(k=>k!==mode && JSON.stringify(after.presets[k])!==JSON.stringify(saved.presets[k]))) return mode+' affected another preset';
                if(JSON.stringify(preferences)!==JSON.stringify(defaults(mode)) || !strip.querySelector('#card-net')) return mode+' live reset';
                button.click();
                if(!preferences.hidden.includes('net') || JSON.stringify(stored().presets[mode])!==JSON.stringify(saved.presets[mode])) return mode+' editor undo';
            }
            selectProfile(personal);setEditor(true,false);
            return true;
        })()");
        if(result!="true") throw new Exception("Mode reset failed: "+result);
        Console.WriteLine("Four independent mode resets, persisted defaults, personal profile isolation and undo passed.");
    }

    static async Task CheckBatchProfiles() {
        string result=await Script(@"(()=>{
            const active=library.active;
            for(const name of ['Batch A','Batch B']){
                setLibrary(true,false);profileName.value=name;document.querySelector('#profile-copy').click();
            }
            selectProfile(active);setLibrary(true,false);manageProfiles.click();
            const checked=()=>[...profileList.querySelectorAll('input:checked')];
            const snapshot=()=>JSON.stringify(library.profiles);
            const before=snapshot(),base=currentProfile().base;
            selectAllProfiles.click();selectAllProfiles.click();
            if(checked().length || !deleteProfiles.disabled) return 'clear selection';
            for(const box of profileList.querySelectorAll('input')) if(box.value!==active) box.click();
            if(library.active!==active || checked().length!==2) return 'selection changed the active profile';
            deleteProfiles.click();
            if(profilePanel.hidden || library.active!==active || !managingProfiles || library.profiles.length!==1) return 'delete inactive';
            document.querySelector('#profile-undo').click();
            if(snapshot()!==before || library.active!==active) return 'batch undo';
            selectAllProfiles.click();deleteProfiles.click();
            const stored=JSON.parse(localStorage.getItem(profileStoreKey));
            if(stored.profiles.length || stored.active!==base || profilePanel.hidden) return 'delete all';
            document.querySelector('#profile-undo').click();
            if(library.active!==active || snapshot()!==before) return 'restore active and order';
            manageProfiles.click();
            for(const box of profileList.querySelectorAll('input')) if(box.value!==active) box.click();
            deleteProfiles.click();setLibrary(false,false);
            return currentProfile()?.name==='Smoke profile' && JSON.parse(localStorage.getItem(profileStoreKey)).profiles.length===1;
        })()");
        if(result!="true") throw new Exception("Profile batch management failed: "+result);
        Console.WriteLine("Multi-select, select all, delete, fallback, undo and saved order passed.");
    }

    static async Task CheckLiveRowHeights() {
        await Script("bridge.removeEventListener('message',receiveHostMessage)");
        await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
            json.Serialize(new{width=1234,height=540,deviceScaleFactor=1.75,mobile=false}));
        await Script("adaptDisplay({width:2160,height:3840,dpi:168})");
        foreach(string mode in new[]{"basic","normal"}) foreach(bool appearance in new[]{false,true}) {
            await Script("selectProfile('"+mode+"');preferences.type.primary={size:40};layout(activeMode);setEditor("+ (appearance?"true":"false") +",false)");
            if(appearance) await Script("document.querySelector('[data-tab=appearance]').click()");
            var heights=new HashSet<int>();
            for(int i=0;i<10;i++) {
                bool busy=i%2==1;
                var sample=new { stamp=1000+i,cpuLoad=busy?100:1,gpuLoad=busy?100:1,rx=busy?999.99:0,
                    tx=busy?999.99:0,diskRead=busy?999.99:0,diskWrite=busy?999.99:0,
                    gpuTemp=busy?100:39,gpuFan=busy?2900:0,ramUsed=8,ramTotal=32 };
                await Script("update(activeMode,"+json.Serialize(sample)+")");
                await SettleLayout();
                if(i>=2) heights.Add(Int32.Parse(await Script("lastHeightPixels")));
            }
            if(heights.Count!=1) throw new Exception("Live readings resized "+mode+" (appearance="+appearance+"): "+String.Join(", ",heights));
        }
        await Script("setEditor(false,false);selectProfile('pro');bridge.addEventListener('message',receiveHostMessage)");
        await view.CallDevToolsProtocolMethodAsync("Emulation.clearDeviceMetricsOverride","{}");
        await Script("adaptDisplay({width:screen.width*devicePixelRatio,height:screen.height*devicePixelRatio,dpi:96*devicePixelRatio})");
        Console.WriteLine("Live readout changes kept the same height on the dashboard and appearance tab.");
    }

    static async Task Preview(string path,bool portrait,int physicalWidth=1080,bool light=false) {
        // Replace live data with an explicit fixture before capturing documentation.
        string theme=light?"light":"dark";
        await Script("bridge.postMessage('system:theme:"+theme+"')");
        await Until("document.documentElement.dataset.theme==='"+theme+"'");
        double dpi=portrait?(physicalWidth==1080?1.5:2):1;
        int width=portrait?(int)(physicalWidth/dpi):1152;
        await view.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride",
            json.Serialize(new {width=width,height=1200,deviceScaleFactor=dpi,mobile=false}));
        string preview=await Script(@"(() => {try {
            bridge.removeEventListener('message',receiveHostMessage);
            setLibrary(false,false); selectProfile('" + (portrait?"pro":"normal") + @"');
            history.cpu.length=history.gpu.length=0; tracks.clear(); lastStamp=undefined;
            adaptDisplay("+json.Serialize(new{width=portrait?physicalWidth:width,height=portrait?physicalWidth*16/9:900,dpi=96*dpi})+@");
            uptimeValue.textContent=formatUptime(18632);
            for(let i=0;i<60;i++) update(activeMode,{
                stamp:1000+i*1000,cpu:'Demo CPU',gpu:'Demo GPU',cpuLoad:32+9*Math.sin(i/5),
                gpuLoad:54+15*Math.cos(i/7),cpuMHz:4200,cpuPower:48,gpuClock:2.18,gpuPower:126,
                cpuFan:890,gpuFan:1140,cpuTemp:52,gpuTemp:62,vram:3.4,vramTotal:8,
                ramUsed:12.4,ramTotal:32,ramFree:19.6,diskRead:80,diskWrite:12,
                diskTemp:38,diskFree:512,volumes:'C:',idle:82,rx:4.2,tx:0.35,
                network:'以太网',linkMbps:1000,cores:[23,48,38,22,31,28,42,35],
                engine3D:58,engineCopy:2,encode:0,decode:5,sharedGpu:.15,sharedLimit:16,
                cpuVoltage:1.14,gpuVoltage:.92,ramSpeed:3200,compressed:192,commit:16.2,commitLimit:48,cache:5.1,
                diskStatus:'正常',diskReadPeak:124,diskWritePeak:36,diskReadTotal:46,diskWriteTotal:19,
                diskHealth:100,rxPeak:8,txPeak:1,rxTotal:26,txTotal:4,ipv4:'192.0.2.1'});
            return true;
        } catch(error) {return error.stack;} })()");
        if(preview!="true") throw new Exception("Preview fixture failed: "+preview);
        await Task.Delay(250);
        await Until("latest.cpu === 'Demo CPU' && document.querySelector('.strip .module')");
        int height = Int32.Parse(await Script("Math.ceil(document.querySelector('#panel').getBoundingClientRect().height)"));
        var options = json.Serialize(new {format="png",captureBeyondViewport=true,
            clip=new {x=0,y=0,width=width,height=height,scale=1}});
        var result = json.Deserialize<System.Collections.Generic.Dictionary<string,string>>(
            await view.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", options));
        File.WriteAllBytes(path, Convert.FromBase64String(result["data"]));
        await Script("bridge.addEventListener('message',receiveHostMessage)");
    }
}
