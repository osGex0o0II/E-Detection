#requires -Version 7.4
[CmdletBinding()]
param(
    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

# File limits, project references and WinUI boundaries run in ArchitectureTests.
$legacy = @(git ls-files build/E-Detection)
if ($LASTEXITCODE -ne 0 -or $legacy.Count -gt 0) {
    throw "Cannot confirm removal of legacy PyInstaller output."
}
if (!$NoBuild) {
    dotnet build desktop/EDetection.Desktop.slnx -c Debug
    if ($LASTEXITCODE) { throw "Desktop build failed." }
}
dotnet test desktop/EDetection.Tests/EDetection.Tests.csproj -c Debug --no-build
if ($LASTEXITCODE) { throw "Architecture or regression tests failed." }
