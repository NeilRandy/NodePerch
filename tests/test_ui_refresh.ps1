param([string]$RuntimeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'artifacts\ui-refresh\runtime'))
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\ui-refresh\checks-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($run)
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$references=@('System.dll','System.Core.dll','System.Data.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll','WPF\UIAutomationTypes.dll','WPF\UIAutomationProvider.dll')|ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$exe=Join-Path $run 'UiRefreshTests.exe'
& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /target:exe /platform:x64 "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" $references (Join-Path $PSScriptRoot 'ui_refresh_tests.cs')
if($LASTEXITCODE -ne 0){throw 'UI refresh test compilation failed'}
& $exe $root $run
if($LASTEXITCODE -ne 0){throw 'UI refresh tests failed'}
