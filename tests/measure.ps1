[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$AppDirectory,
      [ValidateRange(1,300)][int]$Seconds=40, [string]$ResultFile)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'process.ps1')
$work = Join-Path ([IO.Path]::GetTempPath()) ('neon-measure-' + [guid]::NewGuid().ToString('N'))
$profile = [IO.Directory]::CreateDirectory((Join-Path $work 'profile')).FullName
try {
    $app = Join-Path $work 'app'
    Copy-Item -LiteralPath (Resolve-Path $AppDirectory).Path -Destination $app -Recurse
    $exe = Join-Path $app 'SideMeter.exe'
    $platform = [Reflection.AssemblyName]::GetAssemblyName($exe).ProcessorArchitecture
    $target = if ($platform -eq 'X86') { 'x86' } elseif ($platform -eq 'Amd64') { 'x64' } else { 'anycpu' }
    $hostExe = Join-Path $app 'Measure.exe'
    $compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
    $manifest = Join-Path (Split-Path $PSScriptRoot) 'src\app.manifest'
    & $compiler /nologo /optimize+ /codepage:65001 /target:exe "/win32manifest:$manifest" "/platform:$target" "/out:$hostExe" "/reference:$app\Microsoft.Web.WebView2.Core.dll" /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'Measure.cs')
    if ($LASTEXITCODE) { throw 'Cannot compile measurement host.' }
    $settings='{"Mode":"pro","Reserve":false}'
    $results = foreach ($i in 1..3) {
        [IO.File]::WriteAllText((Join-Path $profile 'settings.json'), $settings)
        $path = Join-Path $work "run-$i.json"
        $duration = if ($i -eq 3) { $Seconds } else { 0 }
        Invoke-TestProcess $hostExe @($exe,$profile,"$duration",$path) -TimeoutSeconds ($Seconds+90)
        $sample = Get-Content -LiteralPath $path -Raw | ConvertFrom-Json
        if ($sample.browserPid) {
            # Let this profile's browser finish shutting down before starting the next host.
            $browser = Get-Process -Id $sample.browserPid -ErrorAction SilentlyContinue
            if ($browser) {
                try { if (!$browser.WaitForExit(30000)) { throw 'Private benchmark browser did not exit.' } }
                finally { $browser.Dispose() }
            }
            $sample.PSObject.Properties.Remove('browserPid')
        }
        $sample
    }
    $report = [ordered]@{mode='web';version=(Get-Item $exe).VersionInfo.FileVersion;arch="$platform";runs=@($results)}
    $json = ConvertTo-Json $report -Depth 5
    if ($ResultFile) { [IO.File]::WriteAllText([IO.Path]::GetFullPath($ResultFile),$json) }
    $json
} finally {
    Remove-TestDirectory $work
}
