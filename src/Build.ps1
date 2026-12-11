$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot 'bin'
[IO.Directory]::CreateDirectory($output) | Out-Null
$compiler = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @('GameAudioGuard.cs','AudioGuardWindow.cs','SharedWindowsBluetooth.cs') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$manifest = Join-Path $PSScriptRoot 'GameAudioGuard.manifest'
$icon = Join-Path $PSScriptRoot 'GameAudioGuard.ico'
& $compiler /nologo /warnaserror+ /codepage:65001 /optimize+ /platform:x64 /target:winexe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:Microsoft.CSharp.dll "/win32icon:$icon" "/win32manifest:$manifest" "/out:$output\GameAudioGuard.exe" @sources
if ($LASTEXITCODE -ne 0) { throw "C# compiler failed ($LASTEXITCODE)" }
