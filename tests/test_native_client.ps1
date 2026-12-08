param([string]$RuntimeDirectory=(Split-Path $PSScriptRoot))
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$compiler=Join-Path $framework 'csc.exe'
$run=Join-Path $root ('artifacts\native-client\runner-'+[Guid]::NewGuid().ToString('N'));[void][IO.Directory]::CreateDirectory($run);Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$out=Join-Path $run 'NativeTests.exe'
$references=@('System.dll','System.Core.dll','System.Data.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll') | ForEach-Object {'/reference:'+(Join-Path $framework $_)}
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 "/out:$out" "/reference:$(Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll')" $references (Join-Path $PSScriptRoot 'native_client_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Native test compilation failed'}
& $out $root (Join-Path $root ('artifacts\native-client\checks-'+[Guid]::NewGuid().ToString('N')))
if($LASTEXITCODE -ne 0){throw 'Native client checks failed'}
