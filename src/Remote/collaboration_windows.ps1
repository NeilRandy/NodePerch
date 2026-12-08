# One SSH subscriber, optionally sharing the collaboration room. No installed service.
param($Init,[IO.TextReader]$InputReader)
$ErrorActionPreference='Stop'
[Console]::OutputEncoding=[Text.UTF8Encoding]::new($false)
Add-Type -TypeDefinition ([string]$Init.sharedStore) -ReferencedAssemblies System.Web.Extensions,System.Core
Add-Type -TypeDefinition ([string]$Init.store) -ReferencedAssemblies System.Web.Extensions,System.Core
$sharedDirectory=[NodePerchSampling.Store]::DefaultDirectory
if($Init.samplingDirectory){$sharedDirectory=[string]$Init.samplingDirectory}
[NodePerchSampling.Store]::Prepare($sharedDirectory)
$clientId=[Guid]::NewGuid().ToString()
$requested=[int]$Init.interval
[void][NodePerchSampling.Store]::Heartbeat($sharedDirectory,$clientId,$requested)
$cooperative=[bool]$Init.collaboration
$directory=[string]$Init.directory;$preparationError=''
if($cooperative){
 if([string]::IsNullOrWhiteSpace($directory)){
  $directory=[NodePerchCollaboration.RoomStore]::DefaultDirectory
  try{[void][NodePerchCollaboration.RoomStore]::Prepare($directory)}catch{$preparationError=$_.Exception.Message}
 }
}
function Invoke-RoomExchange($Command){
 if($preparationError){return (@{type='collaboration';error=$preparationError}|ConvertTo-Json -Compress)}
 return [NodePerchCollaboration.RoomStore]::Exchange($directory,($Command|ConvertTo-Json -Compress))
}
$inputQueue=New-Object NodePerchCollaboration.BridgeInput
$inputQueue.Start($InputReader)
$clock=[Diagnostics.Stopwatch]::StartNew()
$roomAt=0.0;$heartbeatAt=5.0;$roleAt=0.0;$readAt=0.0;$lastSeq=0L;$lastCacheId='';$lease=$null;$collector=$null;$sampling=$null
$control=[hashtable]::Synchronized(@{StopRequested=$false;IntervalSeconds=$requested;SharedDirectory=$sharedDirectory})
$policy=New-Object NodePerchSampling.IntervalPolicy($requested)
$identity=$Init.identity
$poll=@{id=[string]$identity.id;name=[string]$identity.name;op='poll';seq=0}
$iconWorker=$null;$iconWork=$null;$iconSeq=0L;$iconSource=[string]$Init.processIcons;$iconFastUntil=0.0
try{
 while(-not $inputQueue.Done){
  $line=$inputQueue.Next()
  if($null -ne $line){
   $command=$line|ConvertFrom-Json
   if($command.type -eq 'sampling'){
    $nextInterval=[int]$command.interval
    if($nextInterval -notin @(2,5,10)){throw 'Invalid sampling interval'}
    $requested=$nextInterval
    [void][NodePerchSampling.Store]::Heartbeat($sharedDirectory,$clientId,$requested)
    $readAt=0.0
   }elseif($command.type -eq 'process_icons'){
    if(!$iconSource -and $command.source -and ([string]$command.source).Length -le 16384){$iconSource=[string]$command.source}
    if($iconSource -and !$iconWork -and $command.ids.Count -le 24 -and $command.known.Count -le 192 -and $command.force.Count -le 24){
     try{
      $iconSeq=[long]$command.seq
      if(!$iconWorker){$iconWorker=[PowerShell]::Create()}else{$iconWorker.Commands.Clear()}
      [void]$iconWorker.AddScript({
       param($Source,[long]$Sequence,[string[]]$Ids,[string[]]$Known,[string[]]$Force)
       if(!$global:nodePerchProcessIcons){
        Add-Type -TypeDefinition $Source -ReferencedAssemblies System,System.Core,System.Drawing,System.Web.Extensions -ErrorAction Stop
        $global:nodePerchProcessIcons=New-Object NodePerchRemote.ProcessIcons
       }
       $global:nodePerchProcessIcons.Read($Sequence,$Ids,$Known,$Force)
      }).AddArgument($iconSource).AddArgument($iconSeq).AddArgument([string[]]@($command.ids)).AddArgument([string[]]@($command.known)).AddArgument([string[]]@($command.force | Where-Object {$_}))
      $iconWork=$iconWorker.BeginInvoke()
     }catch{}
    }
   }elseif($cooperative){
    $command.id=[string]$identity.id;$command.name=[string]$identity.name
    [Console]::Out.WriteLine((Invoke-RoomExchange $command))
   }
  }
  $now=$clock.Elapsed.TotalSeconds
  if($now -ge $heartbeatAt){
   [void][NodePerchSampling.Store]::Heartbeat($sharedDirectory,$clientId,$requested);$heartbeatAt=$now+5
  }
  if($now -ge $roleAt){
   if($null -eq $lease){
    $lease=[NodePerchSampling.Store]::TryLeader($sharedDirectory)
    if($null -ne $lease){
     $initial=[NodePerchSampling.Store]::Desired($sharedDirectory)
     $policy=New-Object NodePerchSampling.IntervalPolicy($initial);$control.IntervalSeconds=$initial
     $collector=[PowerShell]::Create()
     [void]$collector.AddScript('param($source,$control); . ([scriptblock]::Create($source)); Start-WindowsResourceCollector -IntervalSeconds 5 -Samples 0 -Control $control').AddArgument([string]$Init.collector).AddArgument($control)
     $sampling=$collector.BeginInvoke()
    }
   }
   if($null -ne $lease){$control.IntervalSeconds=$policy.Update([NodePerchSampling.Store]::Desired($sharedDirectory),$now)}
   $roleAt=$now+1
  }
  if($sampling -and $sampling.IsCompleted){
   if($collector.HadErrors){$failure=$collector.Streams.Error[0];throw ('Windows 采集失败：'+$failure.Exception.Message)}
   throw 'Shared collector ended unexpectedly'
  }
  if($now -ge $readAt){
   $frame=[NodePerchSampling.Store]::ReadFrame($sharedDirectory,$lastSeq,$lastCacheId)
   if($frame){$parsed=$frame|ConvertFrom-Json;$lastSeq=[long]$parsed.shared_seq;$lastCacheId=[string]$parsed.shared_id;[Console]::Out.WriteLine($frame)}
   $readAt=$now+$(if($lastSeq -eq 0){0.25}else{$requested})
  }
  if($cooperative -and $now -ge $roomAt){[Console]::Out.WriteLine((Invoke-RoomExchange $poll));$roomAt=$now+5}
  if($iconWork -and $iconWork.IsCompleted){
   $reply=$null
   try{$reply=$iconWorker.EndInvoke($iconWork) | Select-Object -First 1}catch{}
   $iconWork=$null
   if(!$reply){$reply=@{type='process_icons';seq=$iconSeq;items=@()}|ConvertTo-Json -Compress}
   [Console]::Out.WriteLine([string]$reply)
   $iconFastUntil=$clock.Elapsed.TotalSeconds+0.25
  }
  if($iconWork -or $clock.Elapsed.TotalSeconds -lt $iconFastUntil){Start-Sleep -Milliseconds 25}
  else{Start-Sleep -Milliseconds 100}
 }
 if($inputQueue.Error){throw $inputQueue.Error}
}finally{
 $control.StopRequested=$true
 # The SSH process owns a running icon worker. Never wait for it to release the sampling lease.
 if($iconWorker -and (!$iconWork -or $iconWork.IsCompleted)){try{$iconWorker.Dispose()}catch{}}
 # Release leadership only after the old sampler and its query children have stopped.
 if($collector){try{$collector.Stop()}finally{$collector.Dispose()}}
 if($lease){$lease.Dispose()}
 try{[void][NodePerchSampling.Store]::Heartbeat($sharedDirectory,$clientId,$requested,$true)}catch{}
}
