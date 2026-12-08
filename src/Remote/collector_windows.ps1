# Hardware reads use PowerShell 5.1 and CIM; shared mode also updates its sampling cache.
function ConvertTo-ResourceNumber($Text) {
    $match = [regex]::Match([string]$Text, '^\s*(\d+(?:\.\d+)?)')
    if ($match.Success) { return [double]::Parse($match.Groups[1].Value, [Globalization.CultureInfo]::InvariantCulture) }
    return $null
}

function Get-WindowsCpuModel {
    try {
        $names=@(Get-CimInstance Win32_Processor -ErrorAction Stop | ForEach-Object { ([string]$_.Name -replace '\s+', ' ').Trim() } | Where-Object { $_ } | Select-Object -Unique)
        return ($names -join ' / ')
    } catch { return '' }
}

function Get-WindowsProcessSample {
    $result = @{}
    foreach ($process in Get-Process) {
        try {
            $start = $process.StartTime.ToUniversalTime().Ticks
            $key = '{0}:{1}' -f $process.Id,$start
            $result[$key] = @{pid=$process.Id; start_ticks=$start; name=$process.ProcessName; seconds=$process.TotalProcessorTime.TotalSeconds; rss_mib=$process.WorkingSet64/1MB}
        } catch { } finally { $process.Dispose() }
    }
    return $result
}

function Get-WindowsProcessRows($Previous, $Current, [double]$Elapsed) {
    foreach ($key in $Current.Keys) {
        $row = $Current[$key]; $old = $Previous[$key]
        $cpu=if ($old -and $Elapsed -gt 0 -and $row.seconds -ge $old.seconds) { [Math]::Round(100*($row.seconds-$old.seconds)/$Elapsed,1) } else { $null }
        @{pid=$row.pid; start_ticks=$row.start_ticks; name=$row.name; rss_mib=$row.rss_mib; cpu=$cpu}
    }
}

function Get-WindowsTopProcesses($Previous, $Current, [double]$Elapsed) {
    return @(Get-WindowsProcessRows $Previous $Current $Elapsed | Where-Object {$null -ne $_.cpu} | Sort-Object @{e={$_.cpu};Descending=$true},@{e={$_.rss_mib};Descending=$true} | Select-Object -First 20)
}

