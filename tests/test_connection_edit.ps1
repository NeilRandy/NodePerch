param([string]$RuntimeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'artifacts\connection-edit\runtime'))
$ErrorActionPreference='Stop';$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\connection-edit\checks-'+[Guid]::NewGuid().ToString('N'))
$fake=Join-Path $run 'tools';[void][IO.Directory]::CreateDirectory($fake)
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory();$compiler=Join-Path $framework 'csc.exe'
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $fake
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 "/out:$(Join-Path $fake 'ssh.exe')" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" /reference:System.Core.dll (Join-Path $PSScriptRoot 'config_ssh.cs')
if($LASTEXITCODE -ne 0){throw 'Configuration fixture compilation failed'}
$refs=@('System.dll','System.Core.dll','System.Data.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')|ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$exe=Join-Path $run 'ConnectionEditTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 /main:ConnectionEditTests "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" $refs (Join-Path $PSScriptRoot 'native_client_tests.cs') (Join-Path $PSScriptRoot 'connection_edit_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Connection edit test compilation failed'}
$env:NODEPERCH_REAL_SSH=(Get-Command ssh.exe).Source;$env:NODEPERCH_TEST_CONFIG=Join-Path $run 'config';$env:PATH=$fake+';'+$env:PATH
& $exe $root $run
if($LASTEXITCODE -ne 0){throw 'Connection edit checks failed'}
Write-Output "Screenshots: $run"
