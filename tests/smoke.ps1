[CmdletBinding()]
param([string]$AppDirectory, [string]$PreviewFile, [string]$PortraitPreviewFile, [string]$PreviousX64Portable, [string]$Portrait4KPreviewFile, [string]$LightPreviewFile)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
if (!$AppDirectory) { $AppDirectory = Join-Path $root 'build\app' }
$app = (Resolve-Path -LiteralPath $AppDirectory).Path
if ($PreviewFile) { $PreviewFile = [IO.Path]::GetFullPath($PreviewFile) }
$work = Join-Path ([IO.Path]::GetTempPath()) ('neon-test-' + [guid]::NewGuid().ToString('N'))
$profile = [IO.Directory]::CreateDirectory((Join-Path $work 'profile')).FullName
. (Join-Path $PSScriptRoot 'process.ps1')
try {
    $exe = Join-Path $app 'SideMeter.exe'
    $probe = Join-Path $work 'probe.json'
    Invoke-TestProcess $exe @('--probe', $probe)
    $data = Get-Content -LiteralPath $probe -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($data.stamp -le 0 -or $data.ramTotal -le 0 -or $data.cores.Count -lt 1) { throw 'Incomplete hardware probe.' }
    Write-Host 'Hardware probe passed.'
    $hostDir = Join-Path $work 'app'
    Copy-Item -LiteralPath $app -Destination $hostDir -Recurse
    $hostExe = Join-Path $hostDir 'UiSmoke.exe'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    $storageTest=Join-Path $work 'StorageTests.exe'
    & $compiler /nologo /codepage:65001 "/out:$storageTest" (Join-Path $root 'src\SettingsStorage.cs') (Join-Path $PSScriptRoot 'Storage.cs')
    if ($LASTEXITCODE) { throw 'Cannot compile storage tests.' }
    Invoke-TestProcess $storageTest @((Join-Path $work 'storage-tests'))
    $arch = if ([Reflection.AssemblyName]::GetAssemblyName($exe).ProcessorArchitecture -eq 'X86') { 'x86' } else { 'x64' }
    & $compiler /nologo /codepage:65001 /target:exe "/platform:$arch" "/win32manifest:$root\src\app.manifest" "/out:$hostExe" "/reference:$hostDir\Microsoft.Web.WebView2.Core.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'UiSmoke.cs')
    if ($LASTEXITCODE) { throw 'Cannot compile UI smoke host.' }
    $copy = Join-Path $hostDir 'SideMeter.exe'
    $duplicateProfile=Join-Path $work 'duplicate'
    $running=[Threading.Mutex]::new($false,'Local\SideMeter')
    $ownsMutex=$false
    try {
        try { $ownsMutex=$running.WaitOne(0) } catch [Threading.AbandonedMutexException] { $ownsMutex=$true }
        Invoke-TestProcess $hostExe @($copy,$duplicateProfile,'duplicate-launch') 10
        if(Test-Path -LiteralPath $duplicateProfile){throw 'A duplicate launch created a profile.'}
        Write-Host 'Duplicate launch exited before opening a profile.'
    } finally {
        if($ownsMutex){$running.ReleaseMutex()}
        $running.Dispose()
    }
    $activation=Join-Path $hostDir 'Activation.exe'
    & $compiler /nologo /codepage:65001 /target:exe "/out:$activation" /reference:System.Web.Extensions.dll (Join-Path $root 'src\SensorPlatform.cs') (Join-Path $root 'src\SensorConnection.cs') (Join-Path $PSScriptRoot 'Activation.cs')
    if($LASTEXITCODE){throw 'Cannot compile activation test.'}
    Invoke-TestProcess $activation @()
    $windowProfile=[IO.Directory]::CreateDirectory((Join-Path $work 'window-profile')).FullName
    [IO.File]::WriteAllText((Join-Path $windowProfile 'settings.json'),'{"Mode":"pro","Reserve":false}')
    Invoke-TestProcess $hostExe @($copy,$windowProfile,'workarea')
    Invoke-TestProcess $hostExe @($copy,$windowProfile,'window-restart')
    $languageProfile=[IO.Directory]::CreateDirectory((Join-Path $work 'language-profile')).FullName
    Invoke-TestProcess $hostExe @($copy,$languageProfile,'languages')
    Invoke-TestProcess $hostExe @($copy,$languageProfile,'language-restart')
    if($PreviousX64Portable) {
        if($arch -ne 'x64'){throw 'The previous-release profile test requires the x64 build.'}
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $previous=Join-Path $work 'previous'
        [IO.Compression.ZipFile]::ExtractToDirectory((Resolve-Path -LiteralPath $PreviousX64Portable).Path,$previous)
        $upgradeRoot=Join-Path $work 'upgrade'
        $userProfile=[IO.Directory]::CreateDirectory((Join-Path $upgradeRoot 'roaming\SideMeter')).FullName
        [IO.File]::WriteAllText((Join-Path $userProfile 'settings.json'),'{"Mode":"pro","Reserve":false,"Lightweight":false}')
        $previousApp=@(Get-ChildItem -LiteralPath $previous -Recurse -File -Filter 'SideMeter.exe')
        if($previousApp.Count -ne 1){throw 'Expected a previous SideMeter x64 portable ZIP.'}
        $previousHost=Join-Path $previousApp[0].DirectoryName 'UiSmoke.exe'
        Copy-Item -LiteralPath $hostExe -Destination $previousHost
        Invoke-TestProcess $previousHost @($previousApp[0].FullName,$userProfile,'previous-save')
        Invoke-TestProcess $hostExe @($copy,$upgradeRoot,'upgrade')
    }
    Invoke-TestProcess $hostExe @($copy,$profile,'startup')
    [IO.File]::WriteAllText((Join-Path $profile 'settings.json'), '{"Mode":"pro","Reserve":false,"Lightweight":true,"NativeScale":85}')
    Invoke-TestProcess $hostExe @($copy,$profile,'create')
    Write-Host 'Presets, system menu, disk details, profile creation, undo and exit passed.'
    $args2 = @($copy,$profile,'restore')
    foreach($preview in @($PreviewFile,$PortraitPreviewFile,$Portrait4KPreviewFile,$LightPreviewFile)){
        if($preview){ $args2 += [IO.Path]::GetFullPath($preview) } else { $args2 += '' }
    }
    Invoke-TestProcess $hostExe $args2
    Write-Host 'Fresh install, profile restart and dashboard recovery passed.'
} finally { Remove-TestDirectory $work }
