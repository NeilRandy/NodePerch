param()
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\windows-message\input-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($run)
$exe=Join-Path $run 'WindowsInputTests.exe'
$compiler=Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
& $compiler /nologo /target:exe /codepage:65001 "/out:$exe" (Join-Path $root 'src\Remote\collaboration_input.cs') (Join-Path $PSScriptRoot 'windows_input_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Input test compilation failed'}
$info=[Diagnostics.ProcessStartInfo]::new($exe);$info.UseShellExecute=$false;$info.CreateNoWindow=$true;$info.RedirectStandardOutput=$true;$info.RedirectStandardError=$true
$process=[Diagnostics.Process]::Start($info);$stdout=$process.StandardOutput.ReadToEndAsync();$stderr=$process.StandardError.ReadToEndAsync()
if(-not $process.WaitForExit(15000)){$process.Kill();throw 'Input test timed out'}
$stdout.Result;$stderr.Result
$code=$process.ExitCode;$process.Dispose();if($code -ne 0){throw 'Input tests failed'}
