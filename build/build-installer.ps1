<#
.SYNOPSIS
  Runs the tests, publishes SnackPOS (self-contained, single .exe), then packs a Velopack release.

.OUTPUTS
  artifacts\publish\SnackPOS.exe           - the standalone app
  dist\releases\SnackPOS-win-Setup.exe      - the installer to give to the shop (one click, no admin prompt)
  dist\releases\*.nupkg, releases.win.json  - update files; upload them to a GitHub Release (see README)

.PARAMETER DownloadPrevious
  First downloads the latest release from GitHub so Velopack can build a small "delta" update.
  Needs the repo to be public. Without it, updates are full downloads (still works, just bigger).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File build\build-installer.ps1
  powershell -ExecutionPolicy Bypass -File build\build-installer.ps1 -SkipTests -DownloadPrevious
#>
param(
    [switch]$SkipTests,
    [switch]$DownloadPrevious
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$packId = 'SnackPOS'   # NEVER change: it is the install folder name and how updates find the app.
$repoUrl = 'https://github.com/Kairukai/POSSystem'

# Version comes from Directory.Build.props (single source of truth).
[xml]$props = Get-Content (Join-Path $root 'Directory.Build.props')
$version = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
Write-Host "== SnackPOS $version ==" -ForegroundColor Cyan

if (-not $SkipTests) {
    Write-Host "-- Running tests" -ForegroundColor Cyan
    dotnet test SnackPOS.sln -c Release
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

$publishDir = Join-Path $root 'artifacts\publish'
if (Test-Path $publishDir) { Remove-Item -Recurse -Force $publishDir }

Write-Host "-- Publishing" -ForegroundColor Cyan
dotnet publish src\SnackPOS.App\SnackPOS.App.csproj -c Release -o $publishDir
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

Write-Host "-- Restoring vpk (Velopack CLI, pinned in dotnet-tools.json)" -ForegroundColor Cyan
dotnet tool restore
if ($LASTEXITCODE -ne 0) { throw "dotnet tool restore failed." }

$releaseDir = Join-Path $root 'dist\releases'
New-Item -ItemType Directory -Force $releaseDir | Out-Null

if ($DownloadPrevious) {
    Write-Host "-- Downloading previous release (for delta updates)" -ForegroundColor Cyan
    dotnet vpk download github --repoUrl $repoUrl -o $releaseDir
    if ($LASTEXITCODE -ne 0) { Write-Warning "Couldn't download the previous release; continuing with a full package." }
}

Write-Host "-- Packing Velopack release" -ForegroundColor Cyan
dotnet vpk pack --packId $packId --packVersion $version --packDir $publishDir --mainExe SnackPOS.exe --runtime win-x64 `
    --packTitle 'SnackPOS' --packAuthors 'SnackPOS' -o $releaseDir
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed." }

$setup = Join-Path $releaseDir "$packId-win-Setup.exe"
Write-Host "`nDone: $setup" -ForegroundColor Green
Write-Host "To publish this as an update, see 'Releasing an update' in README.md." -ForegroundColor Green
