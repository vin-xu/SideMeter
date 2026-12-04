using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;

namespace Neon {
    using Sample=Dictionary<string,object>;
    sealed class AdvancedSensors : IDisposable {
        const string Lib="NeonMetrics.dll";
        [StructLayout(LayoutKind.Sequential)] struct GpuInfo {
            public ulong luid,video,shared;
            public double reserved;
            public int bus,device,function;
            public uint vendor,adapterCount;
        }
#if FRAMEVIEW
        [StructLayout(LayoutKind.Sequential)] struct Frame {
            public double voltage,rpm;
        }
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int OpenFrameView();
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern void CloseFrameView();
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int ReadFrameView(out Frame frame);
        bool frameOpen;
        DateTime retryFrame;
#endif
        [StructLayout(LayoutKind.Sequential)] struct AdapterSensors { public double temperature,fanRpm,memoryGHz; }
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern void ReadAdapterSensors(IntPtr adapter,out AdapterSensors sensors);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl,CharSet=CharSet.Unicode,ExactSpelling=true)] static extern IntPtr OpenGraphics(string name,out GpuInfo info,StringBuilder displayName,uint capacity);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern void CloseGraphics(IntPtr adapter);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int ReadFeatureLevel(IntPtr adapter);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern int ReadEngines(IntPtr adapter,[Out]double[] result);
        [DllImport(Lib,CallingConvention=CallingConvention.Cdecl)] static extern double NvReading(int bus,[MarshalAs(UnmanagedType.I1)]bool capacity);
        bool unavailable;
        int feature=-1;
        ulong retryGpu;
        readonly double[] engines=new double[5];
        static readonly string[] EngineKeys={"engine3D","engineCopy","encode","decode"};
        IntPtr adapter;
        GpuInfo gpu;
        Counters memory;
        string adapterName;
        string displayName;
        public bool SingleGraphicsAdapter { get { return adapter!=IntPtr.Zero && gpu.adapterCount==1; } }
        static bool Valid(double v) {return !Double.IsNaN(v) && !Double.IsInfinity(v) && v>=0;}
#if FRAMEVIEW
        public void ReadFrame(Sample d) {
            if(!frameOpen && DateTime.UtcNow>=retryFrame) {
                retryFrame=DateTime.UtcNow.AddSeconds(60);
                frameOpen=OpenFrameView()==0;
            }
            if(!frameOpen) return;
            Frame f;
            int rc=ReadFrameView(out f);
            if(rc!=0) {
                if(rc!=3 && rc!=2) {CloseFrameView();frameOpen=false;retryFrame=DateTime.UtcNow.AddSeconds(30);}
                return;
            }
            if(d.ContainsKey("singleNvidia") && (bool)d["singleNvidia"]) {
                if(Valid(f.voltage)) d["gpuVoltage"]=f.voltage;
                if(Valid(f.rpm)) d["gpuFan"]=f.rpm;
            }
        }
#endif
        public void ReadGpu(Sample d,bool queryFeatureLevel) {
            if(unavailable) return;
            string name=d.ContainsKey("gpu")?(string)d["gpu"]:"";
            if(adapter==IntPtr.Zero || adapterName!=name) {
                ulong now=WindowsMetrics.GetTickCount64();
                if(adapter==IntPtr.Zero && now<retryGpu && adapterName==name) return;
                ReleaseGraphics();
                retryGpu=now+30000;
                adapterName=name;
                var label=new StringBuilder(128);
                try { adapter=OpenGraphics(name,out gpu,label,(uint)label.Capacity); }
                catch(DllNotFoundException) { unavailable=true; return; }
                catch(EntryPointNotFoundException) { unavailable=true; return; }
                catch(BadImageFormatException) { unavailable=true; return; }
                if(adapter==IntPtr.Zero) return;
                displayName=label.ToString();
            }
            d["gpu"]=displayName;
            ReadEngines(adapter,engines);
            if(!d.ContainsKey("gpuLoad") && Valid(engines[4])) d["gpuLoad"]=engines[4];
            AdapterSensors extra;
            ReadAdapterSensors(adapter,out extra);
            if(!d.ContainsKey("gpuTemp") && Valid(extra.temperature)) d["gpuTemp"]=extra.temperature;
            if(!d.ContainsKey("gpuFan") && Valid(extra.fanRpm)) d["gpuFan"]=extra.fanRpm;
            for(int i=0;i<EngineKeys.Length;i++) if(Valid(engines[i])) d[EngineKeys[i]]=engines[i];
            if(memory==null) {
                string instance=String.Format("luid_0x{0:x8}_0x{1:x8}_phys_0",(uint)(gpu.luid>>32),(uint)gpu.luid);
                string prefix=@"\GPU Adapter Memory("+instance+@")\";
                memory=new Counters();
                memory.Add("gpuDedicatedBytes",prefix+"Dedicated Usage");
                memory.Add("gpuSharedBytes",prefix+"Shared Usage");
            }
            memory.Read(d);
            if(d.ContainsKey("gpuDedicatedBytes")) d["vram"]=Convert.ToDouble(d["gpuDedicatedBytes"])/1073741824;
            d["vramTotal"]=gpu.video/1073741824.0;d["sharedLimit"]=gpu.shared/1073741824.0;
            if(d.ContainsKey("gpuSharedBytes")) d["sharedGpu"]=Convert.ToDouble(d["gpuSharedBytes"])/1073741824;
            if(Valid(gpu.reserved)) d["gpuReserved"]=gpu.reserved;
            if(queryFeatureLevel) {
                if(feature<0) feature=ReadFeatureLevel(adapter);
                if(feature>0) d["directX"]=String.Format("12 (FL {0}.{1})",feature>>12,(feature>>8)&15);
            }
            if(gpu.bus>=0) {
                d["pci"]=String.Format("总线 {0} · 设备 {1} · 功能 {2}",gpu.bus,gpu.device,gpu.function);
                if(gpu.vendor==0x10de) {
                    var volts=NvReading(gpu.bus,false);
                    if(Valid(volts)) d["gpuVoltage"]=volts;
                }
            }
            if(!d.ContainsKey("memClock") && Valid(extra.memoryGHz)) d["memClock"]=extra.memoryGHz;
        }
        public void ReleaseGraphics() {
            retryGpu=0; feature=-1;
            if(memory!=null){memory.Dispose();memory=null;}
            if(adapter!=IntPtr.Zero){CloseGraphics(adapter);adapter=IntPtr.Zero;}
        }
        public void Dispose(){
            ReleaseGraphics();
#if FRAMEVIEW
            if(frameOpen) CloseFrameView();
#endif
        }
    }
}
