param([string]$RuntimeDirectory=(Split-Path $PSScriptRoot))
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$compiler=Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
$fixture=Join-Path $root ('artifacts\native-client\ssh-'+[Guid]::NewGuid().ToString('N'))
$fake=Join-Path $fixture 'tools';[void][IO.Directory]::CreateDirectory($fake)
& $compiler /nologo /codepage:65001 /target:exe "/out:$(Join-Path $fake 'ssh.exe')" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'fake_ssh.cs')
if($LASTEXITCODE -ne 0){throw 'Fake SSH compilation failed'}
$run=Join-Path $root ('artifacts\native-client\runner-'+[Guid]::NewGuid().ToString('N'));[void][IO.Directory]::CreateDirectory($run);Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$out=Join-Path $run 'NativeSshTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 "/out:$out" "/reference:$(Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll')" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'native_ssh_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Native SSH test compilation failed'}
& $out $root $fake (Join-Path $fixture 'data')
if($LASTEXITCODE -ne 0){throw 'Native SSH checks failed'}
