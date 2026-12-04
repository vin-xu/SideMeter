using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Neon {
    using Sample = Dictionary<string,object>;
    sealed class Nvidia : IDisposable {
        const string Dll="nvml.dll";
        [StructLayout(LayoutKind.Sequential)] struct Usage { public uint gpu, memory; }
        [StructLayout(LayoutKind.Sequential)] struct Memory { public ulong total,free,used; }
        [StructLayout(LayoutKind.Sequential)] struct Fan { public uint version,fanId,speed; }
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlInit_v2();
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlShutdown();
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetHandleByIndex_v2(uint index,out IntPtr handle);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetName(IntPtr h,StringBuilder name,uint length);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetUtilizationRates(IntPtr h,out Usage usage);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetMemoryInfo(IntPtr h,out Memory memory);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetTemperature(IntPtr h,uint sensor,out uint temp);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetPowerUsage(IntPtr h,out uint milliwatts);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetClockInfo(IntPtr h,uint clock,out uint mhz);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetEncoderUtilization(IntPtr h,out uint usage,out uint period);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetDecoderUtilization(IntPtr h,out uint usage,out uint period);
        [DllImport(Dll,CallingConvention=CallingConvention.Cdecl)] static extern int nvmlDeviceGetFanSpeedRPM(IntPtr h,ref Fan info);
        bool initialized, rpmSupported=true;
        DateTime retryAt;
        public void Read(Sample d) {
            if(!initialized) {
                if(DateTime.UtcNow<retryAt) return;
                retryAt=DateTime.UtcNow.AddMinutes(1);
                initialized=nvmlInit_v2()==0;
            }
            IntPtr h;
            if(!initialized || nvmlDeviceGetHandleByIndex_v2(0,out h)!=0) return;
            var name=new StringBuilder(96);
            if(nvmlDeviceGetName(h,name,96)!=0 || name.Length==0) return;
            d["gpu"]=name.ToString();
            uint count;
            if(nvmlDeviceGetCount_v2(out count)==0) d["singleNvidia"]=count==1;
            uint v,t; Usage u; Memory m;
            if(nvmlDeviceGetUtilizationRates(h,out u)==0) d["gpuLoad"]=u.gpu;
            if(nvmlDeviceGetTemperature(h,0,out v)==0) d["gpuTemp"]=v;
            if(nvmlDeviceGetMemoryInfo(h,out m)==0 && m.used<=m.total && m.total>0) {
                d["vram"]=m.used/1073741824.0; d["vramTotal"]=m.total/1073741824.0;
            }
            if(nvmlDeviceGetPowerUsage(h,out v)==0) d["gpuPower"]=v/1000.0;
            if(nvmlDeviceGetClockInfo(h,0,out v)==0) d["gpuClock"]=v/1000.0;
            if(nvmlDeviceGetClockInfo(h,2,out v)==0) d["memClock"]=v/1000.0;
            if(nvmlDeviceGetEncoderUtilization(h,out v,out t)==0) d["encode"]=v;
            if(nvmlDeviceGetDecoderUtilization(h,out v,out t)==0) d["decode"]=v;
            if(rpmSupported) try {
                var fan=new Fan{version=0x0100000c};
                if(nvmlDeviceGetFanSpeedRPM(h,ref fan)==0) d["gpuFan"]=fan.speed;
            } catch(EntryPointNotFoundException) { rpmSupported=false; }
        }
        public void Dispose() {
            if(initialized) nvmlShutdown();
            initialized=false;
            retryAt=DateTime.MinValue;
        }
    }
    static class ExtraSensors {
        // The published Afterburner v2 monitoring layout. Only the read-only MAHM mapping is used.
        public static void Afterburner(Sample d,bool singleAdapter) {
            try {
                using(var mapping=MemoryMappedFile.OpenExisting("MAHMSharedMemory",MemoryMappedFileRights.Read))
                using(var v=mapping.CreateViewAccessor(0,0,MemoryMappedFileAccess.Read)) {
                    if(v.Capacity<32 || v.ReadUInt32(0)!=0x4d41484d || v.ReadUInt32(4)>>16!=2) return;
                    long header=v.ReadUInt32(8), count=v.ReadUInt32(12), size=v.ReadUInt32(16);
                    long age=DateTimeOffset.UtcNow.ToUnixTimeSeconds()-v.ReadUInt32(20);
                    if(age < -5 || age>15 || header<32 || size<1324 || count>8192 || header+size*count>v.Capacity) return;
                    var nameBytes=new byte[260];
                    for(int i=0;i<count;i++) {
                        long p=header+size*i;
                        uint gpu=v.ReadUInt32(p+1316), id=v.ReadUInt32(p+1320);
                        bool cpu=id==0x100 || id==0x80 || id==0xa0;
                        if(!cpu && (!singleAdapter || gpu!=0 || (id!=0x11 && id!=0x02 && id!=0x40))) continue;
                        double value=v.ReadSingle(p+1300);
                        if(Double.IsNaN(value)||Double.IsInfinity(value)||Math.Abs(value)>1e7) continue;
                        if(cpu) {
                            v.ReadArray(p,nameBytes,0,nameBytes.Length);
                            string name=Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
                            if(id==0x100 && name.Equals("CPU power",StringComparison.OrdinalIgnoreCase)) d["cpuPower"]=value;
                            if(id==0x80 && name.Equals("CPU temperature",StringComparison.OrdinalIgnoreCase)) d["cpuTemp"]=value;
                            if(id==0xa0 && name.Equals("CPU clock",StringComparison.OrdinalIgnoreCase)) { d["cpuMHz"]=value; d["clockLabel"]="核心频率"; }
                            continue;
                        }
                        if(id==0x11) d["gpuFan"]=value;
                        if(id==0x02) d["memTemp"]=value;
                        if(id==0x40) {
                            v.ReadArray(p+260,nameBytes,0,260);
                            string unit=Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
                            if(unit=="mV" || unit=="V") d["gpuVoltage"]=unit=="mV"?value/1000:value;
                        }
                    }
                }
            } catch(FileNotFoundException) {}
        }
        public static void Hwinfo(Sample d,bool singleAdapter) {
            using(var reg=Registry.CurrentUser.OpenSubKey(@"SOFTWARE\HWiNFO64\VSB")) {
                if(reg==null) return;
                var running=Process.GetProcessesByName("HWiNFO64");
                foreach(var process in running) process.Dispose();
                if(running.Length==0) return;
                foreach(string key in reg.GetValueNames().Where(k=>Regex.IsMatch(k,@"^ValueRaw\d+$"))) {
                    string index=key.Substring(8);
                    string label=Convert.ToString(reg.GetValue("Label"+index)).Trim();
                    string reading=Convert.ToString(reg.GetValue("Value"+index)).Trim();
                    string sensor=Convert.ToString(reg.GetValue("Sensor"+index));
                    double n;
                    string raw=Convert.ToString(reg.GetValue(key));
                    if(!Double.TryParse(raw,NumberStyles.Float,CultureInfo.InvariantCulture,out n) &&
                       !Double.TryParse(raw,NumberStyles.Float,CultureInfo.CurrentCulture,out n)) continue;
                    if(Double.IsNaN(n)||Double.IsInfinity(n)) continue;
                    bool gpu=sensor.IndexOf("GPU",StringComparison.OrdinalIgnoreCase)>=0;
                    if(gpu && (!singleAdapter || !d.ContainsKey("gpu") || sensor.IndexOf((string)d["gpu"],StringComparison.OrdinalIgnoreCase)<0)) continue;
                    if(reading.EndsWith("RPM",StringComparison.OrdinalIgnoreCase)) {
                        if(Regex.IsMatch(label,@"^(CPU([ _-]?Fan(?:[ _-]?1)?)?|CPU 风扇)$",RegexOptions.IgnoreCase)) d["cpuFan"]=n;
                        if(gpu && Regex.IsMatch(label,@"^(GPU Fan(?:1| 1)?|GPU 风扇)$",RegexOptions.IgnoreCase)) d["gpuFan"]=n;
                    }
                    if(reading.EndsWith(" V")) {
                        if(Regex.IsMatch(label,@"^(Vcore|CPU Vcore|VR VOUT|CPU Core Voltage)$",RegexOptions.IgnoreCase)) d["cpuVoltage"]=n;
                        if(gpu && Regex.IsMatch(label,@"^(GPU (Core )?Voltage|GPU 核心电压)$",RegexOptions.IgnoreCase)) d["gpuVoltage"]=n;
                    }
                    if(reading.EndsWith(" W") && Regex.IsMatch(label,@"^(CPU Package Power|CPU 封装功耗)$",RegexOptions.IgnoreCase)) d["cpuPower"]=n;
                    if(gpu && reading.EndsWith(" W") && label.Equals("GPU Total Board Power",StringComparison.OrdinalIgnoreCase)) d["gpuPower"]=n;
                    if(reading.EndsWith(" MHz") && Regex.IsMatch(label,@"^(Average Effective Clock|平均有效频率)$",RegexOptions.IgnoreCase)) {
                        d["cpuMHz"]=n; d["clockLabel"]="有效频率";
                    }
                    if(reading.EndsWith("°C")) {
                        if(label=="CPU Package" || label=="CPU 封装" || label=="CPU (Tctl/Tdie)") d["cpuTemp"]=n;
                        if(gpu && (label=="GPU Temperature" || label=="GPU 温度")) d["gpuTemp"]=n;
                        if(gpu && label=="GPU Hot Spot Temperature") d["hotspot"]=n;
                        if(gpu && label=="GPU Memory Junction Temperature") d["memTemp"]=n;
                    }
                }
            }
        }
    }
}
