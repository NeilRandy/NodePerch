param([string]$RuntimeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'artifacts\focus-fix\runtime'))
$ErrorActionPreference='Stop';$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\focus-fix\checks-'+[Guid]::NewGuid().ToString('N'));[void][IO.Directory]::CreateDirectory($run)
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$references=@('System.dll','System.Core.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')|ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$exe=Join-Path $run 'UiFocusTests.exe'
& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /target:exe /platform:x64 "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" $references (Join-Path $PSScriptRoot 'ui_focus_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Focus test compilation failed'}
& $exe
if($LASTEXITCODE -ne 0){throw 'Focus tests failed'}
