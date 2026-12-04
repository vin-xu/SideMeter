using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using LibreHardwareMonitor.Hardware;
using Microsoft.Win32.SafeHandles;

[assembly: System.Reflection.AssemblyProduct("SideMeter")]
[assembly: System.Reflection.AssemblyTitle("SideMeter Hardware Sensors")]
[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]

internal static class Collector {
    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);

    static bool DriverAvailable() {
        using(var handle=CreateFile(@"\\?\GLOBALROOT\Device\PawnIO",0xC0000000,3,IntPtr.Zero,3,0,IntPtr.Zero))
            return !handle.IsInvalid;
    }

    sealed class Readings {
        readonly Dictionary<string,int> ranks=new Dictionary<string,int>();
        public readonly Dictionary<string,object> Values=new Dictionary<string,object>();
        public void Offer(string key,int rank,double value,string source) {
            int previous;
            if(ranks.TryGetValue(key,out previous)) {
                if(previous>rank) return;
                if(previous==rank) { Values.Remove(key); Values.Remove(key+"Source");return; }
            }
            ranks[key]=rank;
            Values[key]=value;
            Values[key+"Source"]=source;
        }
    }

    static void Scan(IHardware hw,bool cpu,Readings readings) {
        hw.Update();
        foreach(var sensor in hw.Sensors) {
            if(sensor.Value.HasValue) Consider(readings,cpu,sensor.SensorType,sensor.Name,sensor.Value.Value,hw.Name);
        }
        foreach(var child in hw.SubHardware) Scan(child,cpu,readings);
    }

    static void Consider(Readings readings,bool cpu,SensorType type,string sensorName,double value,string hardwareName) {
        if(double.IsNaN(value) || double.IsInfinity(value)) return;
        string name=sensorName.Trim().ToUpperInvariant();
        string source=hardwareName+" / "+sensorName;
        switch(type) {
        case SensorType.Temperature:
            if(cpu && value>0 && (name=="CPU PACKAGE" || name=="CORE (TDIE)" || name=="CORE (TCTL/TDIE)"))
                readings.Offer("cpuTemp",name=="CORE (TDIE)"?2:1,value,source);
            break;
        case SensorType.Power:
            if(cpu && value>0 && (name=="PACKAGE" || name=="CPU PACKAGE"))
                readings.Offer("cpuPower",1,value,source);
            break;
        case SensorType.Voltage:
            if(value<=0) break;
            if(cpu && name=="CORE (SVI2 TFN)") readings.Offer("cpuVoltage",2,value,source);
            else if(!cpu && (name=="VCORE" || name=="CPU VCORE" || name=="CPU CORE VOLTAGE"))
                readings.Offer("cpuVoltage",1,value,source);
            break;
        case SensorType.Fan:
            if(!cpu && value>=0 && (name=="CPU FAN" || name=="CPU_FAN" || name=="CPU FAN 1" || name=="CPU_FAN1"))
                readings.Offer("cpuFan",1,value,source);
            break;
        }
    }

    static void Sample(Action<Dictionary<string,object>> send) {
        if(!DriverAvailable()) throw new IOException("无法访问 PawnIO。请确认已安装签名驱动并允许采集器提权。");
        var computer=new Computer {IsCpuEnabled=true,IsMotherboardEnabled=true};
        try {
            computer.Open();
            var cpus=computer.Hardware.Where(h=>h.HardwareType==HardwareType.Cpu).ToArray();
            if(cpus.Length!=1) throw new IOException("原型需要一个已识别的 CPU 封装。");
            while(true) {
                var readings=new Readings();
                Scan(cpus[0],true,readings);
                foreach(var board in computer.Hardware.Where(h=>h.HardwareType==HardwareType.Motherboard))
                    Scan(board,false,readings);
                send(readings.Values);
                Thread.Sleep(1000);
            }
        } finally { computer.Close(); }
    }

    static int Main(string[] args) {
        const string prefix="SideMeterSensors-";
        Guid id;
        if(args.Length!=1 || !args[0].StartsWith(prefix,StringComparison.Ordinal) ||
           !Guid.TryParseExact(args[0].Substring(prefix.Length),"N",out id)) return 2;
        try {
            using(var pipe=new NamedPipeClientStream(".",args[0],PipeDirection.Out,PipeOptions.None,TokenImpersonationLevel.Anonymous)) {
                pipe.Connect(5000);
                var serializer=new JavaScriptSerializer();
                Action<Dictionary<string,object>> send=frame=>{
                    byte[] data=Encoding.UTF8.GetBytes(serializer.Serialize(frame));
                    byte[] size=BitConverter.GetBytes(data.Length);
                    pipe.Write(size,0,size.Length);
                    pipe.Write(data,0,data.Length);
                    pipe.Flush();
                };
                try { Sample(send); }
                catch(Exception error) {
                    send(new Dictionary<string,object>{{"error",error.Message}});
                    return 1;
                }
            }
        } catch(IOException) { return 1; }
        catch(TimeoutException) { return 1; }
        return 0;
    }
}
