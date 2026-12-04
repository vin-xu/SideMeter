[CmdletBinding()]
param(
    [string]$WebViewSdk,
    [string]$OutputDirectory,
    [string]$FrameViewSdk,
    [string]$DependencyCache,
    [ValidateSet('x64','x86')][string]$Architecture='x64'
)
$ErrorActionPreference = 'Stop'
if (!$DependencyCache) { $DependencyCache=Join-Path $PSScriptRoot '.deps' }
. (Join-Path $PSScriptRoot 'scripts\dependencies.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (!$OutputDirectory) {
    $OutputDirectory = if ($Architecture -eq 'x64') { Join-Path $PSScriptRoot 'build\app' } else { Join-Path $PSScriptRoot "build\app-$Architecture" }
}
$output = [IO.Path]::GetFullPath($OutputDirectory)
$product = 'SideMeter'
$core = 'Microsoft.Web.WebView2.Core.dll'
$loader = 'WebView2Loader.dll'
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
if (!(Test-Path -LiteralPath $vswhere)) { throw 'Install Visual Studio 2022 C++ desktop build tools and Windows SDK.' }
$vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Missing Visual C++ x64 build tools.' }
$devCmd = Join-Path $vs 'Common7\Tools\VsDevCmd.bat'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if ($WebViewSdk) { $WebViewSdk = (Resolve-Path -LiteralPath $WebViewSdk).Path }
if ($FrameViewSdk) { $FrameViewSdk = (Resolve-Path -LiteralPath $FrameViewSdk).Path }
$work = Join-Path ([IO.Path]::GetTempPath()) ('neon-build-' + [guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($work) | Out-Null
try {
    if (!$WebViewSdk) {
        $package = Get-WebViewPackage $DependencyCache
        $WebViewSdk = Join-Path $work 'sdk'
        [IO.Compression.ZipFile]::ExtractToDirectory($package, $WebViewSdk)
    }
    $assets = [IO.Directory]::CreateDirectory((Join-Path $output 'ui'))
    $notices = [IO.Directory]::CreateDirectory((Join-Path $output 'licenses'))
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'licenses') -File -Filter '*.txt' |
        Copy-Item -Destination $notices.FullName -Force
    Copy-Item -LiteralPath (Join-Path $WebViewSdk "lib\net462\$core"),(Join-Path $WebViewSdk "runtimes\win-$Architecture\native\$loader") -Destination $output -Force
    foreach ($name in 'LICENSE','NOTICE') {
        Copy-Item -LiteralPath (Join-Path $WebViewSdk "$name.txt") -Destination (Join-Path $notices.FullName "WebView2-$name.txt") -Force
    }
    Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'ui') -File | Copy-Item -Destination $assets.FullName -Force
    foreach ($name in 'neon.css','variations.css','icons.svg') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $assets.FullName -Force
    }
    & (Join-Path $PSScriptRoot 'scripts\build-locales.ps1') -Project $PSScriptRoot -UiOutput $assets.FullName
    $iconPath = Join-Path $PSScriptRoot 'assets\monitor.ico'
    & (Join-Path $PSScriptRoot 'native\build.cmd') $output $work $devCmd $Architecture $FrameViewSdk
    if ($LASTEXITCODE) { throw "Native compilation failed ($LASTEXITCODE)." }
    $sources = @(Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -Filter '*.cs' | ForEach-Object FullName)
    $binary = Join-Path $output ($product + '.exe')
    $flags = @("/resource:$PSScriptRoot\locales\catalog.json,SideMeter.Locales","/platform:$Architecture","/win32manifest:$PSScriptRoot\src\app.manifest")
    if ($FrameViewSdk) { $flags += '/define:FRAMEVIEW' }
    $framework=Get-FrameworkReferences $DependencyCache $work
    foreach ($name in 'mscorlib','System','System.Core','System.Management','System.Windows.Forms','System.Drawing','System.Web.Extensions') {
        $flags += "/reference:$framework\$name.dll"
    }
    & $compiler /noconfig /nostdlib+ /nologo /warnaserror+ /optimize+ /codepage:65001 /target:winexe @flags "/win32icon:$iconPath" "/out:$binary" "/reference:$output\$core" $sources
    if ($LASTEXITCODE) { throw "C# compilation failed ($LASTEXITCODE)." }
    if($Architecture -eq 'x64') {
        & (Join-Path $PSScriptRoot 'sensors\build.ps1') -OutputDirectory (Join-Path $output 'HardwareSensors') -DependencyCache $DependencyCache | Out-Null
    }
    foreach ($name in 'LICENSE','README.md','README.en.md','THIRD-PARTY-NOTICES.md') {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot $name) -Destination $output -Force
    }
    $docs = [IO.Directory]::CreateDirectory((Join-Path $output 'docs'))
    foreach ($name in @(
        'dual-monitor-desk.webp', 'phantom-blade-zero.webp', 'live-monitor.webp',
        'professional-light.webp', 'live-window.webp', 'live-storage.webp'
    )) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot ("docs\" + $name)) -Destination $docs.FullName -Force
    }
    # Remove documentation copied by earlier builds when reusing an output directory.
    foreach ($name in @(
        'guide.mp4', 'dashboard-preview.png', 'dashboard-pro.png', 'dashboard-light.png', 'dual-screen.png',
        'dual-monitor-desk.png', 'phantom-blade-zero-4k.png', 'live-monitor.png',
        'professional-light.png', 'live-window.png', 'live-storage.png'
    )) {
        [IO.File]::Delete((Join-Path $docs.FullName $name))
    }
    Get-Item -LiteralPath $binary
} finally {
    $target = (Resolve-Path -LiteralPath $work).Path
    if ($target -eq $work -and (Split-Path $target -Leaf) -match '^neon-build-[0-9a-f]{32}$') { Remove-Item -LiteralPath $target -Recurse -Force }
}
