# 第三方组件声明

SideMeter 由 Vincent Xu 开发，自有代码采用 [MIT 许可证](LICENSE)。下表列出 SideMeter 1.0.1 Windows x64 便携版包含的第三方组件。文件路径均以解压后的应用目录为起点。

| 组件和版本 | 用途 | 许可证、声明与源码 |
| --- | --- | --- |
| Microsoft.Web.WebView2 1.0.2903.40 | 显示仪表盘界面。随包文件为 `Microsoft.Web.WebView2.Core.dll` 和 x64 `WebView2Loader.dll`。 | 原包条款见 `licenses/WebView2-LICENSE.txt` 和 `licenses/WebView2-NOTICE.txt`。[微软发布包](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.2903.40) |
| LibreHardwareMonitorLib 0.9.6 | 读取硬件传感器。 | MPL-2.0。许可全文、上游声明及对应源码分别保存在 `HardwareSensors/licenses/` 下的 `LICENSE`、`THIRD-PARTY-NOTICES.txt` 和 `LibreHardwareMonitor-0.9.6-source.zip`。[版本源码](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/tree/v0.9.6) |
| BlackSharp.Core 1.0.7 | 为传感器依赖库提供基础功能。 | MPL-2.0。[对应源码](https://github.com/Blacktempel/BlackSharp/tree/c70b735c6cec123ee8a046ac4a0bc6c606f52cf0) |
| DiskInfoToolkit 1.1.2 | 读取存储设备信息。 | MPL-2.0。[对应源码](https://github.com/Blacktempel/DiskInfoToolkit/tree/25319eae5781e75bcf141e844ceab2afe94d40ea) |
| RAMSPDToolkit-NDD 1.4.2 | 读取内存条的 SPD 信息。 | MPL-2.0。[对应源码](https://github.com/Blacktempel/RAMSPDToolkit/tree/3b47b960e0830fef344624ad5e389675d5f0a1ce) |
| HidSharp 2.6.4 | 为传感器库提供 USB HID 设备访问。 | Apache-2.0。[版权声明与许可全文](licenses/HidSharp-LICENSE.txt)。[上游项目](https://software.seekye.com/hidsharp) |
| PawnIO.Modules 0.2.2 | LibreHardwareMonitorLib 内嵌的 12 个硬件访问模块。 | 模块采用 LGPL-2.1-or-later，许可全文见 `HardwareSensors/licenses/COPYING`。完整模块源码和构建材料随程序提供，位置见下文。[固定版本源码](https://github.com/namazso/PawnIO.Modules/tree/e12a858d952461ee2e919897cacbff7f905fe370) |
| PawnIO Setup 2.2.0 | 用户启用硬件传感器时，SideMeter 可调用 `HardwareSensors/PawnIO_setup.exe` 安装驱动。 | 官方二进制版采用专有许可，作者允许原样再分发安装器。SideMeter 随包提供上游原件。单独发布的驱动源码采用 GPL-2.0-or-later 并附例外条款。[安装器发布页](https://github.com/namazso/PawnIO.Setup/releases/tag/2.2.0) · [官方再分发说明](https://github.com/namazso/PawnIO.Modules/wiki/Using-PawnIO-Modules#licensing-considerations) · [驱动源码许可](https://github.com/namazso/PawnIO/tree/2.2.0#license) |

## PawnIO 模块源码

解压程序包里的 `HardwareSensors/licenses/PawnIO.Modules-0.2.2-source.zip` 即可离线查看模块的 `.p` 源文件、`include/` 头文件、`_pawn/` 中的编译工具及其源码包，以及 `.github/workflows/ci.yml` 中的构建步骤。归档保留了上游各文件的版权与许可声明。

本版 DLL 内嵌的模块为 AMDFamily0F、AMDFamily10、AMDFamily17、IntelMSR、IsaBridgeEC、LpcACPIEC、LpcCrOSEC、LpcIO、RyzenSMU、SmbusI801、SmbusNCT6793 和 SmbusPIIX4。逐个计算 SHA-256 后，12 个模块均与官方 0.2.2 发布包中的同名签名文件一致。对应源码提交为 `e12a858d952461ee2e919897cacbff7f905fe370`。[官方签名模块发布包](https://github.com/namazso/PawnIO.Modules/releases/tag/0.2.2)

随附的 LibreHardwareMonitor 0.9.6 源码归档还保留了上游项目当时收录的 PawnIO 2.1.0 安装器。SideMeter 的安装入口使用程序目录 `HardwareSensors/` 下的 2.2.0 安装器。

## .NET 库

以下程序集随硬件传感器采集器分发，位于 `HardwareSensors/`。对应 NuGet 包均标注 MIT 许可证。[版权声明与许可全文](licenses/dotnet-LICENSE.txt)。

| 版本 | 程序集 |
| --- | --- |
| 10.0.3 | Microsoft.Bcl.AsyncInterfaces、System.CodeDom、System.Collections.Immutable、System.Formats.Nrbf、System.IO.Pipelines、System.Reflection.Metadata、System.Resources.Extensions、System.Text.Encodings.Web、System.Text.Json、System.Threading.AccessControl |
| 6.1.2 | System.Runtime.CompilerServices.Unsafe |
| 6.0.0 | Microsoft.Bcl.HashCode、System.Security.AccessControl |
| 5.0.0 | System.Security.Principal.Windows |
| 4.6.3 | System.Memory、System.Threading.Tasks.Extensions |
| 4.6.1 | System.Buffers、System.Numerics.Vectors |

原包附带的第三方声明见 [.NET 10.0.3](licenses/dotnet-10.0.3-NOTICES.txt)、[System.Security.AccessControl 6.0.0](licenses/System.Security.AccessControl-6.0.0-NOTICES.txt) 和 [System.Security.Principal.Windows 5.0.0](licenses/System.Security.Principal.Windows-5.0.0-NOTICES.txt)。
