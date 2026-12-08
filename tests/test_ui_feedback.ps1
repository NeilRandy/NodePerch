param([string]$RuntimeDirectory=(Join-Path (Split-Path $PSScriptRoot) 'artifacts\collaboration-preview\polish-runtime'),[switch]$NarrowTitleOnly)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\collaboration-preview\feedback-checks-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($run)
Copy-Item -LiteralPath (Join-Path $RuntimeDirectory 'NodePerch.Runtime.dll') -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$references=@('System.dll','System.Core.dll','System.Data.dll','System.Xml.dll','System.Xaml.dll','System.Web.Extensions.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')|ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$exe=Join-Path $run 'UiFeedbackTests.exe'
& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /target:exe /platform:x64 "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" $references (Join-Path $PSScriptRoot 'ui_feedback_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Feedback test compilation failed'}
if($NarrowTitleOnly){& $exe $root $run 'narrow-title'}else{& $exe $root $run}
if($LASTEXITCODE -ne 0){throw 'Feedback tests failed'}
