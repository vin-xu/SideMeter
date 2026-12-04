[CmdletBinding()]
param([string]$Directory)
$ErrorActionPreference='Stop'
if(!$Directory){$Directory=Join-Path (Split-Path $PSScriptRoot) 'build\app\HardwareSensors'}
$exe=(Resolve-Path (Join-Path $Directory 'SideMeterSensors.exe')).Path
$assembly=[Reflection.Assembly]::LoadFrom($exe)
$type=$assembly.GetType('Collector',$true)
$flags=[Reflection.BindingFlags]'NonPublic,Static'
$consider=$type.GetMethod('Consider',$flags)
$readings=[Activator]::CreateInstance($type.GetNestedType('Readings','NonPublic'),$true)
$values=$readings.GetType().GetField('Values').GetValue($readings)
$enum=$consider.GetParameters()[2].ParameterType
function Offer([bool]$Cpu,[string]$TypeName,[string]$Name,[double]$Value){
    $consider.Invoke($null,@($readings,$Cpu,[Enum]::Parse($enum,$TypeName),$Name,$Value,'Sample'))
}
Offer $true 'Power' 'CPU Package' 43.5
Offer $true 'Temperature' 'Core (Tctl/Tdie)' 55
Offer $true 'Voltage' 'Core VID' 1.38
Offer $false 'Fan' 'Fan #1' 1200
if($values.ContainsKey('cpuVoltage') -or $values.ContainsKey('cpuFan')){throw 'Incorrect sensor mapping'}
Offer $false 'Voltage' 'Vcore' 1.13
Offer $true 'Voltage' 'Core (SVI2 TFN)' 1.16
Offer $false 'Fan' 'CPU_FAN' 0
if($values['cpuFan'] -ne 0 -or $values['cpuVoltage'] -ne 1.16 -or $values['cpuTemp'] -ne 55 -or $values['cpuPower'] -ne 43.5){throw 'Mapping failed'}
Offer $false 'Fan' 'CPU Fan 1' 940
if($values.ContainsKey('cpuFan')){throw 'Ambiguous fan mapping'}
Write-Host 'Four sensor mappings, provenance, VID exclusion, stopped and ambiguous fans passed.'
$name='SideMeterSensors-'+[guid]::NewGuid().ToString('N')
$pipe=[IO.Pipes.NamedPipeServerStream]::new($name,[IO.Pipes.PipeDirection]::In,1,[IO.Pipes.PipeTransmissionMode]::Byte,[IO.Pipes.PipeOptions]::Asynchronous)
$p=$null
try {
    $connected=$pipe.WaitForConnectionAsync()
    $start=[Diagnostics.ProcessStartInfo]::new($exe,$name)
    $start.UseShellExecute=$false
    $start.CreateNoWindow=$true
    $p=[Diagnostics.Process]::Start($start)
    if(!$connected.Wait(10000)){throw 'Collector did not connect'}
    $read=[IO.BinaryReader]::new($pipe)
    $size=$read.ReadInt32()
    if($size -le 0 -or $size -gt 8192){throw 'Invalid sample size'}
    $frame=[Text.Encoding]::UTF8.GetString($read.ReadBytes($size)) | ConvertFrom-Json
    if($frame.error -and $frame.error -notmatch 'PawnIO'){throw $frame.error}
    if($frame.error){Write-Host 'Driver unavailable: collector reported the condition via the real pipe.'}
    else{Write-Host 'Live hardware frame:' ($frame | ConvertTo-Json -Compress)}
} finally {
    $pipe.Dispose()
    if($p){try{if(!$p.WaitForExit(6000)){throw 'Collector did not exit after disconnect'}} finally {$p.Dispose()}}
}
