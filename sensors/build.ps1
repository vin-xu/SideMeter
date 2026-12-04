[CmdletBinding()]
param([string]$OutputDirectory,[string]$DependencyCache)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if(!$DependencyCache){$DependencyCache=Join-Path $root '.deps'}
if(!$OutputDirectory){$OutputDirectory=Join-Path $root 'build\component\HardwareSensors'}
. (Join-Path $root 'scripts\dependencies.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem
$bin=Get-VerifiedArchive 'LHM-0.9.6.zip' 'https://github.com/LibreHardwareMonitor/LibreHardwareMonitor/releases/download/v0.9.6/LibreHardwareMonitor.zip' '086D9F1B5A99E643EDC2CFAAAC16051685B551E4C5AC0B32A57C58C0E529C001' $DependencyCache
$source=Get-VerifiedArchive 'LHM-0.9.6-source.zip' 'https://codeload.github.com/LibreHardwareMonitor/LibreHardwareMonitor/zip/refs/tags/v0.9.6' '28100B87FCD7A9A213C58FABE1174E4F3064975B5AB11799224766993CA1FBFC' $DependencyCache
$moduleSource=Get-VerifiedArchive 'PawnIO.Modules-0.2.2-source.zip' 'https://codeload.github.com/namazso/PawnIO.Modules/zip/e12a858d952461ee2e919897cacbff7f905fe370' 'BF64A7DD05F5D634FE2B38ADE90E82D7E4FC4BB97958CDC2275806F215D31CF7' $DependencyCache
$driver=Get-VerifiedArchive 'PawnIO-2.2.0-setup.exe' 'https://github.com/namazso/PawnIO.Setup/releases/download/2.2.0/PawnIO_setup.exe' '1F519A22E47187F70A1379A48CA604981C4FCF694F4E65B734AAA74A9FBA3032' $DependencyCache
$out=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
$license=[IO.Directory]::CreateDirectory((Join-Path $out 'licenses')).FullName
Copy-Item -LiteralPath $driver -Destination (Join-Path $out 'PawnIO_setup.exe') -Force
$zip=[IO.Compression.ZipFile]::OpenRead($bin)
try {
    foreach($entry in $zip.Entries){
        if($entry.FullName -like '*/*'){continue}
        if($entry.Name -eq 'LibreHardwareMonitor.exe.config'){
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $out 'SideMeterSensors.exe.config'),$true)
        } elseif ($entry.Name -like '*.dll' -and $entry.Name -notin 'Aga.Controls.dll','OxyPlot.dll','OxyPlot.WindowsForms.dll','Microsoft.Win32.TaskScheduler.dll') {
            [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $out $entry.Name),$true)
        }
    }
} finally { $zip.Dispose() }
$zip=[IO.Compression.ZipFile]::OpenRead($source)
try {
    foreach($name in 'LICENSE','THIRD-PARTY-NOTICES.txt','LibreHardwareMonitorLib/Resources/PawnIo/COPYING'){
        $entry=$zip.GetEntry("LibreHardwareMonitor-0.9.6/$name")
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry,(Join-Path $license $entry.Name),$true)
    }
} finally {$zip.Dispose()}
Copy-Item -LiteralPath $source -Destination (Join-Path $license 'LibreHardwareMonitor-0.9.6-source.zip') -Force
Copy-Item -LiteralPath $moduleSource -Destination $license -Force
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $compiler /nologo /platform:x64 /target:winexe /optimize+ /codepage:65001 "/out:$out\SideMeterSensors.exe" "/reference:$out\LibreHardwareMonitorLib.dll" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'Collector.cs')
if($LASTEXITCODE){throw 'Sensor collector compilation failed.'}
Get-Item -LiteralPath (Join-Path $out 'SideMeterSensors.exe')
