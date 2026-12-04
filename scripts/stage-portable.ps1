[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$AppDirectory,
    [Parameter(Mandatory=$true)][string]$Destination
)
$ErrorActionPreference = 'Stop'
$app = (Get-Item -LiteralPath $AppDirectory).FullName.TrimEnd('\')
$target = $PSCmdlet.GetUnresolvedProviderPathFromPSPath($Destination).TrimEnd('\')
if (($target + '\').StartsWith($app + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Stage the portable package outside the build output.'
}
if (Test-Path -LiteralPath $target) { throw "The staging destination already exists: $target" }

$names = @(
    'SideMeter.exe', 'NeonMetrics.dll', 'Microsoft.Web.WebView2.Core.dll', 'WebView2Loader.dll',
    'ui', 'HardwareSensors', 'licenses', 'LICENSE', 'THIRD-PARTY-NOTICES.md'
)
$items = @($names | ForEach-Object { Get-Item -LiteralPath (Join-Path $app $_) })
$items += Get-Item -LiteralPath (Join-Path $PSScriptRoot '..\packaging\README.txt')
$parent = [IO.Directory]::CreateDirectory((Split-Path -Parent $target)).FullName
$stageName = '.sidemeter-stage-' + [Guid]::NewGuid().ToString('N')
$stage = [IO.Directory]::CreateDirectory((Join-Path $parent $stageName)).FullName
try {
    foreach ($item in $items) {
        Copy-Item -LiteralPath $item.FullName -Destination $stage -Recurse
    }
    [IO.Directory]::Move($stage, $target)
} finally {
    if ([IO.Directory]::Exists($stage)) {
        $resolved = (Resolve-Path -LiteralPath $stage).Path
        if ((Split-Path $resolved -Parent) -ieq $parent -and (Split-Path $resolved -Leaf) -ceq $stageName) {
            Remove-Item -LiteralPath $resolved -Recurse -Force
        }
    }
}
