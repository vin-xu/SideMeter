# SideMeter

**简体中文** · [English](README.en.md)

SideMeter 是一款 Windows 副屏硬件监控工具。你可以在可调整大小的独立窗口中查看 CPU 和 GPU 负载、内存占用、磁盘读写和网速，也可以把监控栏固定在副屏顶部，让最大化的窗口在下方显示。

[下载 v1.0.3 便携版与源码](https://github.com/vin-xu/SideMeter/releases/tag/v1.0.3) · [观看演示](#产品演示57-秒) · [运行要求](#运行要求) · [从源码构建](#从源码构建)

![双屏桌面上，SideMeter 位于右侧竖屏顶部，文件资源管理器在下方。左上角放大显示了 CPU、GPU 和内存读数。](docs/dual-monitor-desk.webp)

<details open>
<summary><h2>使用场景展示 · 主屏全屏游戏时查看副屏</h2></summary>

主屏全屏运行游戏时，副屏顶部可以继续显示硬件读数，下方留给攻略或笔记。

![《影之刃零》双屏使用示意，主屏显示游戏，副屏顶部为监控栏，下方为攻略。](docs/phantom-blade-zero.webp)

</details>

## 产品演示（57 秒）

https://github.com/user-attachments/assets/addb007e-ea0c-4534-a270-5aa6748661a6

## 监控栏一览

导出视频时，可以对照 CPU 各逻辑处理器的负载、GPU 引擎利用率和显存用量。向网络盘复制文件时，可以同时观察本地磁盘的读取速度和网络发送速度。

![SideMeter 1.0.1 专业版深色界面，五个模块分别显示 CPU、GPU、内存、硬盘和网络的示例读数。](docs/live-monitor.webp)

*专业版布局，深色配色。图中为示例读数。*

<details>
<summary>查看同一布局的浅色配色</summary>

![SideMeter 1.0.1 专业版浅色界面，与上图使用相同的布局和示例读数。](docs/professional-light.webp)

在 **系统菜单 → 配色** 中选择「浅色」。切换配色会保留当前布局、指标及排列顺序。

</details>

## 运行要求

| 项目 | 1.0.3 版要求 |
| --- | --- |
| 操作系统 | Windows 10 1809 及以上版本，或 Windows 11 |
| 发行架构 | x64 |
| 主程序 | .NET Framework 4.6.2 或更高版本 |
| 界面 | Microsoft Edge WebView2 运行时 |
| 可选硬件传感器 | .NET Framework 4.7.2 或更高版本。安装 PawnIO 驱动时需要管理员授权。 |

## 下载与启动

中英文界面共用同一个 Windows x64 便携包。

| 文件 | 用途 |
| --- | --- |
| `SideMeter-1.0.3-win-x64.zip` | Windows x64 便携包，含可执行文件、界面资源和硬件传感器组件 |
| `SideMeter-1.0.3-source.zip` | 对应版本的源码、构建脚本和测试脚本 |

1. 打开[项目发布页](https://github.com/vin-xu/SideMeter/releases/tag/v1.0.3)，在 v1.0.3 的 **Assets** 中下载 `SideMeter-1.0.3-win-x64.zip`。
2. 将便携包完整解压到准备存放 SideMeter 的文件夹。
3. 双击 `SideMeter.exe` 启动。

升级时，先在旧版中选择 **系统菜单 → 退出软件**。如果设置保存在程序旁，解压到原位置并保留 `Data` 文件夹，或将它复制到新程序旁。使用用户目录的设置会自动沿用。v1.0.2 的「悬浮显示」升级后会打开为「独立窗口」。全新安装默认使用「预留顶部空间」。

## 显示与监控配置

| 设置入口 | 配置项 |
| --- | --- |
| 系统菜单 → 显示器 | 自动选择副屏，或按主副屏标识和分辨率从列表中指定显示器。 |
| 系统菜单 → 窗口 | 「独立窗口」可以跨屏拖动并调整大小。卡片按窗口宽度换行，内容较长时可上下滚动。窗口的位置和大小会在下次打开时恢复。「预留顶部空间」将监控栏固定在顶部，最大化窗口会在它下方显示。 |
| 系统菜单 → 监控硬盘 | 默认自动选择系统盘，也可指定要读取的磁盘。Windows 暂时无法提供读写速率时，SideMeter 会保留已识别的盘名并自动重试。 |
| 系统菜单 → 配色、语言 / Language | 分别设置深浅配色和界面语言。 |
| 监控栏 → 自定义 | 在「模块布局」「显示指标」「外观」中调整当前布局。 |
| 监控栏 → 我的方案 | 输入方案名并选择「另存为新方案」。已保存的方案可切换、重命名或批量删除。 |

监控栏提供「简洁」「普通」「专业版」「全量」四种预设。可显示的项目包括 CPU 负载、GPU 引擎利用率、显存、系统内存、磁盘读写和网络收发。GPU 引擎与传感器读数取决于硬件和驱动可提供的数据。

[![窗口设置，已选中「独立窗口」，同页可切换为「预留顶部空间」。](docs/live-window.webp)](docs/live-window.webp)

*在「系统菜单 → 窗口」选择「独立窗口」。拖动标题栏可以跨屏移动，拖动边框可以调整大小。*

### 可选硬件传感器

硬件传感器默认关闭。要读取受支持的 CPU 温度、风扇转速、电压或功耗，打开 **系统菜单 → 硬件传感器 → 启用硬件传感器**。

若系统缺少 PawnIO，选择 **安装并开始采集**，按 Windows 提示授权。若安装器要求重新启动，重启 Windows 后再次启用采集。选择 **停止采集** 可结束采集进程。已安装的 PawnIO 驱动由 Windows 单独管理。

## 设置存储、备份与恢复

在 **系统菜单 → 设置存储** 查看当前数据目录的完整路径。更改存储模式在下次启动时生效。每个目录单独保存配置和方案，切换目录后可以切回读取原有数据。

[![设置存储菜单局部，当前选中「自动选择」，也可选「程序目录」或「用户目录」。](docs/live-storage.webp)](docs/live-storage.webp)

*系统菜单 → 设置存储。选项下方的「当前目录」显示本次运行使用的数据位置。*

| 存储模式 | 目录选择规则 |
| --- | --- |
| 自动选择 | 首次运行时优先使用程序旁的 `Data\`。两处都有数据时优先使用程序目录。仅用户目录有数据时沿用用户目录。从临时目录启动或程序目录不可写时使用用户目录。 |
| 程序目录 | 将数据保存在 `SideMeter.exe` 同级的 `Data\`。手动选择该模式要求程序位于可写的非临时目录。 |
| 用户目录 | 配置和自定义方案保存在 `%APPDATA%\SideMeter`。可在此菜单的「当前目录」查看当前使用的位置。 |

- **备份**　在程序中记下当前数据目录，退出后复制其中的 `settings.json` 和整个 `WebView\`。前者保存主程序配置，后者包含界面数据和自定义方案。
- **恢复**　确认所选存储模式和目标目录，退出程序，将备份的文件和目录放回该位置，再启动程序。
- **重置**　退出程序后，将当前目录中的 `settings.json` 和 `WebView\` 移至备份位置。若希望在此目录生成默认配置，请先明确选择「程序目录」或「用户目录」，以免自动模式在重启时选中另一处已有配置。
- **重新解压**　仅使用程序目录存储时，更换为全新解压的目录即可获得默认配置。使用用户目录存储时，重新解压便携包后仍会读取原配置。

存储模式通常记录在程序旁的 `SideMeter.storage`。程序位于临时目录或目录不可写时，选择记录按程序路径保存在 `%APPDATA%\SideMeter\Locations\`。

## 从源码构建

在 64 位 Windows 上安装 Visual Studio 2022 构建工具，选择「使用 C++ 的桌面开发」、MSVC x64/x86 工具和 Windows SDK。在包含 `build.ps1` 的源码根目录执行以下命令。

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1 -Architecture x64
```

默认输出目录为 `build\app\`，入口为 `build\app\SideMeter.exe`。部署时复制整个输出目录。构建脚本会下载缺少的依赖并校验下载包的 SHA-256，默认依赖缓存位于源码根目录的 `.deps\`。

| 构建参数 | 用途 |
| --- | --- |
| `-Architecture` | 默认值为 `x64`，与本版便携包一致。 |
| `-OutputDirectory` | 指定构建产物的输出目录。 |
| `-DependencyCache` | 指定下载依赖的缓存目录，可在多次构建之间复用。 |

### 构建后验证

完成默认 x64 构建后，在源码根目录执行以下命令。

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\component.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\disk-sampling.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\smoke.ps1 -AppDirectory .\build\app
```

`component.ps1` 检查硬件传感器组件的读数选择逻辑。`disk-sampling.ps1` 需要至少一块提供 Windows 性能计数器的物理磁盘，用于验证读写采集以及计数器失效后的自动恢复。`smoke.ps1` 使用临时配置验证启动、顶部工作区切换、系统菜单、预设和自定义方案的恢复。界面测试需要可用的 Windows 桌面和 WebView2 运行时。

## 故障排查

| 现象 | 检查项 |
| --- | --- |
| 启动时提示无法加载完整仪表盘 | 确认已安装 WebView2 运行时，并检查 `SideMeter.exe` 旁是否保留了完整的 `ui\` 目录、`Microsoft.Web.WebView2.Core.dll` 和 `WebView2Loader.dll`。缺失时重新完整解压便携包。 |
| 重启后找不到原有方案 | 查看「设置存储」中的当前目录，与备份或原安装记录比对。恢复方案时需同时恢复 `WebView\`。 |
| 温度或风扇转速缺失 | 查看「硬件传感器」中的采集状态及驱动安装提示。已开始采集但个别项目仍为空时，请核对硬件和驱动是否提供对应读数。 |

提交问题时请附 SideMeter 版本、Windows 版本、复现步骤和实际结果。反馈资源占用时，请补充当前布局、是否启用硬件传感器、运行时长，以及任务管理器中 SideMeter 进程组的 CPU 和内存读数。[提交问题](https://github.com/vin-xu/SideMeter/issues)

## 许可证

SideMeter 项目代码采用 MIT 许可证。第三方组件的版本、许可文本及对应源码位置列于随包说明。[LICENSE](LICENSE) · [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)
