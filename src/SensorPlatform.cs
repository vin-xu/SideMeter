using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Neon {
    class SensorPlatform {
        const string InstallerHash="1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032";

        public virtual bool DriverInstalled() {
            using(var machine=RegistryKey.OpenBaseKey(RegistryHive.LocalMachine,RegistryView.Registry64))
            using(var service=machine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\PawnIO"))
                return service!=null;
        }

        public virtual Task<int> InstallAsync(string directory) {
            return Task.Run(()=>{
                var setup=Path.Combine(directory,"PawnIO_setup.exe");
                using(var file=File.Open(setup,FileMode.Open,FileAccess.Read,FileShare.Read))
                using(var sha=SHA256.Create()) {
                    if(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","")!=InstallerHash)
                        throw new InvalidDataException("PawnIO 安装程序校验失败，请重新解压 SideMeter 发行包。");
                    using(var process=Process.Start(new ProcessStartInfo(setup,"-install -silent"){
                        UseShellExecute=true,Verb="runas",WorkingDirectory=directory
                    })) {
                        process.WaitForExit();
                        return process.ExitCode;
                    }
                }
            });
        }

        public virtual Process StartCollector(string path,string pipeName) {
            return Process.Start(new ProcessStartInfo(path,pipeName){
                UseShellExecute=true,Verb="runas",WorkingDirectory=Path.GetDirectoryName(path)
            });
        }
    }
}
