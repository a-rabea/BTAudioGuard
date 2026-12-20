param(
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$binDir = Join-Path $root "bin"

if (-not (Test-Path $csc)) {
    throw "Built-in .NET Framework 4.8 csc.exe not found at: $csc"
}
if (-not (Test-Path $binDir)) {
    New-Item -ItemType Directory -Path $binDir -Force | Out-Null
}

$coreSources = @(
    (Join-Path $root "src\Models.cs"),
    (Join-Path $root "src\ConfigAndState.cs"),
    (Join-Path $root "src\CoreAudioInterop.cs"),
    (Join-Path $root "src\FxSoundBackend.cs"),
    (Join-Path $root "src\GuardEngine.cs")
)

$appSources = $coreSources + @(
    (Join-Path $root "src\SettingsForm.cs"),
    (Join-Path $root "src\TrayAppContext.cs"),
    (Join-Path $root "src\Program.cs")
)

$appExe = Join-Path $binDir "BTAudioGuard.exe"
Write-Host "=== Compiling BTAudioGuard.exe (x64 winexe, C# 5 / .NET 4.8) ==="
& $csc /nologo /target:winexe /platform:x64 /optimize+ /warn:4 `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Web.Extensions.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Drawing.dll `
    ("/out:" + $appExe) `
    $appSources
if ($LASTEXITCODE -ne 0) {
    throw "BTAudioGuard.exe compilation failed (exit $LASTEXITCODE)."
}

$bytes = [System.IO.File]::ReadAllBytes($appExe)
$peOffset = [BitConverter]::ToInt32($bytes, 0x3C)
$subsystem = [BitConverter]::ToUInt16($bytes, $peOffset + 24 + 68)
$fi = Get-Item $appExe
Write-Host ("Built: {0} ({1} bytes, PE Subsystem={2})" -f $appExe, $fi.Length, $subsystem)

$testSources = $appSources[0..6] + @((Join-Path $root "tests\SelfTests.cs"))
$testExe = Join-Path $binDir "BTAudioGuard.Tests.exe"
Write-Host "=== Compiling BTAudioGuard.Tests.exe ==="
& $csc /nologo /target:exe /platform:x64 /optimize+ /warn:4 `
    /reference:System.dll `
    /reference:System.Core.dll `
    /reference:System.Web.Extensions.dll `
    /reference:System.Windows.Forms.dll `
    /reference:System.Drawing.dll `
    ("/out:" + $testExe) `
    $testSources
if ($LASTEXITCODE -ne 0) {
    throw "BTAudioGuard.Tests.exe compilation failed (exit $LASTEXITCODE)."
}

if (-not $SkipTests) {
    Write-Host "=== Running Self-Tests ==="
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw "One or more self-tests failed (exit $LASTEXITCODE)."
    }
}
