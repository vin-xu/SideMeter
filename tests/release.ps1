[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$ReleaseDirectory,
      [string]$DependencyCache,[string]$PreviewFile,[string]$PreviousX64Portable)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
. (Join-Path $PSScriptRoot 'process.ps1')
Add-Type -AssemblyName System.IO.Compression.FileSystem
if (!('BuildFingerprint' -as [type])) { Add-Type -Path (Join-Path $PSScriptRoot 'BuildFingerprint.cs') }
$release=(Resolve-Path -LiteralPath $ReleaseDirectory).Path
if (!$DependencyCache) { $DependencyCache=Join-Path $root '.deps' }
$DependencyCache=[IO.Path]::GetFullPath($DependencyCache)
$packages=@(Get-ChildItem -LiteralPath $release -File -Filter 'SideMeter-*-win-x64.zip')
if ($packages.Count -ne 1 -or $packages[0].Name -notmatch '^(SideMeter-(\d+\.\d+\.\d+))-win-x64\.zip$') {
    throw 'Expected one versioned Windows x64 portable ZIP.'
}
$stem=$Matches[1]
$version=$Matches[2]
$assets=@("$stem-source.zip","$stem-win-x64.zip")
$lines=@(Get-Content -LiteralPath (Join-Path $release 'SHA256SUMS.txt') | Where-Object { $_.Trim() })
if ($lines.Count -ne 2) { throw 'Expected two SHA-256 entries.' }
foreach ($asset in $assets) {
    $hash=(Get-FileHash -LiteralPath (Join-Path $release $asset)).Hash.ToLowerInvariant()
    if ($lines -notcontains ($hash+'  '+$asset)) { throw "Checksum mismatch: $asset" }
}

function Payload([string]$directory) {
    $map=@{}
    foreach ($file in Get-ChildItem -LiteralPath $directory -Force -Recurse -File) {
        $name=$file.FullName.Substring($directory.Length+1)
        $map[$name]=$file.FullName
    }
    return $map
}
$work=[IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('neon-test-'+[guid]::NewGuid().ToString('N')))).FullName
try {
    foreach ($asset in $assets) {
        [IO.Compression.ZipFile]::ExtractToDirectory((Join-Path $release $asset),$work)
    }
    $source=Join-Path $work $stem
    $app=Join-Path $work "$stem-win-x64"
    $included=Payload $source
    foreach ($name in $included.Keys) {
        if ($name -match '(^|[\\/])(\.git|\.deps|build|dist|Data|WebView)([\\/]|$)|\.(exe|dll|zip|pdb|user|mp4|mov|webm)$') {
            throw "Unexpected source entry: $name"
        }
        if ((Get-FileHash -LiteralPath $included[$name]).Hash -ne (Get-FileHash -LiteralPath (Join-Path $root $name)).Hash) {
            throw "Source differs from checkout: $name"
        }
    }
    if ((Test-Path -LiteralPath (Join-Path $root '.git')) -and (Get-Command git -ErrorAction SilentlyContinue)) {
        $tracked=@(& git -C $root -c core.quotepath=false ls-files)
        if ($LASTEXITCODE -or (Compare-Object $tracked @($included.Keys | ForEach-Object { $_.Replace('\','/') }))) {
            throw 'Source archive differs from tracked files.'
        }
    }
    $built=Join-Path $work 'rebuilt'
    & (Join-Path $source 'build.ps1') -Architecture x64 -OutputDirectory $built -DependencyCache $DependencyCache | Out-Host
    $staged=Join-Path $work 'portable'
    & (Join-Path $source 'scripts\stage-portable.ps1') -AppDirectory $built -Destination $staged
    $expected=Payload $staged
    $actual=Payload $app
    if (Compare-Object @($expected.Keys) @($actual.Keys)) { throw 'Portable file list differs from rebuilt output.' }
    if (@($actual.Keys -match '\.(mp4|mov|webm)$').Count) { throw 'Unexpected video in the portable ZIP.' }
    foreach ($name in 'SideMeter.exe','HardwareSensors\SideMeterSensors.exe') {
        if ((Get-Item -LiteralPath (Join-Path $app $name)).VersionInfo.FileVersion -ne "$version.0") {
            throw "Incorrect file version for $name"
        }
    }
    foreach ($name in $expected.Keys) {
        if ($name -in 'SideMeter.exe','NeonMetrics.dll','HardwareSensors\SideMeterSensors.exe') {
            $left=[BuildFingerprint]::Compute($expected[$name])
            $right=[BuildFingerprint]::Compute($actual[$name])
        } else {
            $left=(Get-FileHash -LiteralPath $expected[$name]).Hash
            $right=(Get-FileHash -LiteralPath $actual[$name]).Hash
        }
        if ($left -ne $right) { throw "Rebuilt file differs: $name" }
    }
    # The component test loads the worker into its AppDomain. Release its file locks before cleanup.
    $powershell=Join-Path $PSHOME 'powershell.exe'
    Invoke-TestProcess $powershell @('-NoProfile','-ExecutionPolicy','RemoteSigned','-File',(Join-Path $source 'tests\component.ps1'),'-Directory',(Join-Path $app 'HardwareSensors'))
    & (Join-Path $source 'tests\smoke.ps1') -AppDirectory $app -PreviewFile $PreviewFile -PreviousX64Portable $PreviousX64Portable
    Write-Host "Verified both ZIPs, the x64 rebuild, $($actual.Count) payload files and portable application tests."
} finally { Remove-TestDirectory $work }
