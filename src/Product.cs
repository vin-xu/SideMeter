using System.Reflection;
using System.Runtime.InteropServices;

// Resolve vendor drivers from the system, and the packaged metrics module beside the executable.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32 | DllImportSearchPath.AssemblyDirectory)]

[assembly: AssemblyTitle(Neon.Program.ProductName)]
[assembly: AssemblyProduct(Neon.Program.ProductName)]
[assembly: AssemblyCompany("Vincent Xu")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Vincent Xu")]
[assembly: AssemblyDescription("Windows 副屏硬件监测条")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.6.2", FrameworkDisplayName=".NET Framework 4.6.2")]
[assembly: AssemblyVersion("1.0.2.0")]
[assembly: AssemblyFileVersion("1.0.2.0")]
