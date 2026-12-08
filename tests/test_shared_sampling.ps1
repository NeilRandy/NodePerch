param([string]$RuntimeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'artifacts\shared-sampling\runtime'))
$ErrorActionPreference='Stop';$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\shared-sampling\checks-'+[Guid]::NewGuid().ToString('N'));[void][IO.Directory]::CreateDirectory($run)
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory();$exe=Join-Path $run 'SharedSamplingTests.exe'
& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /target:exe /platform:x64 "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" /reference:System.Core.dll /reference:System.Web.Extensions.dll (Join-Path $PSScriptRoot 'shared_sampling_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Shared sampling tests compilation failed'}
& $exe $root $run
if($LASTEXITCODE -ne 0){throw 'Shared sampling checks failed'}
