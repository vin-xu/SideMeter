using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Win32;

namespace Neon {
    using Sample = Dictionary<string,object>;

    // Construct on one background worker; publish the completed snapshot to the sampler.
    sealed class HardwareInventory {
        public Disk[] Disks = new Disk[0];
        public List<Sample> Drivers = new List<Sample>();
        public HashSet<string> PhysicalNics = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly Sample Details = new Sample();
        public string[] PageFiles;

        public static HardwareInventory Discover() {
            var info = new HardwareInventory();
            Telemetry.Try(() => info.Disks = Disk.Discover());
            Telemetry.Try(() => info.PhysicalNics = new HashSet<string>(
                WindowsMetrics.Query(@"root\StandardCimv2","SELECT InterfaceGuid FROM MSFT_NetAdapter WHERE HardwareInterface=True")
                    .Select(p=>Convert.ToString(p["InterfaceGuid"])), StringComparer.OrdinalIgnoreCase));
            Telemetry.Try(() => info.Drivers = WindowsMetrics.Query(@"root\cimv2",
                "SELECT Name,PNPDeviceID,DriverDate,DriverVersion FROM Win32_VideoController"));
            Telemetry.Try(info.ReadCpu);
            if(!info.Details.ContainsKey("nominalMHz")) Telemetry.Try(() => WindowsMetrics.ReadNominalSpeed(info.Details));
            Telemetry.Try(() => WindowsMetrics.CpuLayout(info.Details));
            // PF_VIRT_FIRMWARE_ENABLED reports virtualization exposed by the OS.
            info.Details["virtualizationEnabled"]=WindowsMetrics.IsProcessorFeaturePresent(21);
            if (!info.Details.ContainsKey("cpu")) Telemetry.Try(() => info.Details["cpu"] = Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\CentralProcessor\0","ProcessorNameString",null));
            Telemetry.Try(info.ReadMemory);
            Telemetry.Try(() => info.PageFiles = WindowsMetrics.Query(@"root\cimv2","SELECT Name FROM Win32_PageFileUsage")
                .Select(p=>Convert.ToString(p["Name"])).ToArray());
            return info;
        }
        void ReadCpu() {
            var rows=WindowsMetrics.Query(@"root\cimv2","SELECT Name,MaxClockSpeed FROM Win32_Processor");
            var names=rows.Select(p=>Convert.ToString(p["Name"]).Trim()).Where(n=>n.Length>0).Distinct();
            string name=String.Join(" / ",names);
            if(name.Length!=0) Details["cpu"]=name;
            var speeds=rows.Select(p=>Convert.ToDouble(p["MaxClockSpeed"])).Distinct().ToArray();
            if(speeds.Length==1 && speeds[0]>0) Details["nominalMHz"]=speeds[0];
        }
        void ReadMemory() {
            // SELECT * also works with old WMI providers that lack ConfiguredClockSpeed.
            var dimms=WindowsMetrics.Query(@"root\cimv2","SELECT * FROM Win32_PhysicalMemory");
            if(dimms.Count==0) return;
            double capacity=dimms.Sum(p=>Convert.ToDouble(p["Capacity"]));
            if(capacity>0) Details["installedRam"]=capacity/1073741824;
            var forms=dimms.Select(p=>Convert.ToInt32(p["FormFactor"])).Distinct().ToArray();
            if(forms.Length==1 && (forms[0]==8 || forms[0]==12)) Details["formFactor"]=forms[0]==8?"DIMM":"SO-DIMM";
            var speeds=dimms.Select(p=>p.ContainsKey("ConfiguredClockSpeed")?Convert.ToInt32(p["ConfiguredClockSpeed"]):0).Distinct().ToArray();
            if(speeds.Length==1 && speeds[0]>0) Details["ramSpeed"]=speeds[0];
            var arrays=WindowsMetrics.Query(@"root\cimv2","SELECT MemoryDevices FROM Win32_PhysicalMemoryArray WHERE Use=3");
            int slots=arrays.Sum(p=>Convert.ToInt32(p["MemoryDevices"]));
            if(slots>=dimms.Count) Details["slots"]=dimms.Count+" / "+slots;
        }
    }
}
