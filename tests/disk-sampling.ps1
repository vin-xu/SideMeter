[CmdletBinding()]
param([string]$AppDirectory = (Join-Path (Split-Path $PSScriptRoot) 'build\app'))
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath (Join-Path $AppDirectory 'SideMeter.exe')).Path
$assembly=[Reflection.Assembly]::LoadFrom($exe)
$type=$assembly.GetType('Neon.Telemetry',$true)
$sampler=[Activator]::CreateInstance($type,[object[]]@(''))

function Wait-DiskRates($Disk,[bool]$RequireTemperature=$false) {
    $watch=[Diagnostics.Stopwatch]::StartNew()
    do {
        $sample=$sampler.Read()
        if($sample['chosenDisk'] -eq $Disk.Key -and $sample['disk'] -eq $Disk.Name -and
            $sample.ContainsKey('diskRead') -and $sample.ContainsKey('diskWrite') -and
            (!$RequireTemperature -or $sample.ContainsKey('diskTemp'))) { return $sample }
        Start-Sleep -Milliseconds 250
    } while($watch.Elapsed.TotalSeconds -lt 25)
    throw "Timed out waiting for readings for disk $($Disk.Number) (temperature required: $RequireTemperature)."
}

try {
    $null=$sampler.Read()
    $sampler.WaitForInventory(15000)
    $null=$sampler.Read()
    $available=@($sampler.Disks | Where-Object Instance | Select-Object -First 2)
    if(!$available.Count){throw 'This hardware test needs a disk with Windows performance counters.'}
    foreach($disk in $available) {
        $sampler.PreferredDisk=$disk.Key
        $first=$sampler.Read()
        if($first['disk'] -ne $disk.Name -or $first['diskNumber'] -ne $disk.Number) {throw 'Missing first-frame disk identity.'}
        $smart=New-Object 'System.Collections.Generic.Dictionary[string,object]'
        $disk.Smart($smart)
        $live=Wait-DiskRates $disk ($smart.ContainsKey('diskTemp'))
        Write-Host ("Disk {0} {1}, volumes {2}, temperature {3}, read/write counters present" -f $disk.Number,$live['disk'],$live['volumes'],$live['diskTemp'])
    }

    # Feed incomplete inventory only to this test sampler. Windows counters and the running app stay live.
    $found=$sampler.Disks.Clone()
    $disk=$found | Where-Object Key -EQ $sampler.PreferredDisk | Select-Object -First 1
    $index=[Array]::IndexOf($found,$disk)
    $clone=[object].GetMethod('MemberwiseClone',[Reflection.BindingFlags]'NonPublic,Instance')
    $apply=$type.GetMethod('ApplyDisks',[Reflection.BindingFlags]'NonPublic,Instance')
    $instance=$disk.GetType().GetField('Instance')
    $missing=$clone.Invoke($disk,$null)
    $instance.SetValue($missing,$null)
    $found[$index]=$missing
    $null=$apply.Invoke($sampler,(,$found))
    if($missing.Instance -ne $disk.Instance) {throw 'A transient lookup failure discarded a confirmed binding.'}

    # A disk with a different identity but the same disk number must not inherit that binding.
    $replacement=$clone.Invoke($disk,$null)
    $replacement.Key='SideMeter-test-replacement'
    $instance.SetValue($replacement,$null)
    $found=$found.Clone()
    $found[$index]=$replacement
    $null=$apply.Invoke($sampler,(,$found))
    if($null -ne $replacement.Instance){throw 'A replacement disk inherited the old performance instance.'}

    $lost=$clone.Invoke($disk,$null)
    $instance.SetValue($lost,$null)
    $found=$found.Clone()
    $found[$index]=$lost
    $null=$apply.Invoke($sampler,(,$found))
    $sample=$sampler.Read()
    if($sample['disk'] -ne $disk.Name -or $sample.ContainsKey('diskRead') -or $sample.ContainsKey('diskWrite')) {
        throw 'Missing counters must preserve the disk identity and leave rates unavailable.'
    }
    $elapsed=[Diagnostics.Stopwatch]::StartNew()
    $null=Wait-DiskRates $disk
    Write-Host ("Missing instance recovered after {0:N1} s without a restart, disk switch or device notification." -f $elapsed.Elapsed.TotalSeconds)

    $stale=$clone.Invoke($disk,$null)
    $stale.Instance='999999 SideMeterMissingCounter'
    $found=$sampler.Disks.Clone()
    $found[$index]=$stale
    $null=$apply.Invoke($sampler,(,$found))
    $sample=$sampler.Read()
    if($sample.ContainsKey('diskRead') -or $sample['disk'] -ne $disk.Name){throw 'Expected an unavailable counter with a valid disk identity.'}
    $elapsed.Restart()
    $null=Wait-DiskRates $disk
    Write-Host ("An obsolete performance instance was rebound after {0:N1} s." -f $elapsed.Elapsed.TotalSeconds)
} finally {
    $sampler.Dispose()
}
