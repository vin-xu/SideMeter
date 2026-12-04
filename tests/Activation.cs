using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using Neon;

// Exercise the shipping activation and pipe reader without installing a system driver.
class Activation {
    sealed class Platform : SensorPlatform {
        public bool installed;
        public int installs,starts;
        public readonly TaskCompletionSource<int> completion=new TaskCompletionSource<int>();
        public NamedPipeClientStream writer;
        public Task sent;
        public override bool DriverInstalled() {return installed;}
        public override Task<int> InstallAsync(string directory) {installs++;return completion.Task;}
        public override Process StartCollector(string path,string name) {
            starts++;
            writer=new NamedPipeClientStream(".",name,PipeDirection.Out);
            sent=Task.Run(()=>{
                writer.Connect(3000);
                byte[] data=Encoding.UTF8.GetBytes("{\"cpuTemp\":48,\"cpuTempSource\":\"Test package\"}");
                writer.Write(BitConverter.GetBytes(data.Length),0,4);
                writer.Write(data,0,data.Length);
                writer.Flush();
            });
            return null;
        }
    }
    static Dictionary<string,object> Snapshot(SensorConnection c) {
        var sample=new Dictionary<string,object>();
        c.Apply(sample);
        return sample;
    }
    static void Check(bool value,string message) {if(!value) throw new Exception(message);}
    static async Task Route(bool installed) {
        var os=new Platform {installed=installed};
        var c=new SensorConnection(os);
        var running=c.Start(false);
        if(!installed) {
            await running;
            Check((string)Snapshot(c)["sensorSetup"]=="confirm" && os.installs==0,"No implicit install");
            c.Stop();
            await c.Start(true);
            Check(os.installs==0 && os.starts==0,"Cancel did not revoke confirmation");
            await c.Start(false);
            running=c.Start(true);
            await c.Start(true);
            Check(os.installs==1 && os.starts==0,"Duplicate installation");
            os.installed=true;
            os.completion.SetResult(0);
        }
        for(int i=0;i<100 && !Snapshot(c).ContainsKey("cpuTemp");i++) await Task.Delay(20);
        Check(os.starts==1 && os.installs==(installed?0:1) && Equals(Snapshot(c)["cpuTemp"],48.0),"Direct/after-install sample missing");
        await os.sent;
        os.writer.Dispose();
        c.Stop();
        if(await Task.WhenAny(running,Task.Delay(3000))!=running) throw new TimeoutException();
        await running;
        Check(!Snapshot(c).ContainsKey("cpuTemp"),"Stale reading after stop");
    }
    static async Task Failure(int code,string expected,bool stop) {
        var os=new Platform();
        var c=new SensorConnection(os);
        await c.Start(false);
        var pending=c.Start(true);
        if(stop) c.Stop();
        os.completion.SetResult(code);
        await pending;
        Check(os.starts==0 && ((string)Snapshot(c)["sensorStatus"]).Contains(expected),"Unexpected install result: "+code);
    }
    static int Main() {
        Route(true).GetAwaiter().GetResult();
        Route(false).GetAwaiter().GetResult();
        Failure(3010,"重启",false).GetAwaiter().GetResult();
        Failure(1223,"取消",false).GetAwaiter().GetResult();
        Failure(5,"失败",false).GetAwaiter().GetResult();
        Failure(0,"仍未检测到",false).GetAwaiter().GetResult();
        Failure(0,"未启用",true).GetAwaiter().GetResult();
        Console.WriteLine("Installed, install-confirm, cancel, duplicate, failed, reboot and close-during-install paths passed.");
        return 0;
    }
}
