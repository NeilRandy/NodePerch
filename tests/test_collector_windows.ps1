param([string]$RuntimeDirectory=(Split-Path $PSScriptRoot))
$ErrorActionPreference='Stop'
. (Join-Path (Split-Path $PSScriptRoot) 'src\Remote\collector_windows.ps1')
function Assert($Condition,[string]$Message) { if(-not $Condition){throw $Message} }
& {
    function Get-CimInstance { @([pscustomobject]@{Name=' Test   CPU '},[pscustomobject]@{Name='Test CPU'},[pscustomobject]@{Name='Other CPU'}) }
    Assert ((Get-WindowsCpuModel) -eq 'Test CPU / Other CPU') 'CPU model normalizes and deduplicates processor names'
}
& {
    function Get-CimInstance { throw 'Unavailable processor metadata' }
    Assert ((Get-WindowsCpuModel) -eq '') 'Missing CPU model does not break sampling'
}
Assert ((ConvertTo-ResourceNumber '12.5 MiB') -eq 12.5) 'Numeric GPU units'
Assert ($null -eq (ConvertTo-ResourceNumber 'N/A')) 'Unavailable GPU memory must remain null'
$old=@{PercentIdleTime=10000000;Timestamp_Sys100NS=20000000}
$new=@{PercentIdleTime=12500000;Timestamp_Sys100NS=30000000}
Assert ((Get-WindowsCpuPercent $old $new) -eq 75) 'Whole-machine CPU raw counter delta'
Assert ($null -eq (Get-WindowsCpuPercent $new $new)) 'Zero counter interval'
$previous=@{'1:10'=@{pid=1;start_ticks=10;seconds=5;name='old';rss_mib=1}}
$current=@{'1:10'=@{pid=1;start_ticks=10;seconds=8;name='worker';rss_mib=12};'2:20'=@{pid=2;start_ticks=20;seconds=100;name='new';rss_mib=24}}
$rows=@(Get-WindowsTopProcesses $previous $current 2)
Assert ($rows.Count -eq 1 -and $rows[0].cpu -eq 150 -and $rows[0].name -eq 'worker') 'Single-core CPU process delta and new process exclusion'
$current=@{'1:99'=@{pid=1;start_ticks=99;seconds=9;name='reused';rss_mib=12}}
Assert (@(Get-WindowsTopProcesses $previous $current 2).Count -eq 0) 'PID reuse does not inherit old CPU'
$all=@(Get-WindowsProcessRows $previous $current 2)
Assert ($all.Count -eq 1 -and $all[0].name -eq 'reused' -and $null -eq $all[0].cpu) 'All-process view retains new processes with unavailable CPU'
$oldNet=@{id='one';name='Ethernet';rx=1000;tx=2000}
$newNet=@{id='one';name='Ethernet';rx=3000;tx=6000}
$rate=Get-WindowsNetworkRate $oldNet $newNet 2
Assert ($rate.rx_bps -eq 1000 -and $rate.tx_bps -eq 2000) 'Network receive/send deltas'
Assert ((Get-WindowsNetworkRate $oldNet $oldNet 2).rx_bps -eq 0) 'Idle network is zero'
Assert ($null -eq (Get-WindowsNetworkRate $newNet $oldNet 2).rx_bps) 'Counter reset is unavailable rather than negative'
$newNet.id='two'
Assert ($null -eq (Get-WindowsNetworkRate $oldNet $newNet 2).rx_bps) 'Adapter switch does not mix counters'
$xml=[xml]@'
<nvidia_smi_log><gpu><product_name>Fixture GPU</product_name><fb_memory_usage><total>1000 MiB</total><used>250 MiB</used><free>750 MiB</free></fb_memory_usage><utilization><gpu_util>25 %</gpu_util></utilization><temperature><gpu_temp>40 C</gpu_temp></temperature><gpu_power_readings><power_draw>80.5 W</power_draw></gpu_power_readings><processes><process_info><pid>1</pid><type>C+G</type><process_name>C:\tools\worker.exe</process_name><used_memory>N/A</used_memory></process_info><process_info><pid>3</pid><type>G</type><process_name>C:\Windows\app.exe</process_name><used_memory>10 MiB</used_memory></process_info></processes></gpu></nvidia_smi_log>
'@
$gpus=@(ConvertFrom-WindowsGpuXml $xml $current)
Assert ($gpus.Count -eq 1 -and $gpus[0].util -eq 25 -and $gpus[0].free -eq 750 -and $gpus[0].power -eq 80.5) 'Windows GPU XML metrics'
Assert ($gpus[0].jobs.Count -eq 2 -and $gpus[0].jobs[0].start_ticks -eq 99 -and $null -eq $gpus[0].jobs[0].memory) 'WDDM missing memory and process identity'
Assert ($gpus[0].jobs[1].name -eq 'app.exe' -and $null -eq $gpus[0].jobs[1].start_ticks) 'Inaccessible process keeps only executable name'
$lists=@(ConvertFrom-WindowsGpuXml ([xml]'<nvidia_smi_log><gpu/><gpu><processes>N/A</processes></gpu><gpu><processes/></gpu></nvidia_smi_log>') @{})
Assert ($lists.Count -eq 3 -and $lists[0].process_error -and $lists[1].process_error -and !$lists[2].process_error) 'Missing or unavailable process lists differ from an empty list'
$processes=Get-WindowsProcessSample
Assert ($processes.Count -gt 0) 'Native process sampling'
$starts=Get-WindowsGpuProcessStarts @($PID,2147483647)
$self=@($processes.Values | Where-Object {$_.pid -eq $PID})[0]
Assert ($starts.Count -eq 1 -and $starts[$PID] -eq $self.start_ticks) 'Batched process identity lookup preserves start ticks and skips exited PIDs'
Add-Type -Path (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll')
$source=[IO.File]::ReadAllText((Join-Path (Split-Path $PSScriptRoot) 'src\Remote\collector_windows.ps1'),[Text.Encoding]::UTF8)
$bootstrap=[NodePerchApp.SshTransport].GetMethod('WindowsCollaborationCommand',[Reflection.BindingFlags]'NonPublic,Static').Invoke($null,@())
Assert ($bootstrap.Length -lt 8000) 'Actual Windows bootstrap fits the remote shell command limit; collector travels over standard input'
$command=[NodePerchApp.SshTransport]::WindowsCommand($source+"`nStart-WindowsResourceCollector -IntervalSeconds 300 -Samples 2147483647 -Control `$ResourceDashboardControl")
$payload=[regex]::Match($command,"FromBase64String\('([^']+)'\)").Groups[1].Value
$stream=[IO.MemoryStream]::new([Convert]::FromBase64String($payload))
$reader=[IO.StreamReader]::new([IO.Compression.GZipStream]::new($stream,[IO.Compression.CompressionMode]::Decompress))
try {$decoded=$reader.ReadToEnd()} finally {$reader.Dispose();$stream.Dispose()}
Assert ($decoded.Contains($source) -and $decoded.Contains('$ResourceDashboardControl')) 'Compressed collector roundtrip and lifetime scope'
& {
    $script:modelReads=0
    function Get-WindowsCpuModel { $script:modelReads++; return 'Fixture CPU' }
    $output=New-Object IO.StringWriter; $original=[Console]::Out
    try { [Console]::SetOut($output); Start-WindowsResourceCollector -IntervalSeconds 2 -Samples 2 }
    finally { [Console]::SetOut($original) }
    $frames=@($output.ToString() -split '\r?\n' | Where-Object {$_} | ForEach-Object {$_ | ConvertFrom-Json});$output.Dispose()
    Assert ($script:modelReads -eq 1 -and $frames.Count -eq 2 -and @($frames | Where-Object {$_.cpu_model -ne 'Fixture CPU'}).Count -eq 0) 'CPU model is read once and reused across real Windows sampling frames'
}
Write-Output 'PASS: Windows CPU deltas, PID reuse, GPU XML, WDDM missing values and native process sampling'