function Get-WindowsNetworkSample($InterfaceIndex) {
    $candidates=@(foreach($nic in [Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces()) {
        if($nic.OperationalStatus -ne 'Up' -or $nic.NetworkInterfaceType -eq 'Loopback'){continue}
        $properties=$nic.GetIPProperties()
        $index=try{$properties.GetIPv4Properties().Index}catch{-1}
        $priority=if($null -ne $InterfaceIndex -and $index -eq $InterfaceIndex){0}elseif($properties.GatewayAddresses.Count){1}else{2}
        if($priority -lt 2){[pscustomobject]@{Nic=$nic;Priority=$priority}}
    })
    $selected=$candidates | Sort-Object Priority | Select-Object -First 1
    if(-not $selected){return $null}
    $stats=$selected.Nic.GetIPStatistics()
    return @{id=$selected.Nic.Id;name=$selected.Nic.Name;rx=$stats.BytesReceived;tx=$stats.BytesSent}
}

function Get-WindowsNetworkRate($Previous,$Current,[double]$Elapsed) {
    if(-not $Current){return $null}
    $valid=$Previous -and $Previous.id -eq $Current.id -and $Elapsed -gt 0
    $rx=if($valid){$Current.rx-$Previous.rx}else{-1}
    $tx=if($valid){$Current.tx-$Previous.tx}else{-1}
    return @{interface=$Current.name;rx_bps=$(if($rx -ge 0){$rx/$Elapsed}else{$null});tx_bps=$(if($tx -ge 0){$tx/$Elapsed}else{$null})}
}

function Get-WindowsGpuAddress([string]$Luid) {
    # Resolve the counter LUID to PCI bus/device/function, not a display ordinal.
    # Emit only P/Invoke declarations in memory; no compiler or remote files.
    if (-not ('ResourceGpuNative' -as [type])) {
        $assembly=[AppDomain]::CurrentDomain.DefineDynamicAssembly([Reflection.AssemblyName]::new('ResourceGpuNative'),[Reflection.Emit.AssemblyBuilderAccess]::Run)
        $builder=$assembly.DefineDynamicModule('Native').DefineType('ResourceGpuNative','Public,Abstract,Sealed')
        foreach ($name in @('D3DKMTOpenAdapterFromLuid','D3DKMTQueryAdapterInfo','D3DKMTCloseAdapter')) {
            $method=$builder.DefinePInvokeMethod($name,'gdi32.dll','Public,Static,PinvokeImpl',[Reflection.CallingConventions]::Standard,[int],[type[]]@([IntPtr]),[Runtime.InteropServices.CallingConvention]::Winapi,[Runtime.InteropServices.CharSet]::Auto)
            $method.SetImplementationFlags([Reflection.MethodImplAttributes]::PreserveSig)
        }
        [void]$builder.CreateType()
    }
    $parts=$Luid.Split('_')
    $open=[Runtime.InteropServices.Marshal]::AllocHGlobal(12)
    $query=[IntPtr]::Zero;$address=[IntPtr]::Zero;$close=[IntPtr]::Zero;$handle=0
    try {
        [byte[]]$bytes=[BitConverter]::GetBytes([Convert]::ToUInt32($parts[1],16))+[BitConverter]::GetBytes([Convert]::ToUInt32($parts[0],16))+[byte[]]@(0,0,0,0)
        [Runtime.InteropServices.Marshal]::Copy($bytes,0,$open,12)
        if ([ResourceGpuNative]::D3DKMTOpenAdapterFromLuid($open) -ne 0) { return $null }
        $handle=[Runtime.InteropServices.Marshal]::ReadInt32($open,8)
        $address=[Runtime.InteropServices.Marshal]::AllocHGlobal(12)
        $query=[Runtime.InteropServices.Marshal]::AllocHGlobal(16+[IntPtr]::Size)
        [Runtime.InteropServices.Marshal]::WriteInt32($query,0,$handle)
        [Runtime.InteropServices.Marshal]::WriteInt32($query,4,6) # KMTQAITYPE_ADAPTERADDRESS
        [Runtime.InteropServices.Marshal]::WriteIntPtr($query,8,$address)
        [Runtime.InteropServices.Marshal]::WriteInt32($query,8+[IntPtr]::Size,12)
        if ([ResourceGpuNative]::D3DKMTQueryAdapterInfo($query) -eq 0) {
            return '{0}:{1}:{2}' -f [Runtime.InteropServices.Marshal]::ReadInt32($address,0),[Runtime.InteropServices.Marshal]::ReadInt32($address,4),[Runtime.InteropServices.Marshal]::ReadInt32($address,8)
        }
    } finally {
        try {
            if ($handle) {
                $close=[Runtime.InteropServices.Marshal]::AllocHGlobal(4)
                [Runtime.InteropServices.Marshal]::WriteInt32($close,$handle)
                [void][ResourceGpuNative]::D3DKMTCloseAdapter($close)
            }
        } finally {
            foreach ($pointer in @($close,$address,$query,$open)) { if ($pointer -ne [IntPtr]::Zero) { [Runtime.InteropServices.Marshal]::FreeHGlobal($pointer) } }
        }
    }
}

function Get-WindowsGpuMemoryCounters {
    return @(Get-CimInstance -ClassName Win32_PerfRawData_GPUPerformanceCounters_GPUProcessMemory -Property Name,DedicatedUsage -OperationTimeoutSec 2 -ErrorAction Stop)
}

function Get-WindowsGpuProcessStarts([int[]]$ProcessIds) {
    $starts=@{};$wanted=@{}
    foreach ($processId in $ProcessIds) { $wanted[$processId]=$true }
    # Batch the process snapshot; individual PID lookups repeatedly enumerate it.
    foreach ($process in [Diagnostics.Process]::GetProcesses()) {
        try { if ($wanted.ContainsKey([int]$process.Id)) { $starts[[int]$process.Id]=$process.StartTime.ToUniversalTime().Ticks } } catch { } finally { $process.Dispose() }
    }
    return $starts
}

function Complete-WindowsGpuMemory($Gpus,$State) {
    $missing=@(foreach ($gpu in $Gpus) { foreach ($job in $gpu.jobs) { if ($null -eq $job.memory -and $job.start_ticks) { $job } } })
    if (-not $missing.Count) { return }
    $now=[DateTime]::UtcNow
    if ($State.NextReadAt -and $now -lt $State.NextReadAt) { return }
    try { $counters=@(Get-WindowsGpuMemoryCounters); $State.NextReadAt=$null } catch { $State.NextReadAt=$now.AddSeconds(30); return }
    if (-not $State.MappedAt -or ($now-$State.MappedAt).TotalSeconds -ge 30) { $State.Addresses=@{}; $State.MappedAt=$now }
    $values=@{}
    foreach ($counter in $counters) {
        if ($counter.Name -notmatch '^pid_(\d+)_luid_(0x[0-9a-f]+)_(0x[0-9a-f]+)_phys_0$') { continue }
        $processId=[int]$Matches[1];$luid=$Matches[2]+'_'+$Matches[3]
        $value=$counter.DedicatedUsage
        if ($processId -le 0 -or $null -eq $value -or [double]$value -lt 0 -or [double]::IsNaN([double]$value) -or [double]::IsInfinity([double]$value)) { continue }
        if (-not $State.Addresses.ContainsKey($luid)) {
            $State.Addresses[$luid]=try { Get-WindowsGpuAddress $luid } catch { $null }
        }
        $address=$State.Addresses[$luid]
        if (-not $address) { continue }
        $key=$address+':'+$processId
        # Never add duplicate instances or ambiguous adapter records together.
        if ($values.ContainsKey($key)) { $values[$key]=$null } else { $values[$key]=[double]$value/1MB }
    }
    $starts=Get-WindowsGpuProcessStarts ([int[]]@($missing | ForEach-Object { $_.pid } | Sort-Object -Unique))
    $addresses=@{}
    foreach ($gpu in $Gpus) {
        if ($gpu.pci_bus -match '^[0-9a-f]+:([0-9a-f]+):([0-9a-f]+)\.([0-7])$') {
            $address='{0}:{1}:{2}' -f [Convert]::ToInt32($Matches[1],16),[Convert]::ToInt32($Matches[2],16),[Convert]::ToInt32($Matches[3],16)
            if ($addresses.ContainsKey($address)) { $addresses[$address]=$null } else { $addresses[$address]=$gpu }
        }
    }
    foreach ($address in @($addresses.Keys)) {
        $gpu=$addresses[$address]
        if (-not $gpu) { continue }
        foreach ($job in $gpu.jobs) {
            $key=$address+':'+$job.pid
            if ($null -eq $job.memory -and $job.start_ticks -and $starts[[int]$job.pid] -eq $job.start_ticks -and $values.ContainsKey($key) -and $null -ne $values[$key]) {
                $job.memory=$values[$key];$job.memory_source='windows'
            }
        }
    }
}

function ConvertFrom-WindowsGpuXml([xml]$Document, $Processes) {
    $byPid = @{}
    foreach ($row in $Processes.Values) { $byPid[[int]$row.pid] = $row }
    $index = 0
    foreach ($gpu in $Document.SelectNodes('/nvidia_smi_log/gpu')) {
        $jobs = @(foreach ($entry in $gpu.processes.process_info) {
            $processId = 0
            if (-not [int]::TryParse([string]$entry.pid,[ref]$processId)) { continue }
            $process = $byPid[$processId]
            $name = if ($process) { $process.name } else { [IO.Path]::GetFileName([string]$entry.process_name) }
            $start = if ($process) { $process.start_ticks } else { $null }
            @{pid=$processId; start_ticks=$start; name=$name; type=[string]$entry.type; memory=(ConvertTo-ResourceNumber $entry.used_memory)}
        })
        $power = ConvertTo-ResourceNumber $gpu.gpu_power_readings.power_draw
        if ($null -eq $power) { $power = ConvertTo-ResourceNumber $gpu.power_readings.power_draw }
        $processList = $gpu.SelectSingleNode('processes')
        $processError = if ($null -eq $processList -or ($jobs.Count -eq 0 -and $processList.InnerText.Trim() -and $processList.InnerText.Trim() -ne 'No running processes found')) { 'process list unavailable' }
        $uuid = ([string]$gpu.uuid).Trim().ToLowerInvariant()
        $bus = ([string]$gpu.pci.pci_bus_id).Trim().ToLowerInvariant()
        if (-not $bus) { $bus = $gpu.GetAttribute('id').Trim().ToLowerInvariant() }
        $deviceId = if ($uuid.StartsWith('gpu-')) { $uuid } elseif ($bus -match '^[0-9a-f]+:[0-9a-f]+:[0-9a-f]+\.[0-7]$') { 'pci:' + $bus }
        @{index=$index; device_id=$deviceId; name=[string]$gpu.product_name; pci_bus=$bus; util=(ConvertTo-ResourceNumber $gpu.utilization.gpu_util);
          total=(ConvertTo-ResourceNumber $gpu.fb_memory_usage.total); used=(ConvertTo-ResourceNumber $gpu.fb_memory_usage.used); free=(ConvertTo-ResourceNumber $gpu.fb_memory_usage.free);
          temperature=(ConvertTo-ResourceNumber $gpu.temperature.gpu_temp); power=$power; jobs=$jobs; process_error=$processError}
        $index++
    }
}

function Get-WindowsGpuSample($Processes,$MemoryState=@{}) {
    $command = Get-Command nvidia-smi.exe -ErrorAction SilentlyContinue
    if (-not $command) { return @{Gpus=@(); Error='nvidia-smi unavailable'} }
    $process = New-Object Diagnostics.Process
    $started = $false
    try {
        $info = New-Object Diagnostics.ProcessStartInfo
        $info.FileName=$command.Source; $info.Arguments='-q -x'; $info.UseShellExecute=$false; $info.CreateNoWindow=$true
        $info.RedirectStandardOutput=$true; $info.RedirectStandardError=$true
        $process.StartInfo=$info; [void]$process.Start(); $started = $true
        $stdout=$process.StandardOutput.ReadToEndAsync(); $stderr=$process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(5000)) { throw 'nvidia-smi timeout' }
        if ($process.ExitCode -ne 0) { throw 'nvidia-smi failed' }
        [xml]$document=$stdout.GetAwaiter().GetResult()
        $gpus=@(ConvertFrom-WindowsGpuXml $document $Processes)
        try { Complete-WindowsGpuMemory $gpus $MemoryState } catch { $MemoryState.NextReadAt=[DateTime]::UtcNow.AddSeconds(30) }
        return @{Gpus=$gpus; Error=$null}
    } catch { return @{Gpus=@(); Error=$_.Exception.Message} }
    finally { if ($started -and -not $process.HasExited) { $process.Kill(); [void]$process.WaitForExit(1000) }; $process.Dispose() }
}

