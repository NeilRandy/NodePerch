param([Parameter(Mandatory=$true)][string]$RuntimeDirectory,
    [ValidateSet('immediate','overview','full-list','full-baseline','full-stress')][string]$PerformanceScenario)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\native-process-icons\checks-'+[Guid]::NewGuid().ToString('N'))
$tools=Join-Path $run 'tools'
[void][IO.Directory]::CreateDirectory($tools)
$runtime=Join-Path (Resolve-Path -LiteralPath $RuntimeDirectory).Path 'NodePerch.Runtime.dll'
Copy-Item -LiteralPath $runtime -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$compiler=Join-Path $framework 'csc.exe'
$references=@('System.dll','System.Core.dll','System.Data.dll','System.Drawing.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll') | ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$source=Join-Path $PSScriptRoot 'windows_process_icons_tests.cs'
$suite=Join-Path $run 'WindowsProcessIconTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /main:WindowsProcessIconTests "/out:$suite" "/reference:$runtime" $references $source
if($LASTEXITCODE -ne 0){throw 'Icon test compilation failed'}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 "/out:$(Join-Path $tools 'ssh.exe')" '/reference:System.Web.Extensions.dll' (Join-Path $PSScriptRoot 'process_icon_ssh_fixture.cs')
if($LASTEXITCODE -ne 0){throw 'Icon SSH fixture compilation failed'}
$env:NODEPERCH_ICON_FIXTURE=$run
$env:PATH=$tools+';'+$env:PATH
Write-Output "Results: $run"
$arguments=@($run,$compiler,$root)
if($PerformanceScenario){$arguments+=$PerformanceScenario}
& $suite @arguments
if($LASTEXITCODE -ne 0){throw 'Windows process icon verification failed'}
