<#
.SYNOPSIS
    Builds the distributable artifacts for the XAU WinUI front end: a self-contained
    publish folder, a .zip of it, and (when Inno Setup is available) a per-user installer.

.DESCRIPTION
    The WinUI app is unpackaged and self-contained, so "installing" it is really just
    laying the publish folder down somewhere and making a shortcut. This script:

      1. Reads the version from XAU.WinUI.csproj (<Version>).
      2. Publishes XAU.WinUI in the chosen configuration (dotnet publish).
      3. Zips the publish folder  -> dist\XAU.WinUI-<ver>-win-x64.zip
      4. If ISCC.exe (Inno Setup) is found, compiles the installer
                                   -> dist\XAU.WinUI-Setup-<ver>.exe

    Everything lands in the repo-root dist\ folder, which is gitignored.

    This does NOT publish a GitHub release or touch the WPF app's release pipeline.

.PARAMETER Configuration
    Build configuration to publish. Default: Release.

.PARAMETER NoPublish
    Skip the dotnet publish step and package whatever is already in the publish folder.

.PARAMETER SkipZip
    Don't produce the .zip (installer only).

.PARAMETER SkipInstaller
    Don't produce the installer (zip only), even if Inno Setup is installed.

.EXAMPLE
    pwsh XAU.WinUI\Packaging\build-installer.ps1
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [switch]$NoPublish,
    [switch]$SkipZip,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'

# --- paths -----------------------------------------------------------------
$packagingDir = Split-Path -Parent $MyInvocation.MyCommand.Path   # ...\XAU.WinUI\Packaging
$projectDir   = Split-Path -Parent $packagingDir                  # ...\XAU.WinUI
$repoRoot     = Split-Path -Parent $projectDir                    # repo root
$csproj       = Join-Path $projectDir 'XAU.WinUI.csproj'
$issScript    = Join-Path $packagingDir 'XAU.WinUI.iss'
$distDir      = Join-Path $repoRoot 'dist'
$publishDir   = Join-Path $projectDir "bin\$Configuration\net9.0-windows10.0.19041.0\win-x64\publish"

if (-not (Test-Path $csproj)) { throw "Can't find $csproj" }

# --- version from the csproj ----------------------------------------------
[xml]$proj = Get-Content $csproj
$version = ($proj.Project.PropertyGroup.Version | Where-Object { $_ }) | Select-Object -First 1
if (-not $version) { throw "No <Version> in $csproj" }
$version = "$version".Trim()
Write-Host "XAU.WinUI version $version" -ForegroundColor Cyan

# --- publish ---------------------------------------------------------------
if (-not $NoPublish) {
    Write-Host "Publishing ($Configuration)..." -ForegroundColor Cyan
    # The csproj already sets self-contained + win-x64, so no extra flags are needed.
    & dotnet publish $csproj -c $Configuration
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }
}

$exe = Join-Path $publishDir 'XAU.WinUI.exe'
if (-not (Test-Path $exe)) {
    throw "Publish output not found at $publishDir. Run without -NoPublish first."
}

New-Item -ItemType Directory -Force -Path $distDir | Out-Null

# --- zip -------------------------------------------------------------------
if (-not $SkipZip) {
    $zipPath = Join-Path $distDir "XAU.WinUI-$version-win-x64.zip"
    Write-Host "Zipping -> $zipPath" -ForegroundColor Cyan
    if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
    Compress-Archive -Path (Join-Path $publishDir '*') -DestinationPath $zipPath
    Write-Host ("  {0:N1} MB" -f ((Get-Item $zipPath).Length / 1MB)) -ForegroundColor DarkGray
}

# --- installer (Inno Setup) ------------------------------------------------
if (-not $SkipInstaller) {
    $iscc = Get-Command 'iscc' -ErrorAction SilentlyContinue
    if (-not $iscc) {
        foreach ($candidate in @(
            "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
            "${env:ProgramFiles}\Inno Setup 6\ISCC.exe",
            "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe")) {
            if ($candidate -and (Test-Path $candidate)) { $iscc = $candidate; break }
        }
    } else {
        $iscc = $iscc.Source
    }

    if (-not $iscc) {
        Write-Warning "Inno Setup (ISCC.exe) not found - skipping the installer, keeping the .zip."
        Write-Warning "Install it with:  winget install JRSoftware.InnoSetup   (or  choco install innosetup -y)"
    } else {
        Write-Host "Building installer with $iscc" -ForegroundColor Cyan
        & "$iscc" `
            "/DMyAppVersion=$version" `
            "/DPublishDir=$publishDir" `
            "/DOutputDir=$distDir" `
            "$issScript"
        if ($LASTEXITCODE -ne 0) { throw "ISCC failed ($LASTEXITCODE)" }
        Write-Host "Installer -> $(Join-Path $distDir "XAU.WinUI-Setup-$version.exe")" -ForegroundColor Green
    }
}

Write-Host "Done. Artifacts in $distDir" -ForegroundColor Green
Get-ChildItem $distDir -File | Select-Object Name, @{N='MB';E={ '{0:N1}' -f ($_.Length/1MB) }} | Format-Table -AutoSize