function Get-WindowsCpuPercent($Previous, $Current) {
    if (-not $Previous -or -not $Current) { return $null }
    $elapsed=[double]$Current.Timestamp_Sys100NS-[double]$Previous.Timestamp_Sys100NS
    $idle=[double]$Current.PercentIdleTime-[double]$Previous.PercentIdleTime
    if ($elapsed -le 0 -or $idle -lt 0) { return $null }
    return [Math]::Round([Math]::Max(0,[Math]::Min(100,100*(1-$idle/$elapsed))),1)
}

function Test-WindowsCollectorStop($Control) {
    if (-not $Control) { return $false }
    if ($Control.StopRequested) { return $true }
    foreach ($session in $Control.Sessions) { if ($session.HasExited) { return $true } }
    return $false
}

function Start-WindowsResourceCollector {
    param([ValidateRange(2,300)][int]$IntervalSeconds=5,[ValidateRange(0,2147483647)][int]$Samples=0,[hashtable]$Control=$null)
    $ErrorActionPreference='Stop'
    if ($Control -and $Control.WatchSsh) {
        $sessions=New-Object 'Collections.Generic.List[Diagnostics.Process]'
        $ancestorId=$PID
        for ($level=0; $level -lt 8 -and $ancestorId -gt 0 -and $sessions.Count -lt 2; $level++) {
            $ancestor=Get-CimInstance Win32_Process -Filter ('ProcessId='+$ancestorId)
            if (-not $ancestor) { break }
            if ($ancestor.Name -eq 'sshd.exe') {
                $session=[Diagnostics.Process]::GetProcessById($ancestorId)
                $session.EnableRaisingEvents=$true
                $sessions.Add($session)
            }
            $ancestorId=$ancestor.ParentProcessId
        }
        if (-not $sessions.Count) { throw 'Cannot observe the owning SSH session.' }
        $Control.Sessions=$sessions
    }
    $cpuModel=Get-WindowsCpuModel
    $clock=[Diagnostics.Stopwatch]::StartNew()
    $previousCpu=$null; $previousProcesses=@{}; $previousAt=0; $slowAt=-30; $count=0;$gpuMemoryState=@{}
    $disks=@(); $swapTotal=$null; $swapUsed=$null; $slowErrors=@()
    $interfaceIndex=$null
    try {$interfaceIndex=(Get-CimInstance Win32_IP4RouteTable -Filter "Destination='0.0.0.0' AND Mask='0.0.0.0'" | Sort-Object Metric1 | Select-Object -First 1).InterfaceIndex}catch{}
    $routeAt=$clock.Elapsed.TotalSeconds
    $oldNetwork=try{Get-WindowsNetworkSample $interfaceIndex}catch{$null}
    $networkAt=$clock.Elapsed.TotalSeconds
    # Prime counters so the first frame also has a real sampling interval.
    try { $previousCpu=Get-CimInstance Win32_PerfRawData_PerfOS_Processor -Filter "Name='_Total'" } catch { }
    $previousProcesses=Get-WindowsProcessSample; $previousAt=$clock.Elapsed.TotalSeconds
    Start-Sleep -Seconds 1
    while ($true) {
        if (Test-WindowsCollectorStop $Control) { return }
        $started=$clock.Elapsed.TotalSeconds; $errors=New-Object 'Collections.Generic.List[string]'
        $cpu=$null; $memory=$null; $top=@(); $processes=@()
        try {
            $currentCpu=Get-CimInstance Win32_PerfRawData_PerfOS_Processor -Filter "Name='_Total'"
            $cpu=Get-WindowsCpuPercent $previousCpu $currentCpu; $previousCpu=$currentCpu
        } catch { $previousCpu=$null; $errors.Add('CPU unavailable') }
        try {
            $currentProcesses=Get-WindowsProcessSample; $at=$clock.Elapsed.TotalSeconds
            $processes=@(Get-WindowsProcessRows $previousProcesses $currentProcesses ($at-$previousAt))
            $top=@($processes | Where-Object {$null -ne $_.cpu} | Sort-Object @{e={$_.cpu};Descending=$true},@{e={$_.rss_mib};Descending=$true} | Select-Object -First 20)
            $previousProcesses=$currentProcesses; $previousAt=$at
        } catch { $currentProcesses=@{}; $previousProcesses=@{}; $errors.Add('processes unavailable') }
        if ($started-$slowAt -ge 30) {
            $slowErrors=@(); $disks=@(); $swapTotal=$null; $swapUsed=$null
            try {
                $disks=@(Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | Where-Object {$_.Size -gt 0} | ForEach-Object {
                    @{path=($_.DeviceID+'\'); paths=@($_.DeviceID+'\'); free=$_.FreeSpace/1GB; total=$_.Size/1GB}
                })
            } catch { $slowErrors+='disks unavailable' }
            try {
                $pages=@(Get-CimInstance Win32_PageFileUsage)
                $swapTotal=0; $swapUsed=0
                foreach ($page in $pages) { $swapTotal+=$page.AllocatedBaseSize/1024; $swapUsed+=$page.CurrentUsage/1024 }
            } catch { $slowErrors+='pagefile unavailable' }
            $slowAt=$started
            if($started-$routeAt -ge 30){
                try {$interfaceIndex=(Get-CimInstance Win32_IP4RouteTable -Filter "Destination='0.0.0.0' AND Mask='0.0.0.0'" | Sort-Object Metric1 | Select-Object -First 1).InterfaceIndex}catch{}
                $routeAt=$started
            }
        }
        try {
            $os=Get-CimInstance Win32_OperatingSystem
            $memory=@{total=$os.TotalVisibleMemorySize/1MB; available=$os.FreePhysicalMemory/1MB; swap_total=$swapTotal; swap_used=$swapUsed; kind='pagefile'}
        } catch { $errors.Add('memory unavailable') }
        $gpu=Get-WindowsGpuSample $currentProcesses $gpuMemoryState
        $currentNetwork=try{Get-WindowsNetworkSample $interfaceIndex}catch{$null}
        $at=$clock.Elapsed.TotalSeconds
        $network=Get-WindowsNetworkRate $oldNetwork $currentNetwork ($at-$networkAt)
        $oldNetwork=$currentNetwork; $networkAt=$at
        $frame=@{platform='windows'; host=[Environment]::MachineName; updated=[DateTimeOffset]::Now.ToString('o'); collector_pid=$PID;
                 cpu=$cpu; cpu_model=$cpuModel; memory=$memory; disks=$disks; gpus=$gpu.Gpus; gpu_error=$gpu.Error; top=$top; processes=$processes; network=$network; errors=@($errors.ToArray())+@($slowErrors)}
        $line=$frame | ConvertTo-Json -Depth 9 -Compress
        if ($Control -and $Control.SharedDirectory) {
            [NodePerchSampling.Store]::Publish([string]$Control.SharedDirectory,$line,[int]$Control.IntervalSeconds)
        } else { try { [Console]::Out.WriteLine($line); [Console]::Out.Flush() } catch { return } }
        $count++; if ($Samples -gt 0 -and $count -ge $Samples) { return }
        while (($clock.Elapsed.TotalSeconds-$started) -lt $(if($Control -and $Control.IntervalSeconds){[int]$Control.IntervalSeconds}else{$IntervalSeconds})) {
            if (Test-WindowsCollectorStop $Control) { return }
            Start-Sleep -Milliseconds 100
        }
    }
}
