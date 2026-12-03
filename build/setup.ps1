# Builds the UI, publishes the app and compiles the Inno Setup installer into artifacts\PCCleaner-Setup-<version>.exe.
# Usage: powershell -ExecutionPolicy Bypass -File build\setup.ps1 [-IsccPath <path to ISCC.exe>]
param(
    [string]$IsccPath
)

$ErrorActionPreference = 'Stop'

function Stop-Build([string]$Message) {
    Write-Host $Message -ForegroundColor Red
    exit 1
}

function Assert-ExitCode([string]$Step) {
    if ($LASTEXITCODE -ne 0) {
        Stop-Build "$Step başarısız oldu (çıkış kodu $LASTEXITCODE)."
    }
}

$root = Split-Path -Parent $PSScriptRoot

# Version comes from the app project so the setup and the exe always agree.
[xml]$csproj = Get-Content -Raw -LiteralPath (Join-Path $root 'src\PcCleaner.App\PcCleaner.App.csproj')
$versionNode = $csproj.SelectSingleNode('/Project/PropertyGroup/Version')
if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
    Stop-Build 'PcCleaner.App.csproj içinde <Version> bulunamadı.'
}
$version = $versionNode.InnerText.Trim()

# Resolve ISCC.exe before the slow steps so a missing compiler fails fast.
if ($IsccPath) {
    $candidates = @($IsccPath)
} else {
    $candidates = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
    )
}
$iscc = $candidates | Where-Object { Test-Path -LiteralPath $_ -PathType Leaf } | Select-Object -First 1
if (-not $iscc) {
    Stop-Build ("Inno Setup derleyicisi (ISCC.exe) bulunamadı. Kurmak için: " +
        "winget install --id JRSoftware.InnoSetup -e --scope user (ya da -IsccPath ile yolunu verin).")
}

Write-Host "PC Cleaner $version setup'ı derleniyor..."

& npm --prefix (Join-Path $root 'ui') run build
Assert-ExitCode 'Arayüz derlemesi (npm run build)'

$publishDir = Join-Path $root 'artifacts\publish'
if (Test-Path -LiteralPath $publishDir) {
    Remove-Item -LiteralPath $publishDir -Recurse -Force
}

# win-x64 puts the native WebView2Loader.dll and e_sqlite3.dll beside the exe instead of a runtimes\ tree.
# Self-contained (R25): the .NET runtime is installed with the app in Program Files, so DOTNET_ROOT* in the user's
# environment cannot point an elevated copy at another runtime, and no Desktop Runtime prerequisite is needed.
# No trimming (WPF and WebView2 break) and no single-file: the plain folder is what the installer copies.
& dotnet publish (Join-Path $root 'src\PcCleaner.App') -c Release -r win-x64 --self-contained true -o $publishDir
Assert-ExitCode 'dotnet publish'

& $iscc "/DMyAppVersion=$version" (Join-Path $root 'installer\PCCleaner.iss')
Assert-ExitCode 'Inno Setup derlemesi (ISCC)'

$setupPath = Join-Path $root "artifacts\PCCleaner-Setup-$version.exe"
if (-not (Test-Path -LiteralPath $setupPath -PathType Leaf)) {
    Stop-Build "Setup dosyası oluşmadı: $setupPath"
}
Write-Host "Setup hazır: $setupPath" -ForegroundColor Green
