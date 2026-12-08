#requires -Version 5.1
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
if ($PSEdition -ne 'Desktop' -or -not [Environment]::Is64BitProcess) {
    throw 'Run this script in 64-bit Windows PowerShell 5.1.'
}

$framework = [Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$project = Join-Path $PSScriptRoot 'NodePerch.Runtime.csproj'
$output = Join-Path $PSScriptRoot 'artifacts\build\bin'
$runtime = Join-Path $output 'NodePerch.Runtime.dll'
$launcher = Join-Path $output 'NodePerch.exe'
$icon = Join-Path $PSScriptRoot 'assets\app.ico'

& (Join-Path $framework 'MSBuild.exe') $project /nologo /verbosity:minimal /target:Build /property:Configuration=Release
if ($LASTEXITCODE -ne 0) { throw 'Failed to build the WPF runtime.' }

& (Join-Path $framework 'csc.exe') /nologo /codepage:65001 /target:winexe /platform:x64 /optimize+ "/out:$launcher" "/win32icon:$icon" "/reference:$runtime" /reference:System.Windows.Forms.dll (Join-Path $PSScriptRoot 'src\App\launcher.cs') (Join-Path $PSScriptRoot 'src\App\assembly_info.cs')
if ($LASTEXITCODE -ne 0) { throw 'Failed to build the launcher.' }

$assetDirectory = Join-Path $output 'assets'
[void][IO.Directory]::CreateDirectory($assetDirectory)
[IO.File]::Copy($icon, (Join-Path $assetDirectory 'app.ico'), $true)
Write-Output $launcher
