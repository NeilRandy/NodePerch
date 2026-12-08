param([Parameter(Mandatory=$true)][string]$RuntimeDirectory)
$ErrorActionPreference='Stop'
$runtime=(Resolve-Path -LiteralPath $RuntimeDirectory).Path
$root=Split-Path $PSScriptRoot
$run=Join-Path $root ('artifacts\sidebar-order-trial\qa\'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($run)
Copy-Item -LiteralPath (Join-Path $runtime 'NodePerch.Runtime.dll') -Destination $run
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$refs=@('System.dll','System.Core.dll','System.Xaml.dll','WPF\WindowsBase.dll','WPF\PresentationCore.dll','WPF\PresentationFramework.dll')|ForEach-Object {'/reference:'+(Join-Path $framework $_)}
$exe=Join-Path $run 'SidebarOrderTests.exe'
& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /platform:x64 "/out:$exe" "/reference:$(Join-Path $run 'NodePerch.Runtime.dll')" $refs (Join-Path $PSScriptRoot 'sidebar_order_tests.cs')
if($LASTEXITCODE -ne 0){throw 'Order fixture compilation failed'}
& $exe $runtime $run
if($LASTEXITCODE -ne 0){throw 'Sidebar order tests failed'}
