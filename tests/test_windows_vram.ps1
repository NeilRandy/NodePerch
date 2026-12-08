# Synthetic Windows memory counters: no SSH, driver changes or GPU workload.
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
. (Join-Path $root 'src\Remote\collector_windows.ps1')
$script:checks=0;$script:queries=0;$script:lookups=0;$script:counterFailure=$false
function Assert-Vram($Condition,[string]$Message) { if (-not $Condition) { throw ('FAIL: '+$Message) }; $script:checks++ }
function Get-WindowsGpuMemoryCounters {
    $script:queries++
    if ($script:counterFailure) { throw 'Fixture unavailable counter provider' }
    return $script:counters
}
function Get-WindowsGpuAddress([string]$Luid) { $script:lookups++; return $script:adapterAddresses[$Luid] }
function Get-WindowsGpuProcessStarts([int[]]$ProcessIds) { return $script:starts }
function New-Counter([int]$ProcessId,[string]$Luid,$Bytes,[int]$Physical=0) {
    return @{Name=('pid_{0}_luid_{1}_phys_{2}' -f $ProcessId,$Luid,$Physical);DedicatedUsage=$Bytes;SharedUsage=999MB}
}
function New-Gpu([string]$Bus='00000000:0B:00.0') {
    return @{index=0;pci_bus=$Bus;jobs=@(
        @{pid=1001;start_ticks=101;memory=$null;name='fixture'},
        @{pid=1002;start_ticks=202;memory=73;name='reported'},
        @{pid=1003;start_ticks=303;memory=$null;name='zero'},
        @{pid=1004;start_ticks=404;memory=$null;name='reused'},
        @{pid=1005;start_ticks=$null;memory=$null;name='inaccessible'})}
}
$la='0x00000000_0x0000000a';$lb='0x00000000_0x0000000b'
$script:adapterAddresses=@{$la='11:0:0';$lb='12:0:0'}
$script:starts=@{1001=101;1002=202;1003=303;1004=999;1005=505}
$script:counters=@((New-Counter 1001 $la 64MB),(New-Counter 1001 $lb 128MB),(New-Counter 1002 $la 99MB),(New-Counter 1003 $la 0),(New-Counter 1004 $la 16MB),(New-Counter 1005 $la 32MB),(New-Counter 1001 $la 256MB 1))
$a=New-Gpu;$b=New-Gpu '00000000:0C:00.0';$state=@{}
Complete-WindowsGpuMemory @($b,$a) $state
Assert-Vram ($a.jobs[0].memory -eq 64 -and $b.jobs[0].memory -eq 128) 'Reversed GPU order and one PID on two GPUs use PCI location'
Assert-Vram ($a.jobs[0].memory_source -eq 'windows') 'Supplemented values identify Windows dedicated memory'
Assert-Vram ($a.jobs[1].memory -eq 73 -and -not $a.jobs[1].memory_source) 'NVIDIA-reported memory remains authoritative'
Assert-Vram ($a.jobs[2].memory -eq 0) 'Known zero stays zero, shared system memory is excluded'
Assert-Vram ($null -eq $a.jobs[3].memory) 'Reused PID cannot inherit another process memory'
Assert-Vram ($null -eq $a.jobs[4].memory) 'Unknown process identity stays unavailable'
Assert-Vram ($script:queries -eq 1 -and $script:lookups -eq 2) 'One counter query serves all GPUs and each LUID is resolved once'
Assert-Vram ($a.jobs.Count -eq 5) 'Fallback does not add unrelated system processes'
$a=New-Gpu;Complete-WindowsGpuMemory @($a) $state
Assert-Vram ($script:queries -eq 2 -and $script:lookups -eq 2) 'Fresh counters are read each sample while adapter addresses are cached'
$state.MappedAt=[DateTime]::UtcNow.AddSeconds(-31);Complete-WindowsGpuMemory @((New-Gpu)) $state
Assert-Vram ($script:lookups -eq 4) 'Adapter lookup cache is periodically refreshed'
$before=$script:queries
$known=@{pci_bus='00000000:0B:00.0';jobs=@(@{pid=1001;start_ticks=101;memory=7})}
Complete-WindowsGpuMemory @($known) @{}
Complete-WindowsGpuMemory @(@{pci_bus='00000000:0B:00.0';jobs=@(@{pid=1005;start_ticks=$null;memory=$null})}) @{}
Assert-Vram ($script:queries -eq $before) 'No query when memory is reported or no safe process identity exists'
$script:counterFailure=$true;$state=@{};$a=New-Gpu
Complete-WindowsGpuMemory @($a) $state
Assert-Vram ($null -eq $a.jobs[0].memory -and $state.NextReadAt -gt [DateTime]::UtcNow) 'Counter failure leaves memory unavailable and backs off'
$before=$script:queries;Complete-WindowsGpuMemory @($a) $state
Assert-Vram ($script:queries -eq $before) 'Unsupported or failed counters are not queried on every sample'
$script:counterFailure=$false;$state.NextReadAt=[DateTime]::UtcNow.AddSeconds(-1)
Complete-WindowsGpuMemory @($a) $state
Assert-Vram ($a.jobs[0].memory -eq 64 -and $null -eq $state.NextReadAt) 'Counter provider recovers automatically after cooldown'
$script:counters=@((New-Counter 1001 $la 64MB),(New-Counter 1001 $la 64MB))
$a=New-Gpu;Complete-WindowsGpuMemory @($a) @{}
Assert-Vram ($null -eq $a.jobs[0].memory) 'Duplicate records are never summed or silently selected'
$script:counters=@((New-Counter 1001 $la 64MB))
$a=New-Gpu;$b=New-Gpu
Complete-WindowsGpuMemory @($a,$b) @{}
Assert-Vram ($null -eq $a.jobs[0].memory -and $null -eq $b.jobs[0].memory) 'Ambiguous PCI identities stay unavailable'
foreach ($value in @(-1,[double]::NaN,[double]::PositiveInfinity,$null)) {
    $script:counters=@((New-Counter 1001 $la $value));$a=New-Gpu
    Complete-WindowsGpuMemory @($a) @{}
    Assert-Vram ($null -eq $a.jobs[0].memory) 'Invalid dedicated memory never becomes a displayed value'
}
$script:counters=@(@{Name='invalid';DedicatedUsage=64MB},(New-Counter 1001 $la 64MB 1))
$a=New-Gpu;Complete-WindowsGpuMemory @($a) @{}
Assert-Vram ($null -eq $a.jobs[0].memory) 'Malformed and unresolvable linked physical adapters do not mix into physical GPU zero'
$script:counters=@((New-Counter 1001 $la 64MB));$a=New-Gpu;$a.pci_bus='missing'
Complete-WindowsGpuMemory @($a) @{}
Assert-Vram ($null -eq $a.jobs[0].memory) 'Missing PCI identity is not guessed from enumeration order'
Write-Output ('PASS: '+$script:checks+' Windows process VRAM checks')
