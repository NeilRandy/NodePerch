param([string]$RuntimeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'artifacts\collaboration-preview\runtime'),[string]$Python)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
if(-not $Python -or -not (Test-Path -LiteralPath $Python)){throw 'Supply a project Python environment with -Python.'}
$run=Join-Path $root ('artifacts\collaboration-preview\transport-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory((Join-Path $run 'tools'))
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory();$compiler=Join-Path $framework 'csc.exe'
& $compiler /nologo /codepage:65001 /target:exe "/out:$(Join-Path $run 'tools\ssh.exe')" /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'fake_collaboration_ssh.cs')
if($LASTEXITCODE -ne 0){throw 'Fixture compilation failed'}
$references=@('System.dll','System.Core.dll','System.Data.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')|ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$exe=Join-Path $run 'CollaborationTransportTests.exe'
& $compiler /nologo /codepage:65001 /target:exe /platform:x64 "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" $references (Join-Path $PSScriptRoot 'collaboration_transport_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Transport test compilation failed'}
$env:NODEPERCH_COOP_FIXTURE=$run;$env:NODEPERCH_COOP_PYTHON=[IO.Path]::GetFullPath($Python);$env:NODEPERCH_COOP_LINUX=Join-Path $PSScriptRoot 'local_linux_bridge.py';$env:PATH=(Join-Path $run 'tools')+';'+$env:PATH
& $exe $run
if($LASTEXITCODE -ne 0){throw 'Collaboration transport tests failed'}
