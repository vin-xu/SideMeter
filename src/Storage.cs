using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Neon {
    using Sample = Dictionary<string,object>;
    sealed class Disk {
        public string Key, Name, Number, Instance, Firmware, Bus, PnpId, Media;
        public double? Size, Allocated;
        public bool Boot;
        public string[] Letters;
        string storagePath;
        static List<Sample> OptionalQuery(string scope,string query) {
            try { return WindowsMetrics.Query(scope,query); }
            catch(ManagementException) {} catch(UnauthorizedAccessException) {} catch(COMException) {}
            return new List<Sample>();
        }
        static string[] CounterInstances() {
            string[] names=null;
            Telemetry.Try(()=>names=new PerformanceCounterCategory("PhysicalDisk").GetInstanceNames());
            if(names!=null && names.Any(n=>n.Length>0 && Char.IsDigit(n[0]))) return names;
            return OptionalQuery(@"root\cimv2","SELECT Name FROM Win32_PerfRawData_PerfDisk_PhysicalDisk")
                .Select(p=>Convert.ToString(p["Name"])).ToArray();
        }
        static string BusName(object type) {
            switch(Convert.ToString(type)) {
                case "1": return "SCSI"; case "3": return "ATA"; case "7": return "USB";
                case "8": return "RAID"; case "9": return "iSCSI"; case "10": return "SAS";
                case "11": return "SATA"; case "12": return "SD"; case "13": return "MMC";
                case "14": return "虚拟磁盘"; case "15": return "文件支持的虚拟磁盘";
                case "16": return "存储空间"; case "17": return "NVMe"; default: return "";
            }
        }
        public static Disk[] Discover() {
            const string storage=@"root\Microsoft\Windows\Storage", cim=@"root\cimv2";
            var drives=OptionalQuery(storage,"SELECT ObjectId,Number,FriendlyName,SerialNumber,UniqueId,BusType,Size,AllocatedSize,IsBoot FROM MSFT_Disk");
            var parts=OptionalQuery(storage,"SELECT DiskNumber,DriveLetter FROM MSFT_Partition");
            var media=OptionalQuery(storage,"SELECT FriendlyName,SerialNumber,MediaType FROM MSFT_PhysicalDisk");
            var models=OptionalQuery(cim,"SELECT Index,Model,Size,FirmwareRevision,PNPDeviceID FROM Win32_DiskDrive");
            var instances=CounterInstances();
            if(drives.Count==0) foreach(var model in models) {
                drives.Add(new Sample {{"Number",model["Index"]},{"FriendlyName",model["Model"]},{"SerialNumber",null},
                    {"UniqueId",model["PNPDeviceID"]},{"BusType",null},{"Size",model["Size"]},{"AllocatedSize",null},{"IsBoot",null}});
            }
            var result=new List<Disk>();
            foreach(var row in drives) {
                var disk=new Disk();
                uint number;
                if(!UInt32.TryParse(Convert.ToString(row["Number"],CultureInfo.InvariantCulture),NumberStyles.None,CultureInfo.InvariantCulture,out number)) continue;
                disk.Number=number.ToString(CultureInfo.InvariantCulture);
                disk.Name=Convert.ToString(row["FriendlyName"]).Trim();
                if(row.ContainsKey("ObjectId") && row["ObjectId"]!=null) {
                    var id=Convert.ToString(row["ObjectId"]).Replace("\\","\\\\").Replace("\"","\\\"");
                    disk.storagePath="MSFT_Disk.ObjectId=\""+id+"\"";
                }
                var physical=media.Where(p=>Convert.ToString(p["FriendlyName"]).Trim()==disk.Name &&
                    Convert.ToString(p["SerialNumber"]).Trim()==Convert.ToString(row["SerialNumber"]).Trim()).Take(2).ToArray();
                if(physical.Length==1) {
                    var type=Convert.ToInt32(physical[0]["MediaType"]);disk.Media=type==4?"SSD":type==3?"HDD":null;
                }
                disk.Key=DiskKey(row);
                disk.Bus=BusName(row["BusType"]);
                double size=Convert.ToDouble(row["Size"])/1e9;
                if(size>0) disk.Size=size;
                if(row["AllocatedSize"]!=null) disk.Allocated=Convert.ToDouble(row["AllocatedSize"])/1e9;
                disk.Boot=Convert.ToBoolean(row["IsBoot"]);
                disk.Letters=parts.Where(p=>Convert.ToString(p["DiskNumber"])==disk.Number)
                    .Select(p=>Convert.ToString(p["DriveLetter"])).Where(l=>l.Length==1 && char.IsLetter(l[0])).Distinct().ToArray();
                disk.Instance=instances.FirstOrDefault(n=>n.Split(' ')[0]==disk.Number);
                if(disk.Letters.Length==0 && disk.Instance!=null) disk.Letters=disk.Instance.Split(' ')
                    .Where(token=>token.Length==2 && Char.IsLetter(token[0]) && token[1]==':').Select(token=>token.Substring(0,1)).ToArray();
                if(row["IsBoot"]==null) disk.Boot=disk.Letters.Any(l=>Environment.SystemDirectory.StartsWith(l+":",StringComparison.OrdinalIgnoreCase));
                var mdl=models.FirstOrDefault(p=>Convert.ToString(p["Index"])==disk.Number);
                if(mdl!=null) { disk.Firmware=Convert.ToString(mdl["FirmwareRevision"]).Trim(); disk.PnpId=Convert.ToString(mdl["PNPDeviceID"]); }
                result.Add(disk);
            }
            foreach(var group in result.GroupBy(disk=>disk.Key).Where(group=>group.Count()>1).ToArray())
                foreach(var disk in group) disk.Key+="|"+(String.IsNullOrEmpty(disk.PnpId)?disk.Number:disk.PnpId);
            return result.OrderBy(disk=>UInt32.Parse(disk.Number,CultureInfo.InvariantCulture)).ToArray();
        }
        static string DiskKey(Sample row) {
            var unique=Convert.ToString(row["UniqueId"]).Trim();
            return unique.Length>0?unique:Convert.ToString(row["FriendlyName"]).Trim()+"|"+Convert.ToString(row["SerialNumber"]).Trim();
        }
        public bool SameVolumes(Disk other) {
            return other!=null && Key==other.Key && Number==other.Number && Letters.SequenceEqual(other.Letters,StringComparer.OrdinalIgnoreCase);
        }
        public void Describe(Sample d) {
            d["disk"]=Name; d["diskNumber"]=Number; d["diskBus"]=Bus; d["firmware"]=Firmware;
            if(Size.HasValue) {
                d["diskTotal"]=Size.Value;
                if(Allocated.HasValue) d["diskUnallocated"]=Math.Max(0,Size.Value-Allocated.Value);
            }
            d["systemDisk"]=Boot?"是":"否";d["diskType"]=Media;
            if(Letters.Length>0) d["volumes"]=String.Join(" / ",Letters.Select(x=>x+":"));
        }
        public void Capacity(Sample d) {
            if(Bus=="NVMe") Link(d);
            if(Letters.Length==0) return;
            double total=0,free=0;
            foreach(var letter in Letters) {
                var volume=new DriveInfo(letter);
                if(!volume.IsReady) return;
                total+=volume.TotalSize/1e9; free+=volume.TotalFreeSpace/1e9;
            }
            d["formattedGB"]=total;d["diskFree"]=free; d["diskVolumeUsed"]=Math.Max(0,total-free);
            if(Allocated.HasValue) {
                d["diskOther"]=Math.Max(0,Allocated.Value-total);
                d["diskUsed"]=Math.Max(0,Allocated.Value-free);
            }
        }
        [StructLayout(LayoutKind.Sequential)] struct Property { public Guid format; public uint id; }
        [DllImport("cfgmgr32.dll",CharSet=CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node,string id,uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_Parent(out uint parent,uint node,uint flags);
        [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_PropertyW(uint node,ref Property key,out uint type,out uint value,ref uint length,uint flags);
        static uint PciProperty(uint node,uint id) {
            var property=new Property{format=new Guid("3ab22e31-8264-4b4e-9af5-a8d2d8e33e62"),id=id};
            uint type,value,length=4;
            return CM_Get_DevNode_PropertyW(node,ref property,out type,out value,ref length,0)==0 ? value : 0;
        }
        void Link(Sample d) {
            uint node,controller;
            if(String.IsNullOrEmpty(PnpId) || CM_Locate_DevNodeW(out node,PnpId,0)!=0 || CM_Get_Parent(out controller,node,0)!=0) return;
            foreach(var entry in new[]{Tuple.Create("diskLink",9u),Tuple.Create("diskLinkMax",11u)}) {
                uint gen=PciProperty(controller,entry.Item2), width=PciProperty(controller,entry.Item2+1);
                if(gen>=1 && gen<=7 && width>=1 && width<=32) d[entry.Item1]="PCIe "+gen+".0 ×"+width;
            }
        }
        [DllImport("kernel32.dll",SetLastError=true,CharSet=CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr sa,uint creation,uint flags,IntPtr template);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool DeviceIoControl(SafeFileHandle device,uint code,byte[] input,int inputSize,[Out] byte[] output,int outputSize,out int bytes,IntPtr overlapped);

        // Standard Windows StorageDeviceProtocolSpecificProperty, NVMe SMART / Health log (02h).
        public void Smart(Sample d) {
            if(Bus=="NVMe") ReadNvmeHealth(d);
            if(storagePath==null || (d.ContainsKey("diskTemp") && (Media!="SSD" || d.ContainsKey("diskHealth")))) return;
            var rows=OptionalQuery(@"root\Microsoft\Windows\Storage","ASSOCIATORS OF {"+storagePath+
                "} WHERE AssocClass=MSFT_DiskToStorageReliabilityCounter ResultClass=MSFT_StorageReliabilityCounter");
            if(rows.Count!=1) return;
            var counter=rows[0];
            int temp=Convert.ToInt32(counter["Temperature"]);
            if(!d.ContainsKey("diskTemp") && temp>0 && temp<150) d["diskTemp"]=temp;
            if(Media=="SSD" && !d.ContainsKey("diskHealth") && counter["Wear"]!=null) {
                int wear=Convert.ToInt32(counter["Wear"]);
                if(wear>=0 && wear<=100) d["diskHealth"]=100-wear;
            }
        }
        void ReadNvmeHealth(Sample d) {
            using(var handle=CreateFile(@"\\.\PhysicalDrive"+Number,0,3,IntPtr.Zero,3,0,IntPtr.Zero)) {
                if(handle.IsInvalid) return;
                byte[] input=new byte[560], output=new byte[560]; int bytes;
                foreach(var p in new[]{new[]{0,50},new[]{8,3},new[]{12,2},new[]{16,2},new[]{24,40},new[]{28,512}})
                    Buffer.BlockCopy(BitConverter.GetBytes(p[1]),0,input,p[0],4);
                if(!DeviceIoControl(handle,0x2D1400,input,input.Length,output,output.Length,out bytes,IntPtr.Zero) || bytes<48) return;
                int offset=BitConverter.ToInt32(output,24);
                if(offset<40 || offset>bytes-14 || BitConverter.ToUInt32(output,28)<6) return;
                int start=8+offset, kelvin=BitConverter.ToUInt16(output,start+1);
                if(kelvin>200 && kelvin<500) d["diskTemp"]=kelvin-273;
                d["diskHealth"]=Math.Max(0,100-(int)output[start+5]);
                d["diskStatus"]=output[start]==0?"正常":"SMART 警告";
            }
        }
    }
}
