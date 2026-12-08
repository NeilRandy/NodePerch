param([Parameter(Mandatory=$true)][string]$DistributionRoot)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$bundle=[IO.Path]::GetFullPath($DistributionRoot)
$fixture=Join-Path $root ('artifacts\native-client\entry-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($fixture)
Copy-Item -LiteralPath (Join-Path $bundle 'NodePerch.Runtime.dll') -Destination $fixture
Copy-Item -LiteralPath (Join-Path $bundle 'assets') -Destination $fixture -Recurse
# Preserve the user's running instance. Only the test mutex and window title differ.
$identity='NodePerch-Test-'+[Guid]::NewGuid().ToString('N')
$entry=[IO.File]::ReadAllText((Join-Path $root 'src\App\launcher.cs'),[Text.Encoding]::UTF8).Replace('Local\\SharedResourceDashboard','Local\\'+$identity).Replace('FocusWindow("NodePerch")','FocusWindow("'+$identity+'")').Replace('app.Run();','{app.Window.Title="'+$identity+'";app.Run();}')
$entryFile=Join-Path $fixture 'entry.cs';[IO.File]::WriteAllText($entryFile,$entry,[Text.UTF8Encoding]::new($true))
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory();$compiler=Join-Path $framework 'csc.exe'
$exe=Join-Path $fixture 'NodePerch.exe'
& $compiler /nologo /codepage:65001 /target:winexe /platform:x64 "/out:$exe" "/reference:$(Join-Path $fixture 'NodePerch.Runtime.dll')" /reference:System.Windows.Forms.dll /reference:System.Xaml.dll ("/reference:"+(Join-Path $framework 'WPF\PresentationCore.dll')) ("/reference:"+(Join-Path $framework 'WPF\PresentationFramework.dll')) ("/reference:"+(Join-Path $framework 'WPF\WindowsBase.dll')) $entryFile (Join-Path $root 'src\App\assembly_info.cs')
if($LASTEXITCODE -ne 0){throw 'Entry fixture build failed'}
Remove-Item -LiteralPath $entryFile
$fake=Join-Path $fixture 'tools';$data=Join-Path $fixture 'data';[void][IO.Directory]::CreateDirectory($fake);[void][IO.Directory]::CreateDirectory($data)
& $compiler /nologo /codepage:65001 /target:exe "/out:$(Join-Path $fake 'ssh.exe')" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'fake_ssh.cs')
if($LASTEXITCODE -ne 0){throw 'Fake SSH compilation failed'}
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public static class EntryWindow { public static IntPtr Find(string title){return FindWindow(null,title);}
 [DllImport("user32.dll",CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cls,string title);
 [DllImport("user32.dll")]public static extern bool IsWindowVisible(IntPtr hwnd);
 [DllImport("user32.dll")]public static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll")]public static extern bool PostMessage(IntPtr hwnd,uint msg,IntPtr w,IntPtr l);
}
'@
$settings=Join-Path $fixture 'settings.json'
@{Version=1;Theme='light';Collapsed=$false;LastTargetId='';Targets=@(@{Id='ssh:fixture-linux';Kind='ssh';Alias='fixture-linux';Name='Linux test';Enabled=$true},@{Id='ssh:fixture-windows';Kind='ssh';Alias='fixture-windows';Name='Windows test';Enabled=$true})}|ConvertTo-Json -Depth 5|Set-Content -LiteralPath $settings -Encoding UTF8
$process=$null;$checks=0
function Assert-Entry($value,[string]$message){if(-not $value){throw $message};$script:checks++;Write-Output "PASS $message"}
function Wait-Entry([scriptblock]$condition,[int]$seconds=15){$until=[DateTime]::UtcNow.AddSeconds($seconds);while(-not (& $condition)){if([DateTime]::UtcNow -gt $until){throw ('Entry test timed out: '+$condition.ToString())};Start-Sleep -Milliseconds 100}}
function New-Entry {
 $info=New-Object Diagnostics.ProcessStartInfo
 $info.FileName=$exe;$info.Arguments='-SettingsPath "'+$settings+'"';$info.UseShellExecute=$false;$info.CreateNoWindow=$true
 $info.EnvironmentVariables['PATH']=$fake;$info.EnvironmentVariables['NODEPERCH_FIXTURE_DIR']=$data
 return [Diagnostics.Process]::Start($info)
}
try{
 $process=New-Entry
 Wait-Entry {$script:hwnd=[EntryWindow]::Find($identity);$script:hwnd -ne [IntPtr]::Zero}
 Wait-Entry {@(Get-ChildItem -LiteralPath $data -Filter 'frames-*.txt').Count -eq 2}
 Assert-Entry ([EntryWindow]::IsWindowVisible($hwnd)) 'Direct compiled entry opens a visible dashboard'
 Assert-Entry (@(Get-ChildItem -LiteralPath $fixture -File | Where-Object {$_.Extension -in '.ps1','.py','.xaml','.cs'}).Count -eq 0) 'Entry runs without external scripts or XAML'
 $process.Refresh();Assert-Entry (@($process.Modules | Where-Object {$_.ModuleName -like 'System.Management.Automation*'}).Count -eq 0) 'Entry does not load PowerShell engine'
 [void][EntryWindow]::PostMessage($hwnd,0x112,[IntPtr]0xF020,[IntPtr]::Zero)
 Wait-Entry {[EntryWindow]::IsIconic($hwnd)}
 Assert-Entry ([EntryWindow]::IsWindowVisible($hwnd)) 'Minimize remains a taskbar window'
 $duplicate=New-Entry;try{Assert-Entry ($duplicate.WaitForExit(5000) -and $duplicate.ExitCode -eq 0) 'Duplicate entry exits successfully'}finally{$duplicate.Dispose()}
 Wait-Entry {-not [EntryWindow]::IsIconic($hwnd)}
 [void][EntryWindow]::PostMessage($hwnd,0x10,[IntPtr]::Zero,[IntPtr]::Zero)
 Wait-Entry {-not [EntryWindow]::IsWindowVisible($hwnd)}
 Assert-Entry (-not $process.HasExited) 'Close hides to tray without exiting'
 $before=@{};foreach($f in Get-ChildItem -LiteralPath $data -Filter 'frames-*.txt'){$before[$f.Name]=@(Get-Content -LiteralPath $f.FullName).Count}
 $cpu=$process.TotalProcessorTime.TotalMilliseconds
 Wait-Entry { $ready=$true;foreach($f in Get-ChildItem -LiteralPath $data -Filter 'frames-*.txt'){if(@(Get-Content -LiteralPath $f.FullName).Count -lt $before[$f.Name]+3){$ready=$false}};$ready } 20
 $process.Refresh();$stats=[pscustomobject]@{HiddenCpuMilliseconds=[Math]::Round($process.TotalProcessorTime.TotalMilliseconds-$cpu,2);WorkingSetMiB=[Math]::Round($process.WorkingSet64/1MB,2);PrivateMiB=[Math]::Round($process.PrivateMemorySize64/1MB,2)}
 $stats|ConvertTo-Json|Set-Content -LiteralPath (Join-Path $fixture 'performance.json') -Encoding UTF8
 Assert-Entry (@(Get-ChildItem -LiteralPath $data -Filter 'attempt-*').Count -eq 2) 'Hidden sampling continues for three five-second cycles without reconnect'
 $duplicate=New-Entry;try{Assert-Entry ($duplicate.WaitForExit(5000) -and $duplicate.ExitCode -eq 0) 'Duplicate entry restores hidden instance'}finally{$duplicate.Dispose()}
 Wait-Entry {[EntryWindow]::IsWindowVisible($hwnd)}
 [void][EntryWindow]::PostMessage($hwnd,0x16,[IntPtr]1,[IntPtr]::Zero)
 Assert-Entry ($process.WaitForExit(8000) -and $process.ExitCode -eq 0) 'True exit closes entry cleanly'
 $pids=@(Get-ChildItem -LiteralPath $data -Filter 'pid-*' | ForEach-Object {[int]$_.Name.Substring(4)})
 Assert-Entry (@($pids | Where-Object {Get-Process -Id $_ -ErrorAction SilentlyContinue}).Count -eq 0) 'True exit releases every owned SSH process'
 Write-Output ('PASS: '+$checks+' isolated entry/tray checks; '+$fixture)
 Write-Output ($stats|ConvertTo-Json -Compress)
}finally{if($process){if(-not $process.HasExited){[void][EntryWindow]::PostMessage([EntryWindow]::Find($identity),0x16,[IntPtr]1,[IntPtr]::Zero);if(-not $process.WaitForExit(8000)){$process.Kill()}};$process.Dispose()}}
