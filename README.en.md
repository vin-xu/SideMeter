# SideMeter

[简体中文](README.md) · **English**

SideMeter is a real-time hardware monitor for your second screen on Windows. View CPU and GPU usage, memory use, disk activity, and network speeds in a resizable window, or dock the bar at the top of the screen so maximized windows fit below it. The portable app includes an English interface.

[Download the v1.0.3 portable build and source code](https://github.com/vin-xu/SideMeter/releases/tag/v1.0.3) · [Watch demo](#product-demo-51-seconds) · [Requirements](#requirements) · [Build from source](#build-from-source)

![SideMeter runs above File Explorer on the right-hand portrait monitor. An inset at the upper left shows CPU, GPU, and memory readings in detail.](docs/en/dual-monitor-desk.webp)

<details open>
<summary><h2>Use case · Monitoring hardware during a full-screen game</h2></summary>

With a game open full screen on the main display, you can still see hardware readings at the top of the second display and keep a guide or notes underneath.

![Phantom Blade Zero on the main display, with the monitor bar and a game guide on the second display.](docs/en/phantom-blade-zero.webp)

</details>

## Product demo (51 seconds)

https://github.com/user-attachments/assets/0f2611d9-ae0a-48bd-a9dd-4eece19f9339

## Monitor bar

During a video export, you can compare the load on individual CPU logical processors with GPU engine usage and video memory use. When copying files to a network drive, you can watch the local disk read speed alongside the network upload speed.

![The Pro layout in the dark theme, with sample readings for CPU, GPU, memory, disk, and network.](docs/en/live-monitor.webp)

*Pro layout, dark theme. The screenshot uses sample readings.*

<details>
<summary>View the same layout in the light theme</summary>

![The Pro layout in the light theme, showing the same five modules and sample readings.](docs/en/professional-light.webp)

Select **System menu → Theme → Light**. Switching themes keeps your layout, selected metrics, and module order.

</details>

## Requirements

| Component | SideMeter 1.0.3 requirement |
| --- | --- |
| Operating system | Windows 10 version 1809 or later, or Windows 11 |
| Architecture | x64 |
| Main application | .NET Framework 4.6.2 or later |
| Interface | Microsoft Edge WebView2 Runtime |
| Optional hardware sensors | .NET Framework 4.7.2 or later. Installing the PawnIO driver requires administrator approval. |

## Download and run

English and Chinese users download the same Windows x64 portable package.

| File | Contents |
| --- | --- |
| `SideMeter-1.0.3-win-x64.zip` | The portable app, including the executable, interface files, and hardware sensor components |
| `SideMeter-1.0.3-source.zip` | Source code, build scripts, and tests for this version |

1. Open the [releases page](https://github.com/vin-xu/SideMeter/releases/tag/v1.0.3). Under **Assets** for v1.0.3, download `SideMeter-1.0.3-win-x64.zip`.
2. Extract the entire ZIP to the folder where you want to keep SideMeter.
3. Run `SideMeter.exe`.
4. To switch the interface to English, click the gear icon on the monitor bar to open the system menu (**系统菜单**), then select **语言 / Language → English**.

When upgrading, choose **System menu → Exit SideMeter** in the running copy. If you store settings beside the app, extract in place and keep the `Data` folder, or copy that folder beside the new executable. Settings in the user directory carry over automatically. The **Float over windows** setting from v1.0.2 opens as **Independent window**. Fresh installations start with **Reserve space at the top**.

## Display and monitoring settings

| Where to go | What you can change |
| --- | --- |
| System menu → Display | Let SideMeter select a secondary display, or pick one from the list by its primary/secondary label and resolution. |
| System menu → Window | **Independent window** can be moved between monitors and resized. Cards wrap to fit the width, and the page scrolls vertically. The window restores its size and position on launch. **Reserve space at the top** keeps the bar above maximized windows. |
| System menu → Monitored disk | SideMeter selects the system disk by default. You can choose another disk to monitor. If Windows temporarily loses the read/write counters, SideMeter keeps the disk name visible and retries automatically. |
| System menu → Theme or Language | Switch between light and dark themes, or change the interface language. |
| Monitor bar → Customize | Use **Layout**, **Metrics**, and **Appearance** to adjust the current layout. |
| Monitor bar → My profiles | Enter a name and choose **Save as new profile**. You can switch between saved profiles, rename them, or delete several at once. |

The four presets are **Basic**, **Standard**, **Pro**, and **All**. Available metrics include CPU load, GPU engine usage, video memory, system memory, disk reads and writes, and network traffic. GPU engine and sensor readings depend on the data your hardware and drivers provide.

[![Window settings with Independent window selected beside Reserve space at the top.](docs/en/live-window.webp)](docs/en/live-window.webp)

*Choose Independent window under System menu → Window. Drag the title bar to move between monitors and drag a border to resize.*

### Optional hardware sensors

Hardware sensor monitoring is off by default. To read supported CPU temperatures, fan speeds, voltages, or power consumption, choose **System menu → Hardware sensors → Enable hardware sensors**.

If PawnIO is missing, choose **Install and start monitoring** and approve the Windows prompt. If the installer requests a restart, restart Windows and enable monitoring again. **Stop monitoring** ends the sensor collection process. Windows manages the installed PawnIO driver separately.

## Settings storage, backup, and restore

Open **System menu → Settings storage** to see the full path to the active data folder. A storage mode change takes effect the next time SideMeter starts. Each folder has its own settings and profiles. To use the previous settings again, switch back to their folder.

[![Settings storage with Automatic selected. Program folder, User folder, and the current data folder are also visible.](docs/en/live-storage.webp)](docs/en/live-storage.webp)

*In Settings storage, Current folder shows the data folder used by the running app.*

| Storage mode | Where settings go |
| --- | --- |
| Automatic | On first run, SideMeter prefers the `Data\` folder next to the executable. If both locations contain data, it prefers the program folder. If only the user folder contains data, it uses that folder. Starting from a temporary folder or a read-only program folder also uses the user folder. |
| Program folder | Uses `Data\` next to `SideMeter.exe`. To select this mode manually, run the app from a writable folder outside the temporary directory. |
| User folder | Stores settings and custom profiles in `%APPDATA%\SideMeter`. Check **Current folder** to see which location is active. |

- **Back up.** Note the active data folder in the app, then quit. Copy `settings.json` and the entire `WebView\` folder. The file stores application settings. The folder contains interface data and custom profiles.
- **Restore.** Check the storage mode and target folder, then quit. Put the backed-up file and folder back in that location and start SideMeter.
- **Reset.** Quit SideMeter and move `settings.json` and `WebView\` from the active folder to a backup location. To create defaults in a specific folder, first choose **Program folder** or **User folder** explicitly. Automatic mode can select another folder that already contains settings.
- **Extract a fresh copy.** In **Program folder** mode, extracting the portable ZIP to a new folder starts with defaults. In **User folder** mode, the new copy reads the existing user settings.

SideMeter normally records the storage mode in `SideMeter.storage` beside the executable. When the app runs from a temporary or read-only folder, it records the choice for that program path under `%APPDATA%\SideMeter\Locations\`.

## Build from source

On 64-bit Windows, install Visual Studio 2022 Build Tools with the **Desktop development with C++** workload, the MSVC x64/x86 tools, and a Windows SDK. Run this command from the source folder that contains `build.ps1`.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\build.ps1 -Architecture x64
```

The default output folder is `build\app\`. Run `build\app\SideMeter.exe` from there. To deploy the build, copy the whole output folder. The build script downloads missing dependencies, verifies their SHA-256 checksums, and caches them in `.deps\` under the source root by default.

| Build option | Purpose |
| --- | --- |
| `-Architecture` | Defaults to `x64`, the architecture used by the portable release. |
| `-OutputDirectory` | Selects the build output folder. |
| `-DependencyCache` | Selects the download cache to reuse across builds. |

### Verify the build

After a default x64 build, run these commands from the source root.

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\component.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\disk-sampling.ps1
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File .\tests\smoke.ps1 -AppDirectory .\build\app
```

`component.ps1` checks how the sensor component selects readings. `disk-sampling.ps1` needs at least one physical disk with Windows performance counters. It verifies read/write sampling and recovery when counters become unavailable. `smoke.ps1` uses a temporary profile to test startup, the independent window and reserved top bar, the system menu, presets, and profile recovery. The interface tests require a Windows desktop session and the WebView2 Runtime.

## Troubleshooting

| Symptom | What to check |
| --- | --- |
| The full dashboard fails to load at startup | Confirm that the WebView2 Runtime is installed. Check that the complete `ui\` folder, `Microsoft.Web.WebView2.Core.dll`, and `WebView2Loader.dll` are beside `SideMeter.exe`. If files are missing, extract the entire portable ZIP again. |
| Saved profiles are missing after a restart | In **Settings storage**, compare **Current folder** with the location used for the backup or previous installation. Restore the `WebView\` folder along with `settings.json`. |
| A temperature or fan speed is missing | In **Hardware sensors**, check the monitoring status and any driver installation prompts. If monitoring is active, check whether your hardware and driver expose that reading. |

When reporting a problem, include the SideMeter version, Windows version, steps to reproduce, and what happened. For a resource usage report, also include the current layout, whether hardware sensors are enabled, how long the app has been running, and the CPU and memory usage of the SideMeter process group in Task Manager. [Report an issue](https://github.com/vin-xu/SideMeter/issues)

## License

SideMeter's code is licensed under the MIT License. The third-party notices list component versions, license texts, and where to find the corresponding source code. [MIT License](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md)
