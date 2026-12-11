param([switch]$Quality, [switch]$Tests, [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'))
$ErrorActionPreference = 'Stop'
[IO.Directory]::CreateDirectory($OutputDirectory) | Out-Null
$outputPath = (Resolve-Path -LiteralPath $OutputDirectory).Path
$framework = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
$compiler = Join-Path $framework 'csc.exe'
$sources = @('GameAudioGuard.cs','GuardEngine.cs','GuardApp.cs','FluentTheme.cs','SharedWindowsBluetooth.cs','QualityCapture.cs') |
    ForEach-Object { Join-Path $PSScriptRoot $_ }
$options = @('/nologo','/warnaserror+','/codepage:65001','/optimize+','/platform:x64',
    '/reference:System.Windows.Forms.dll','/reference:System.Drawing.dll','/reference:Microsoft.CSharp.dll','/reference:System.Xaml.dll')
foreach ($assembly in @('WindowsBase','PresentationCore','PresentationFramework')) {
    $options += "/reference:$(Join-Path $framework "WPF\$assembly.dll")"
}
$options += "/resource:$(Join-Path $PSScriptRoot 'Window.xaml'),Window.xaml"
$options += "/win32icon:$(Join-Path $PSScriptRoot 'GameAudioGuard.ico')"
if ($Quality -or $Tests) { $options += '/define:INTERNAL_TEST' }
if ($Tests) {
    $sources += (Join-Path $PSScriptRoot 'GuardTests.cs')
    $options += '/main:GuardTests'
    $name = 'GameAudioGuard.Tests.exe'
} else {
    $options += '/target:winexe'
    $manifest = Join-Path $PSScriptRoot 'GameAudioGuard.manifest'
    $name = 'GameAudioGuard.exe'
    if ($Quality) {
        $name = 'GameAudioGuard.QA.exe'
        $qaManifest = Join-Path $outputPath 'qa.manifest'
        (Get-Content -LiteralPath $manifest -Raw).Replace('requireAdministrator','asInvoker') |
            Set-Content -LiteralPath $qaManifest -Encoding UTF8
        $manifest = $qaManifest
    }
    $options += "/win32manifest:$manifest"
}
& $compiler @options "/out:$(Join-Path $outputPath $name)" @sources
if ($LASTEXITCODE -ne 0) { throw "C# compiler failed ($LASTEXITCODE)" }
