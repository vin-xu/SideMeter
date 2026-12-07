using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Neon {
    using Sample=Dictionary<string,object>;
    sealed class Telemetry : IDisposable {
        const ulong InventoryIntervalMs=120000, FirstDiskRetryMs=5000, MaxDiskRetryMs=30000;
        volatile HardwareInventory inventory=new HardwareInventory();
        volatile Disk[] disks=new Disk[0];
        public Disk[] Disks { get { return disks; } }
        public volatile string PreferredDisk;
        public volatile bool QueryFeatureLevel;
        readonly Nvidia gpu=new Nvidia();
        readonly AdvancedSensors vendor=new AdvancedSensors();
        readonly NetworkSampler net=new NetworkSampler();
        readonly CpuTimes cpu=new CpuTimes();
        readonly PeakWindow diskPeaks=new PeakWindow();
        string[] processorInstances;
        Counters pdh, diskCounters;
        Task<HardwareInventory> scan;
        Task<Disk[]> diskInventory;
        Task<Sample> diskScan;
        Disk selected, pendingDisk;
        Sample diskDetails=new Sample();
        ulong nextScan, lastDeviceChange, nextDisk;
        int deviceChange;
        string diskLayout="";
        ulong nextDiskInventory, retryDisksAt, retryDelay=FirstDiskRetryMs;
        bool refreshInventory, refreshDisks, incompleteDisks, missingRates;
        public Telemetry(string diskKey) { PreferredDisk=diskKey; }

        internal static void Try(Action read) {
            try { read(); }
            catch(Exception ex) {
                if(ex is OutOfMemoryException || ex is AccessViolationException) throw;
                Debug.WriteLine(ex.Message);
            }
        }
        public void DevicesChanged() { Interlocked.Exchange(ref deviceChange,1); }
        public void WaitForInventory(int milliseconds) {
            // Used only by the one-shot probe. Live samples never wait on a WMI provider.
            var pending=new Task[]{scan,diskInventory}.Where(t=>t!=null).ToArray();
            Try(()=>Task.WaitAll(pending,milliseconds));
        }
        static string DriverKey(Sample row) { return row["PNPDeviceID"]+"|"+row["DriverVersion"]; }
        void UpdateInventory(ulong now) {
            if(now-lastDeviceChange>=2000 && Interlocked.Exchange(ref deviceChange,0)!=0) {
                lastDeviceChange=now;
                refreshInventory=refreshDisks=true;
                vendor.ReleaseGraphics();
            }
            if(scan!=null && scan.IsCompleted) {
                var completed=scan;
                scan=null;
                Try(()=>{
                    var next=completed.GetAwaiter().GetResult();
                    if(!inventory.Drivers.Select(DriverKey).SequenceEqual(next.Drivers.Select(DriverKey)))
                        vendor.ReleaseGraphics();
                    inventory=next;
                    net.Invalidate();
                });
                nextScan=now+InventoryIntervalMs;
            }
            if(scan==null && (refreshInventory || now>=nextScan)) {
                refreshInventory=false;
                scan=Task.Run(()=>HardwareInventory.Discover());
            }
        }
        void UpdateDiskInventory(ulong now) {
            if(diskInventory!=null && diskInventory.IsCompleted) {
                var completed=diskInventory;
                diskInventory=null;
                Disk[] found=new Disk[0];
                Try(()=>found=completed.GetAwaiter().GetResult());
                ApplyDisks(found);
                nextDiskInventory=now+InventoryIntervalMs;
                retryDisksAt=now+retryDelay;
            }
            if(diskInventory!=null) return;
            bool retry=(incompleteDisks || missingRates) && now>=retryDisksAt;
            if(!refreshDisks && now<nextDiskInventory && !retry) return;
            retryDelay=retry && !refreshDisks && now<nextDiskInventory ? Math.Min(MaxDiskRetryMs,retryDelay*2) : FirstDiskRetryMs;
            refreshDisks=false;
            diskInventory=Task.Run(()=>Disk.Discover());
        }
        void ApplyDisks(Disk[] found) {
            incompleteDisks=found.Length==0 || found.Any(d=>d.Instance==null);
            foreach(var disk in found.Where(d=>d.Instance==null)) {
                // Keep a working binding only while inventory independently confirms the same device and volumes.
                var previous=disks.FirstOrDefault(disk.SameVolumes);
                if(previous!=null) disk.Instance=previous.Instance;
            }
            string layout=String.Join(";",found.Select(d=>d.Key+"|"+d.Number+"|"+d.Instance));
            if(layout!=diskLayout || missingRates) ResetDiskCounters();
            diskLayout=layout;
            disks=found;
        }
        void ResetDiskCounters() {
            if(diskCounters!=null) diskCounters.Dispose();
            diskCounters=null; diskPeaks.Clear();
        }
        void ConfigureSystem() {
            pdh=new Counters();
            pdh.Add("cpuLoad",@"\Processor Information(_Total)\% Processor Time");
            pdh.Add("cpuMHz",@"\Processor Information(_Total)\Processor Frequency");
            if(processorInstances==null) processorInstances=WindowsMetrics.ProcessorInstances();
            pdh.Add("cpuPerformance",@"\Processor Information(_Total)\% Processor Performance");
            foreach(var entry in new[]{new[]{"ramModified","Modified Page List Bytes"},new[]{"ramFreeZero","Free & Zero Page List Bytes"},
                new[]{"standbyCore","Standby Cache Core Bytes"},new[]{"standbyNormal","Standby Cache Normal Priority Bytes"},new[]{"standbyLow","Standby Cache Reserve Bytes"}})
                pdh.Add(entry[0],@"\Memory\"+entry[1]);
            pdh.AddProcessors(processorInstances);
        }
        void ConfigureDisk(Disk disk) {
            diskCounters=new Counters();
            foreach(var drive in Disks.Where(x=>x.Instance!=null))
                diskCounters.Add("idle"+drive.Number,@"\PhysicalDisk("+drive.Instance+@")\% Idle Time");
            if(disk==null || disk.Instance==null) return;
            string prefix=@"\PhysicalDisk("+disk.Instance+@")\";
            diskCounters.Add("diskRead",prefix+"Disk Read Bytes/sec");
            diskCounters.Add("diskWrite",prefix+"Disk Write Bytes/sec");
            diskCounters.Add("responseSeconds",prefix+"Avg. Disk sec/Transfer");
            diskCounters.Add("readQueue",prefix+"Avg. Disk Read Queue Length");
            diskCounters.Add("writeQueue",prefix+"Avg. Disk Write Queue Length");
        }
        void UpdateDisk(ulong now, Disk disk) {
            if(diskScan!=null && diskScan.IsCompleted) {
                var completed=diskScan;
                diskScan=null;
                Try(()=>{
                    var details=completed.GetAwaiter().GetResult();
                    if(pendingDisk.SameVolumes(disk))
                        diskDetails=details;
                });
            }
            if(disk==null || diskScan!=null || now<nextDisk) return;
            pendingDisk=disk;
            nextDisk=now+15000;
            diskScan=Task.Run(()=>{
                var details=new Sample();
                Try(()=>disk.Capacity(details)); Try(()=>disk.Smart(details));
                return details;
            });
        }
        public Sample Read() {
            ulong now=WindowsMetrics.GetTickCount64();
            UpdateInventory(now);
            UpdateDiskInventory(now);
            var disks=Disks;
            string preferred=PreferredDisk;
            var pick=disks.FirstOrDefault(drive=>drive.Key==preferred) ?? disks.FirstOrDefault(drive=>drive.Boot) ?? disks.FirstOrDefault();
            if(pick==null ? selected!=null : !pick.SameVolumes(selected)) {
                ResetDiskCounters(); diskDetails.Clear(); nextDisk=0;
            }
            selected=pick;
            if(pdh==null) ConfigureSystem();
            if(diskCounters==null) ConfigureDisk(pick);
            UpdateDisk(now,pick);
            var d=new Sample(inventory.Details);
            foreach(var detail in diskDetails) d[detail.Key]=detail.Value;
            if(pick!=null) pick.Describe(d);
            d["stamp"]=DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            d["chosenDisk"]=pick==null?"":pick.Key;
            Try(()=>pdh.Read(d)); cpu.Read(d);
            Try(()=>diskCounters.Read(d));
            missingRates=pick!=null && !(d.ContainsKey("diskRead") && d.ContainsKey("diskWrite"));
            if(!missingRates && !incompleteDisks) { retryDelay=FirstDiskRetryMs; retryDisksAt=now+retryDelay; }
            WindowsMetrics.Ram(d);
            Try(()=>net.Read(d,inventory.PhysicalNics));
            Try(()=>gpu.Read(d));
            Try(()=>vendor.ReadGpu(d,QueryFeatureLevel));
            if(!d.ContainsKey("gpu") && inventory.Drivers.Count>0) d["gpu"]=Convert.ToString(inventory.Drivers[0]["Name"]);
            object value;
            if(d.TryGetValue("cpuLoad",out value)) d["cpuLoad"]=Math.Min(100,Convert.ToDouble(value));
            if(pick!=null && d.TryGetValue("idle"+pick.Number,out value)) d["idle"]=Math.Min(100,(double)value);
            foreach(string key in new[]{"diskRead","diskWrite"}) if(d.ContainsKey(key)) d[key]=Convert.ToDouble(d[key])/1e6;
            d["uptimeSeconds"]=now/1000UL;
            AddDetails(d);
            return d;
        }
        void AddDetails(Sample d) {
            Try(()=>WindowsMetrics.Compressed(d));
            if(d.ContainsKey("ramTotal") && d.ContainsKey("installedRam"))
                d["ramReserved"]=Math.Max(0,(Convert.ToDouble(d["installedRam"])-Convert.ToDouble(d["ramTotal"]))*1024);
            if(d.ContainsKey("nominalMHz") && d.ContainsKey("cpuPerformance")) {
                d["cpuMHz"]=Convert.ToDouble(d["nominalMHz"])*Convert.ToDouble(d["cpuPerformance"])/100;
                d["clockLabel"]="折算频率";
            }
            Try(()=>ExtraSensors.Afterburner(d,vendor.SingleGraphicsAdapter));
            Try(()=>ExtraSensors.Hwinfo(d,vendor.SingleGraphicsAdapter));
#if FRAMEVIEW
            Try(()=>vendor.ReadFrame(d));
#endif
            if(d.ContainsKey("gpu")) {
                var matches=inventory.Drivers.Where(row=>String.Equals(Convert.ToString(row["Name"]),Convert.ToString(d["gpu"]),StringComparison.OrdinalIgnoreCase)).ToArray();
                if(matches.Length==1) {
                    d["driverVersion"]=matches[0]["DriverVersion"];
                    Try(()=>d["driverDate"]=System.Management.ManagementDateTimeConverter.ToDateTime(Convert.ToString(matches[0]["DriverDate"])).ToString("yyyy-MM-dd"));
                }
            }
            if(d.ContainsKey("diskRead") && d.ContainsKey("diskWrite"))
                diskPeaks.Record(d,(double)d["diskRead"],(double)d["diskWrite"],"diskReadPeak","diskWritePeak");
            if(selected!=null) {
                d["diskReadTotal"]=diskCounters.TotalGB("diskRead"); d["diskWriteTotal"]=diskCounters.TotalGB("diskWrite");
                if(inventory.PageFiles!=null && selected.Letters.Length!=0)
                    d["pagefile"]=inventory.PageFiles.Any(p=>selected.Letters.Any(l=>p.StartsWith(l+":",StringComparison.OrdinalIgnoreCase)))?"是":"否";
            }
            d["diskActivity"]=String.Join(" · ",Disks.Where(drive=>d.ContainsKey("idle"+drive.Number)).Select(drive=>
                drive.Number+" ("+String.Join("/",drive.Letters)+") "+Math.Max(0,100-Convert.ToDouble(d["idle"+drive.Number])).ToString("0")+"%"));
            if(d.ContainsKey("standbyCore") && d.ContainsKey("standbyNormal") && d.ContainsKey("standbyLow"))
                d["standby"]=(Convert.ToDouble(d["standbyCore"])+Convert.ToDouble(d["standbyNormal"])+Convert.ToDouble(d["standbyLow"]))/1073741824;
        }
        public void Dispose() {
            ResetDiskCounters();
            if(pdh!=null) pdh.Dispose();
            vendor.Dispose(); gpu.Dispose();
        }
    }
}
