using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Neon {
    using Sample = Dictionary<string, object>;

    sealed class Counters : IDisposable {
        IntPtr query;
        readonly Dictionary<string, IntPtr> items = new Dictionary<string, IntPtr>();
        IntPtr[] processors;
        [StructLayout(LayoutKind.Explicit)] struct Number {
            [FieldOffset(0)] public uint Status;
            [FieldOffset(8)] public double Value;
        }
        [DllImport("pdh.dll", CharSet=CharSet.Unicode)] static extern uint PdhOpenQuery(string source, IntPtr extra, out IntPtr query);
        [DllImport("pdh.dll", CharSet=CharSet.Unicode, EntryPoint="PdhAddEnglishCounterW")] static extern uint AddCounter(IntPtr query, string name, IntPtr extra, out IntPtr counter);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr query);
        [DllImport("pdh.dll")] static extern uint PdhGetFormattedCounterValue(IntPtr counter, uint format, IntPtr type, out Number value);
        [StructLayout(LayoutKind.Sequential)] struct Raw {
            public uint status,timeLow,timeHigh; public long first,second; public uint count;
        }
        [DllImport("pdh.dll")] static extern uint PdhGetRawCounterValue(IntPtr counter,IntPtr type,out Raw value);
        public double? TotalGB(string key) {
            IntPtr h; Raw v;
            return items.TryGetValue(key,out h) && PdhGetRawCounterValue(h,IntPtr.Zero,out v)==0 && v.status<=1 && v.first>=0
                ? (double?)(v.first/1e9) : null;
        }
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr query);
        public Counters() {
            try { PdhOpenQuery(null,IntPtr.Zero,out query); }
            catch(DllNotFoundException) {} catch(EntryPointNotFoundException) {}
        }
        IntPtr Register(string path) {
            IntPtr h;
            return query!=IntPtr.Zero && AddCounter(query,path,IntPtr.Zero,out h)==0 ? h : IntPtr.Zero;
        }
        public void Add(string key, string path) {
            var handle=Register(path);
            if(handle!=IntPtr.Zero) items[key]=handle;
        }
        public void AddProcessors(string[] instances) {
            processors=new IntPtr[instances.Length];
            for(int i=0;i<instances.Length;i++)
                processors[i]=Register(@"\Processor Information("+instances[i]+@")\% Processor Time");
        }
        static double? ReadValue(IntPtr handle) {
            Number v;
            if(handle!=IntPtr.Zero && PdhGetFormattedCounterValue(handle,0x200|0x8000,IntPtr.Zero,out v)==0 &&
               v.Status<=1 && v.Value>=0 && !Double.IsInfinity(v.Value)) return v.Value;
            return null;
        }
        public void Read(Sample data) {
            var cores=processors==null ? null : new double?[processors.Length];
            if(cores!=null) data["cores"]=cores;
            if (query==IntPtr.Zero || PdhCollectQueryData(query)!=0) return;
            foreach(var item in items) {
                var value=ReadValue(item.Value);
                if(value.HasValue) data[item.Key]=value.Value;
            }
            if(cores!=null) for(int i=0;i<cores.Length;i++) {
                var value=ReadValue(processors[i]);
                if(value.HasValue) cores[i]=Math.Min(100,value.Value);
            }
        }
        public void Dispose() { if(query!=IntPtr.Zero) PdhCloseQuery(query); query=IntPtr.Zero; }
    }

    static class WindowsMetrics {
        [DllImport("kernel32.dll")] internal static extern ulong GetTickCount64();
        [DllImport("kernel32.dll")] internal static extern ushort GetActiveProcessorGroupCount();
        [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);
        [StructLayout(LayoutKind.Sequential)] struct CpuTopology {
            public uint sockets, cores;
            public ulong l1, l2, l3;
        }
        [DllImport("NeonMetrics.dll",CallingConvention=CallingConvention.Cdecl)] static extern int ReadCpuTopology(out CpuTopology topology);
        [DllImport("kernel32.dll")] internal static extern bool IsProcessorFeaturePresent(uint feature);
        [StructLayout(LayoutKind.Sequential)] struct ProcessorPower {
            public uint number, maxMHz, currentMHz, limitMHz, maxIdle, currentIdle;
        }
        [DllImport("powrprof.dll")] static extern int CallNtPowerInformation(int level,IntPtr input,uint inputSize,
            [Out] ProcessorPower[] processors,uint size);
        internal static void ReadNominalSpeed(Sample d) {
            var processors=new ProcessorPower[GetActiveProcessorCount(0xffff)];
            uint size=checked((uint)(processors.Length*Marshal.SizeOf(typeof(ProcessorPower))));
            if(size==0 || CallNtPowerInformation(11,IntPtr.Zero,0,processors,size)!=0) return;
            var speed=processors.Max(p=>p.maxMHz);
            if(speed>0) d["nominalMHz"]=speed;
        }
        internal static void CpuLayout(Sample d) {
            CpuTopology topology;
            if(ReadCpuTopology(out topology)==0) return;
            if(topology.sockets>0) d["cpuSockets"]=topology.sockets;
            if(topology.cores>0) d["physicalCores"]=topology.cores;
            if(topology.l1>0) d["l1Cache"]=topology.l1;
            if(topology.l2>0) d["l2Cache"]=topology.l2;
            if(topology.l3>0) d["l3Cache"]=topology.l3;
        }
        public static string[] ProcessorInstances() {
            var names=new List<string>();
            for(ushort group=0,count=GetActiveProcessorGroupCount();group<count;group++) {
                uint processors=GetActiveProcessorCount(group);
                for(uint core=0;core<processors;core++) names.Add(group+","+core);
            }
            if(names.Count==0) for(int core=0;core<Environment.ProcessorCount;core++) names.Add("0,"+core);
            return names.ToArray();
        }
        [StructLayout(LayoutKind.Sequential)] struct StoreRequest { public uint version,infoClass; public IntPtr data; public uint length; }
        [StructLayout(LayoutKind.Sequential)] struct Compression { public uint version,pid,workingSet; public UIntPtr original,compressed,unique; }
        [DllImport("ntdll.dll")] static extern int NtQuerySystemInformation(uint infoClass,ref StoreRequest request,int size,IntPtr returned);
        public static void Compressed(Sample d) {
            int size=Marshal.SizeOf(typeof(Compression)); var buffer=Marshal.AllocHGlobal(size);
            try {
                Marshal.StructureToPtr(new Compression{version=3},buffer,false);
                var request=new StoreRequest{version=1,infoClass=22,data=buffer,length=(uint)size};
                int status=NtQuerySystemInformation(109,ref request,Marshal.SizeOf(typeof(StoreRequest)),IntPtr.Zero);
                if(status==0) {
                    var info=(Compression)Marshal.PtrToStructure(buffer,typeof(Compression));
                    d["compressed"]=info.compressed.ToUInt64()/1048576.0;
                } else if(status==unchecked((int)0xc00001a9)) {
                    // Windows returns STATUS_QUOTA_NOT_ENABLED when the store is inactive.
                    var processes=Process.GetProcessesByName("Memory Compression");
                    if(processes.Length==0) d["compressed"]=0;
                    foreach(var process in processes) process.Dispose();
                }
            } finally {Marshal.FreeHGlobal(buffer);}
        }
        [StructLayout(LayoutKind.Sequential)] struct Performance {
            public uint size;
            public UIntPtr commit,limit,peak,physical,available,cache,kernel,paged,nonpaged,page;
            public uint handles, processes, threads;
        }
        [DllImport("psapi.dll")] static extern bool GetPerformanceInfo(out Performance value,int size);
        [DllImport("iphlpapi.dll")] static extern uint GetBestInterface(uint dest, out int index);
        public static void Ram(Sample d) {
            Performance p;
            if(!GetPerformanceInfo(out p,Marshal.SizeOf(typeof(Performance)))) return;
            d["processCount"]=p.processes;
            d["threadCount"]=p.threads;
            d["handleCount"]=p.handles;
            double unit=p.page.ToUInt64()/1073741824.0;
            d["ramTotal"]=p.physical.ToUInt64()*unit;
            d["ramFree"]=p.available.ToUInt64()*unit;
            d["ramUsed"]=(p.physical.ToUInt64()-p.available.ToUInt64())*unit;
            d["commit"]=p.commit.ToUInt64()*unit; d["commitLimit"]=p.limit.ToUInt64()*unit;
            d["cache"]=p.cache.ToUInt64()*unit;
            d["paged"]=p.paged.ToUInt64()*unit*1024; d["nonpaged"]=p.nonpaged.ToUInt64()*unit*1024;
        }
        public static NetworkInterface DefaultInterface(HashSet<string> physical) {
            int index;
            bool haveRoute=GetBestInterface(0x08080808,out index)==0;
            var active=NetworkInterface.GetAllNetworkInterfaces().Where(n=>n.OperationalStatus==OperationalStatus.Up &&
                n.NetworkInterfaceType!=NetworkInterfaceType.Loopback && n.NetworkInterfaceType!=NetworkInterfaceType.Tunnel).ToList();
            var hardware=active.Where(n=>physical.Contains(n.Id)).ToList();
            if(hardware.Count!=0) active=hardware;
            foreach(var n in active) {
                try { if(haveRoute && n.Supports(NetworkInterfaceComponent.IPv4) && n.GetIPProperties().GetIPv4Properties().Index==index) return n; }
                catch(NetworkInformationException) {}
            }
            foreach(var n in active) {
                try { if(n.GetIPProperties().GatewayAddresses.Count>0) return n; }
                catch(NetworkInformationException) {}
            }
            return active.FirstOrDefault();
        }
        public static List<Sample> Query(string scope, string query) {
            var result=new List<Sample>();
            var options=new EnumerationOptions{Rewindable=false,ReturnImmediately=true,Timeout=TimeSpan.FromSeconds(3)};
            using(var search=new ManagementObjectSearcher(new ManagementScope(scope),new ObjectQuery(query),options))
            using(var rows=search.Get()) foreach(ManagementObject row in rows) using(row) {
                var record=new Sample(StringComparer.OrdinalIgnoreCase);
                foreach(PropertyData p in row.Properties) record[p.Name]=p.Value;
                result.Add(record);
            }
            return result;
        }
    }
    sealed class CpuTimes {
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle,out long kernel,out long user);
        public readonly bool WholeMachine=WindowsMetrics.GetActiveProcessorGroupCount()==1;
        long lastIdle,lastTotal;
        public void Read(Sample sample) {
            long idle,kernel,user;
            if(!WholeMachine || !GetSystemTimes(out idle,out kernel,out user)) return;
            long total=kernel+user;
            long ticks=total-lastTotal, idleTicks=idle-lastIdle;
            if(!sample.ContainsKey("cpuLoad") && lastTotal>0 && ticks>0 && idleTicks>=0 && idleTicks<=ticks)
                sample["cpuLoad"]=100.0*(ticks-idleTicks)/ticks;
            lastTotal=total; lastIdle=idle;
        }
    }
    sealed class NetworkSampler {
        NetworkInterface adapter;
        ulong refreshAt;
        readonly Sample info=new Sample();
        public void Invalidate() { refreshAt=0; }
        string previousId;
        long lastRx,lastTx,lastTime;
        readonly PeakWindow history=new PeakWindow();
        public void Read(Sample d,HashSet<string> physical) {
            ulong clock=WindowsMetrics.GetTickCount64();
            if(clock>=refreshAt) {
                refreshAt=clock+5000;
                adapter=WindowsMetrics.DefaultInterface(physical);
                info.Clear();
                if(adapter!=null) {
                    info["network"]=adapter.Name; info["nicModel"]=adapter.Description;
                    info["nicType"]=adapter.NetworkInterfaceType.ToString();
                    if(adapter.Speed>0) info["linkMbps"]=adapter.Speed/1e6;
                    var addresses=adapter.GetIPProperties().UnicastAddresses.Select(a=>a.Address).ToArray();
                    info["ipv4"]=String.Join(" · ",addresses.Where(a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetwork));
                    info["ipv6"]=String.Join(" · ",addresses.Where(a=>a.AddressFamily==System.Net.Sockets.AddressFamily.InterNetworkV6));
                }
            }
            var n=adapter;
            if(n==null) { previousId=null; history.Clear(); return; }
            var id=n.Id;
            IPInterfaceStatistics s;
            try { s=n.GetIPStatistics(); }
            catch(NetworkInformationException) { Invalidate(); previousId=null; history.Clear(); return; }
            var now=Stopwatch.GetTimestamp();
            foreach(var item in info) d[item.Key]=item.Value;
            d["rxTotal"]=s.BytesReceived/1e9; d["txTotal"]=s.BytesSent/1e9;
            if(id==previousId && s.BytesReceived>=lastRx && s.BytesSent>=lastTx && now>lastTime) {
                double dt=(now-lastTime)/(double)Stopwatch.Frequency;
                double rx=(s.BytesReceived-lastRx)/dt/1e6, tx=(s.BytesSent-lastTx)/dt/1e6;
                if(dt<10) {
                    d["rx"]=rx; d["tx"]=tx; history.Record(d,rx,tx,"rxPeak","txPeak");
                } else history.Clear();
            } else history.Clear();
            lastRx=s.BytesReceived; lastTx=s.BytesSent; lastTime=now; previousId=id;
        }
    }
    sealed class PeakWindow {
        readonly Queue<Tuple<long,double,double>> samples=new Queue<Tuple<long,double,double>>();
        long previous;
        public void Clear() {samples.Clear();previous=0;}
        public void Record(Sample data,double a,double b,string peakA,string peakB) {
            var now=Stopwatch.GetTimestamp();
            if(now-previous>10L*Stopwatch.Frequency) samples.Clear();
            previous=now;
            samples.Enqueue(Tuple.Create(now,a,b));
            while(now-samples.Peek().Item1>60L*Stopwatch.Frequency) samples.Dequeue();
            data[peakA]=samples.Max(s=>s.Item2); data[peakB]=samples.Max(s=>s.Item3);
        }
    }
}
