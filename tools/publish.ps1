# Builds a release: runs the tests, publishes the single self-contained ReadyBillReminder.exe, then builds the
# Inno Setup installer and its SHA-256 checksum (the in-app updater verifies it before running the installer).
# Output (in .\dist):
#   ReadyBillReminder.exe                         portable app
#   ReadyBillReminder-Setup-<version>.exe         installer
#   ReadyBillReminder-Setup-<version>.exe.sha256  checksum (versions before 1.7.0 check it; later ones use GitHub's own)
# Installed copies update with the installer, stand-alone copies with ReadyBillReminder.exe: attach all three to the
# GitHub release with these names. -TestInstaller also makes dist\test\ReadyBillReminder-Setup-<version>-TEST.exe, for
# trying updates without touching a real install (see installer\ReadyBillReminder.iss).
# Usage:  powershell -ExecutionPolicy Bypass -File tools\publish.ps1 [-TestInstaller]
param([switch]$TestInstaller)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root "dist"
$project = Join-Path $root "src\BillReminder.App\BillReminder.App.csproj"

[xml]$csproj = Get-Content $project
$version = ($csproj.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ } | Select-Object -First 1)
if (-not $version) { throw "No <Version> found in $project" }
Write-Output "Version $version"

dotnet test (Join-Path $root "tests\BillReminder.Core.Tests\BillReminder.Core.Tests.csproj") -nologo
if ($LASTEXITCODE -ne 0) { throw "Tests failed; not publishing." }

if (Test-Path $dist) { Remove-Item (Join-Path $dist "*") -Force -Recurse }
dotnet publish $project `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -o $dist -nologo
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

$iscc = @(
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 (ISCC.exe) not found. Install it from https://jrsoftware.org/isdl.php" }

& $iscc "/DAppVersion=$version" (Join-Path $root "installer\ReadyBillReminder.iss") | Out-Host
if ($LASTEXITCODE -ne 0) { throw "Building the installer failed." }
if ($TestInstaller) {
    & $iscc "/DAppVersion=$version" /DTestBuild "/O$(Join-Path $dist 'test')" (Join-Path $root "installer\ReadyBillReminder.iss") | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "Building the test installer failed." }
}

$setup = Join-Path $dist "ReadyBillReminder-Setup-$version.exe"
$hash = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLowerInvariant()
Set-Content -Path "$setup.sha256" -Value "$hash  $(Split-Path $setup -Leaf)" -Encoding ascii -NoNewline

Get-ChildItem $dist | Select-Object Name, @{ n = "SizeMB"; e = { [math]::Round($_.Length / 1MB, 1) } }
