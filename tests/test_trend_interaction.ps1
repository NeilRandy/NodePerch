param([string]$RuntimeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'artifacts\chart-hover\runtime'))
$ErrorActionPreference='Stop';$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\chart-hover\checks-'+[Guid]::NewGuid().ToString('N'));[void][IO.Directory]::CreateDirectory($run)
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory();$exe=Join-Path $run 'TrendInteractionTests.exe'
$references=@('System.dll','System.Core.dll','System.Data.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')|ForEach-Object {'/reference:'+(Join-Path $framework $_)}
& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /target:exe /platform:x64 "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" $references (Join-Path $PSScriptRoot 'trend_interaction_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Chart test compilation failed'}
& $exe $root $run
if($LASTEXITCODE -ne 0){throw 'Chart interaction checks failed'}
