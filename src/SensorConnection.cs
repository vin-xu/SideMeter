using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Neon {
    // Runs on the WinForms synchronization context. Only the explicitly started worker opens the driver.
    sealed class SensorConnection {
        static readonly string[] Keys={"cpuTemp","cpuPower","cpuVoltage","cpuFan"};
        NamedPipeServerStream pipe;
        Dictionary<string,object> readings;
        readonly Stopwatch age=new Stopwatch();
        readonly SensorPlatform platform;
        bool promptInstall,installing;
        int generation;
        string status="未启用";
        public SensorConnection() : this(new SensorPlatform()) {}
        internal SensorConnection(SensorPlatform platform) { this.platform=platform; }
        public void Stop() {
            generation++;
            promptInstall=false;
            var old=pipe;
            pipe=null;
            if(old!=null) old.Dispose();
            readings=null;
            status="未启用";
        }
        public void Apply(Dictionary<string,object> sample) {
            sample["sensorActive"]=pipe!=null;
            sample["sensorSetup"]=installing?"installing":promptInstall?"confirm":"idle";
            sample["sensorStatus"]=readings!=null && age.ElapsedMilliseconds>5000?"等待读数更新":status;
            if(readings==null || age.ElapsedMilliseconds>5000) return;
            foreach(var pair in readings) sample[pair.Key]=pair.Value;
        }
        public async Task Start(bool confirmInstall) {
            if(pipe!=null || installing || confirmInstall!=promptInstall) return;
            int request=++generation;
            NamedPipeServerStream session=null;
            Process worker=null;
            try {
                var path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"HardwareSensors","SideMeterSensors.exe");
                promptInstall=false;
                if(!File.Exists(path)) {status="采集器文件缺失，请重新解压完整的 SideMeter 压缩包。";return;}
                if(!platform.DriverInstalled()) {
                    if(!confirmInstall) {
                        promptInstall=true;
                        status="检测到尚未安装 PawnIO。是否安装随包提供的官方驱动并开始采集？Windows 会请求管理员授权。";
                        return;
                    }
                    installing=true;
                    status="正在安装 PawnIO…";
                    int result;
                    try {result=await platform.InstallAsync(Path.GetDirectoryName(path));}
                    finally {installing=false;}
                    if(request!=generation) return;
                    if(result==3010 || result==1641) {status="PawnIO 需要重启。请重启 Windows 后再启用硬件传感器。";return;}
                    if(result==1223 || result==1602) {status="已取消安装 PawnIO。";return;}
                    if(result!=0) {status="PawnIO 安装失败，错误码 "+result+"。";return;}
                    if(!platform.DriverInstalled()) {status="安装结束后仍未检测到 PawnIO，请重新启用以重试。";return;}
                }
                string name="SideMeterSensors-"+Guid.NewGuid().ToString("N");
                session=new NamedPipeServerStream(name,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);
                pipe=session;
                status="正在连接采集器…";
                var connected=session.WaitForConnectionAsync();
                worker=platform.StartCollector(path,name);
                if(await Task.WhenAny(connected,Task.Delay(15000))!=connected) throw new IOException("采集器连接超时。");
                await connected;
                var header=new byte[4];
                var serializer=new JavaScriptSerializer();
                while(session==pipe) {
                    await ReadExactly(session,header);
                    int size=BitConverter.ToInt32(header,0);
                    if(size<=0 || size>8192) throw new InvalidDataException("传感器消息无效。");
                    var bytes=new byte[size];
                    await ReadExactly(session,bytes);
                    if(session!=pipe) return;
                    var frame=serializer.Deserialize<Dictionary<string,object>>(Encoding.UTF8.GetString(bytes));
                    object problem;
                    if(frame.TryGetValue("error",out problem)) throw new IOException(Convert.ToString(problem));
                    var next=new Dictionary<string,object>();
                    foreach(string key in Keys) {
                        object raw,source;
                        if(!frame.TryGetValue(key,out raw) || !frame.TryGetValue(key+"Source",out source) || !(source is string)) continue;
                        double value=Convert.ToDouble(raw);
                        if(double.IsNaN(value)||double.IsInfinity(value)) continue;
                        next[key]=value;
                        next[key+"Source"]=source;
                    }
                    readings=next;
                    age.Restart();
                    status="正在采集 · "+(next.Count/2)+" / 4 项可用";
                }
            } catch(Exception error) {
                if(request==generation) {
                    var win=error as Win32Exception;
                    status=win!=null && win.NativeErrorCode==1223?"已取消启用":error.Message;
                }
            } finally {
                if(pipe==session) {pipe=null;readings=null;}
                if(session!=null) session.Dispose();
                if(worker!=null) worker.Dispose();
            }
        }
        static async Task ReadExactly(Stream stream,byte[] buffer) {
            for(int offset=0;offset<buffer.Length;) {
                int count=await stream.ReadAsync(buffer,offset,buffer.Length-offset);
                if(count==0) throw new EndOfStreamException("硬件传感器已断开。");
                offset+=count;
            }
        }
    }
}
