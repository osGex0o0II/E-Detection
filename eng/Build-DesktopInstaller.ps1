param(
    [ValidateSet("win-x64", "win-arm64")]
    [string]$RuntimeIdentifier = "win-x64",

    [string]$SourcePath = "",

    [string]$OutputDirectory = "",

    [string]$UnsafeInstallRootOverride = "",

    [string]$IsccPath = ""
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$isEngLayout = (Split-Path -Leaf $scriptDir) -eq 'eng'
$repoRoot = if ($isEngLayout) {
    Resolve-Path (Join-Path $scriptDir "..")
}
else {
    Resolve-Path (Join-Path $scriptDir "..\..")
}
. (Join-Path $repoRoot "desktop\scripts\DesktopPathSafety.ps1")
$projectPath = Join-Path $repoRoot "desktop\EDetection.Desktop\EDetection.Desktop.csproj"
$installerScript = Join-Path $repoRoot "desktop\installer\E-Detection.Desktop.iss"
$artifactRoot = Join-Path $repoRoot "artifacts\desktop\$RuntimeIdentifier"

if ([string]::IsNullOrWhiteSpace($SourcePath)) {
    $SourcePath = Join-Path $artifactRoot "publish"
}

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = Join-Path $artifactRoot "installer"
}

function Resolve-IsccPath {
    param([string]$RequestedPath)

    if (![string]::IsNullOrWhiteSpace($RequestedPath)) {
        return $RequestedPath
    }

    if (![string]::IsNullOrWhiteSpace($env:ISCC_PATH)) {
        return $env:ISCC_PATH
    }

    # Prefer Inno Setup 7 explicitly.  CI runners can have an Inno Setup 6
    # Chocolatey shim earlier on PATH; the localized script uses Inno 7
    # directives and the built-in ChineseSimplified.isl.
    $localPrograms = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "Programs"
    $candidates = @(
        (Join-Path $localPrograms "Inno Setup 7\ISCC.exe"),
        "C:\Program Files\Inno Setup 7\ISCC.exe",
        "C:\Program Files (x86)\Inno Setup 7\ISCC.exe"
    )

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) {
            return $candidate
        }
    }

    $command = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($null -ne $command) {
        return $command.Source
    }

    $candidates = @(
        (Join-Path $localPrograms "Inno Setup 6\ISCC.exe"),
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
    )

    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) {
            return $candidate
        }
    }

    throw "Inno Setup compiler ISCC.exe was not found. Install Inno Setup 7, or pass -IsccPath."
}

$sourceFull = [System.IO.Path]::GetFullPath((Resolve-Path $SourcePath).Path)
$outputFull = [System.IO.Path]::GetFullPath($OutputDirectory)
$artifactRootFull = [System.IO.Path]::GetFullPath($artifactRoot)

if (!(Test-PathInsideDirectory $outputFull $artifactRootFull)) {
    throw "Refusing to clean installer output outside artifact root: $outputFull"
}

if (!(Test-Path (Join-Path $sourceFull "E-Detection.exe"))) {
    throw "Installer build failed: E-Detection.exe was not found in $sourceFull"
}

if (!(Test-Path $installerScript)) {
    throw "Installer build failed: Inno script was not found at $installerScript"
}

$featureHighlightsPath = Join-Path (Split-Path -Parent $installerScript) "feature-highlights.zh-CN.txt"
if (!(Test-Path $featureHighlightsPath)) {
    throw "Installer build failed: Simplified Chinese feature highlights were not found at $featureHighlightsPath"
}

$featureHighlightsBytes = [System.IO.File]::ReadAllBytes($featureHighlightsPath)
if ($featureHighlightsBytes.Length -lt 3 -or
    $featureHighlightsBytes[0] -ne 0xEF -or
    $featureHighlightsBytes[1] -ne 0xBB -or
    $featureHighlightsBytes[2] -ne 0xBF) {
    throw "Installer build failed: $featureHighlightsPath must be UTF-8 with a BOM so Inno Setup renders Chinese text correctly."
}

