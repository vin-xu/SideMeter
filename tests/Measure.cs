using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

// Keep observation out of production code. Run the shipping form with its own user-data directory.
static class Measure {
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    static readonly Stopwatch Clock = Stopwatch.StartNew();
    static double processStartMs;
    static double SinceLaunch { get { return Math.Round(processStartMs + Clock.Elapsed.TotalMilliseconds); } }
    static int exitCode = 1;

    [STAThread]
    static int Main(string[] args) {
        using (var self = Process.GetCurrentProcess())
            processStartMs = (DateTime.UtcNow - self.StartTime.ToUniversalTime()).TotalMilliseconds - Clock.Elapsed.TotalMilliseconds;
        var assembly = Assembly.LoadFrom(args[0]);
        assembly.GetType("Neon.Program", true).GetField("Folder").SetValue(null, args[1]);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        var type = assembly.GetType("Neon.Bar", true);
        using (var form = (Form)Activator.CreateInstance(type)) {
            form.Shown += async (s,e) => {
                try {
                    var result = new Dictionary<string,object>();
                    result["shownMs"] = SinceLaunch;
                    CoreWebView2 view = null;
                    var viewField = type.GetField("view", Fields);
                    var sampleField = type.GetField("latest", Fields);
                    while (!result.ContainsKey("firstReadingMs")) {
                        if (Clock.Elapsed.TotalSeconds > 60) throw new TimeoutException("No live reading in 60 seconds.");
                        view = (CoreWebView2)viewField.GetValue(form);
                        if (view != null) {
                            string state = await view.ExecuteScriptAsync(
                                "typeof library !== 'undefined' && library && strip.children.length ? (latest.ramTotal>0 ? 2 : 1) : 0");
                            if ((state == "1" || state == "2") && !result.ContainsKey("interactiveMs")) result["interactiveMs"] = SinceLaunch;
                            if (state == "2") result["firstReadingMs"] = SinceLaunch;
                        }
                        if (!result.ContainsKey("firstReadingMs")) await Task.Delay(25);
                    }
                    if (!result.ContainsKey("firstVisibleReadingMs")) result["firstVisibleReadingMs"]=result["firstReadingMs"];
                    if(view!=null) result["browserPid"]=(int)view.BrowserProcessId;
                    int seconds = Int32.Parse(args[2]);
                    if (seconds > 0) await MeasureResources(view, result, seconds);
                    File.WriteAllText(args[3], Json.Serialize(result));
                    exitCode = 0;
                } catch (Exception error) {
                    Console.Error.WriteLine(error);
                } finally { form.Close(); }
            };
            Application.Run(form);
        }
        return exitCode;
    }

    sealed class Snapshot {
        public readonly Dictionary<int,TimeSpan> cpu = new Dictionary<int,TimeSpan>();
        public long privateBytes, workingSet;
        public Snapshot(CoreWebView2 view) {
            int host;
            using (var self = Process.GetCurrentProcess()) host = self.Id;
            var ids = new HashSet<int>{host};
            if (view != null) foreach (var info in view.Environment.GetProcessInfos()) ids.Add(info.ProcessId);
            foreach (int id in ids) {
                try {
                    using (var process = Process.GetProcessById(id)) {
                        cpu.Add(id, process.TotalProcessorTime);
                        privateBytes += process.PrivateMemorySize64;
                        workingSet += process.WorkingSet64;
                    }
                } catch (ArgumentException) { } // A short-lived browser utility already exited.
                catch (InvalidOperationException) { }
            }
        }
    }

    static async Task MeasureResources(CoreWebView2 view, Dictionary<string,object> result, int seconds) {
        await Task.Delay(5000);
        var previous = new Snapshot(view);
        var privateBytes = new List<long>();
        var workingSet = new List<long>();
        double cpuSeconds = 0;
        var clock = Stopwatch.StartNew();
        do {
            await Task.Delay(1000);
            var current = new Snapshot(view);
            privateBytes.Add(current.privateBytes);
            workingSet.Add(current.workingSet);
            foreach (var pair in current.cpu) {
                TimeSpan before;
                previous.cpu.TryGetValue(pair.Key, out before);
                cpuSeconds += Math.Max(0,(pair.Value - before).TotalSeconds);
            }
            previous = current;
        } while (clock.Elapsed.TotalSeconds < seconds);
        result["durationSeconds"] = Math.Round(clock.Elapsed.TotalSeconds, 2);
        result["cpuOneCorePercent"] = Math.Round(100 * cpuSeconds / clock.Elapsed.TotalSeconds, 2);
        result["logicalProcessors"] = Environment.ProcessorCount;
        result["meanPrivateMiB"] = Math.Round(privateBytes.Average() / 1048576, 1);
        result["meanWorkingSetMiB"] = Math.Round(workingSet.Average() / 1048576, 1);
        result["peakPrivateMiB"] = Math.Round(privateBytes.Max() / 1048576.0, 1);
        result["peakWorkingSetMiB"] = Math.Round(workingSet.Max() / 1048576.0, 1);
        result["processesAtEnd"] = previous.cpu.Count;
    }
}