$healthScript = Join-Path $sourceFull "Test-DesktopPackageHealth.ps1"
if (!(Test-Path $healthScript)) {
    throw "Installer build failed: Test-DesktopPackageHealth.ps1 was not found in $sourceFull"
}

& $healthScript -PackagePath $sourceFull

$smokeResultsPath = Join-Path $sourceFull "smoke-results"
if (Test-Path $smokeResultsPath) {
    Remove-Item -LiteralPath $smokeResultsPath -Recurse -Force
}

New-Item -ItemType Directory -Force -Path $outputFull | Out-Null
Get-ChildItem -LiteralPath $outputFull -Force | Remove-Item -Recurse -Force

$isccFull = Resolve-IsccPath $IsccPath
if (!(Test-Path $isccFull)) {
    throw "Inno Setup compiler was not found at $isccFull"
}

$isccVersionOutput = (& $isccFull /? 2>&1 | Out-String)
if ($isccVersionOutput -notmatch 'Inno Setup (?<major>\d+)') {
    throw "Could not determine the Inno Setup version from $isccFull. Inno Setup 7 is required."
}
$isccMajorVersion = [int]$Matches['major']
if ($isccMajorVersion -lt 7) {
    throw "Inno Setup 7 is required to build this installer, but $isccFull reports Inno Setup $isccMajorVersion. Install Inno Setup 7 or pass -IsccPath to Inno 7."
}

[xml]$project = Get-Content -Path $projectPath
$appVersion = $project.Project.PropertyGroup.Version | Select-Object -First 1
if ([string]::IsNullOrWhiteSpace($appVersion)) {
    $appVersion = "0.1.0"
}

Write-Host "Using Inno Setup compiler: $isccFull"
Write-Host "Building native installer for $RuntimeIdentifier..."

# Validation tools belong to the CI staging directory only.
$runtimeManifest = Join-Path $outputFull "install-files.txt"
Get-Content -LiteralPath (Join-Path $sourceFull "install-files.txt") |
    Where-Object { $_ -notmatch '\.ps1$' } |
    Set-Content -LiteralPath $runtimeManifest -Encoding utf8BOM

$compilerArguments = @(
    "/DSourceDir=$sourceFull",
    "/DOutputDir=$outputFull",
    "/DAppVersion=$appVersion",
    "/DRuntimeIdentifier=$RuntimeIdentifier"
)

if (![string]::IsNullOrWhiteSpace($UnsafeInstallRootOverride)) {
    $unsafeInstallRootFull = [System.IO.Path]::GetFullPath($UnsafeInstallRootOverride)
    $unsafeInstallRootSegments = $unsafeInstallRootFull.Split(
        [System.IO.Path]::DirectorySeparatorChar,
        [System.StringSplitOptions]::RemoveEmptyEntries)
    $hasInstallerSmokeSegment = $null -ne ($unsafeInstallRootSegments |
        Where-Object {
            [string]::Equals(
                $_,
                "E-Detection-Desktop-InstallerSmoke",
                [System.StringComparison]::OrdinalIgnoreCase)
        } |
        Select-Object -First 1)
    if (-not $hasInstallerSmokeSegment) {
        throw "Refusing to compile installer with unsafe root override outside installer smoke: $unsafeInstallRootFull"
    }

    $compilerArguments += "/DUnsafeInstallRootOverride=$unsafeInstallRootFull"
}

$compilerArguments += $installerScript

try {
    & $isccFull @compilerArguments
}
finally {
    Remove-Item -LiteralPath $runtimeManifest -Force
}

if ($LASTEXITCODE -ne 0) {
    throw "Installer build failed with exit code $LASTEXITCODE."
}

$installerPath = Join-Path $outputFull "E-Detection-Setup.exe"
if (!(Test-Path $installerPath)) {
    throw "Installer build failed: expected installer was not found at $installerPath"
}

Write-Host "Installer output: $installerPath"
