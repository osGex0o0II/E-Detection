[CmdletBinding()]
param(
    [string]$WorkflowPath = "",
    [string]$PublishScriptPath = "",
    [string]$BuildInstallerScriptPath = "",
    [string]$InstallerSmokeScriptPath = "",
    [string]$NativeBackendSmokeScriptPath = "",
    [string]$PackageHealthFixtureScriptPath = "",
    [string]$PathSafetyScriptPath = "",
    [string]$ScriptSafetySmokeScriptPath = "",
    [string]$InstallScriptPath = "",
    [string]$UninstallScriptPath = "",
    [string]$DesktopProjectPath = "",
    [string]$RootReadmePath = "",
    [string]$DesktopReadmePath = "",
    [string]$MigrationDocumentPath = "",
    [string]$MainViewModelPath = "",
    [string]$ChangelogPath = "",
    [string]$PackageHealthScriptPath = "",
    [string]$InstallerScriptPath = "",
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"
$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptDir "..")
$deliveryScriptDir = Join-Path $repoRoot "desktop\scripts"

if ([string]::IsNullOrWhiteSpace($WorkflowPath)) { $WorkflowPath = Join-Path $repoRoot ".github\workflows\desktop.yml" }
if ([string]::IsNullOrWhiteSpace($PublishScriptPath)) { $PublishScriptPath = Join-Path $scriptDir "Publish-Desktop.ps1" }
if ([string]::IsNullOrWhiteSpace($BuildInstallerScriptPath)) { $BuildInstallerScriptPath = Join-Path $scriptDir "Build-DesktopInstaller.ps1" }
if ([string]::IsNullOrWhiteSpace($InstallerSmokeScriptPath)) { $InstallerSmokeScriptPath = Join-Path $scriptDir "Test-DesktopInstallerSmoke.ps1" }
if ([string]::IsNullOrWhiteSpace($NativeBackendSmokeScriptPath)) { $NativeBackendSmokeScriptPath = Join-Path $scriptDir "Test-DesktopNativeBackendSmoke.ps1" }
if ([string]::IsNullOrWhiteSpace($PackageHealthFixtureScriptPath)) { $PackageHealthFixtureScriptPath = Join-Path $scriptDir "Test-DesktopPackageHealthFixture.ps1" }
if ([string]::IsNullOrWhiteSpace($PathSafetyScriptPath)) { $PathSafetyScriptPath = Join-Path $deliveryScriptDir "DesktopPathSafety.ps1" }
if ([string]::IsNullOrWhiteSpace($ScriptSafetySmokeScriptPath)) { $ScriptSafetySmokeScriptPath = Join-Path $deliveryScriptDir "Test-DesktopScriptSafetySmoke.ps1" }
if ([string]::IsNullOrWhiteSpace($InstallScriptPath)) { $InstallScriptPath = Join-Path $deliveryScriptDir "Install-Desktop.ps1" }
if ([string]::IsNullOrWhiteSpace($UninstallScriptPath)) { $UninstallScriptPath = Join-Path $deliveryScriptDir "Uninstall-Desktop.ps1" }
if ([string]::IsNullOrWhiteSpace($DesktopProjectPath)) { $DesktopProjectPath = Join-Path $repoRoot "desktop\EDetection.Desktop\EDetection.Desktop.csproj" }
if ([string]::IsNullOrWhiteSpace($RootReadmePath)) { $RootReadmePath = Join-Path $repoRoot "README.md" }
if ([string]::IsNullOrWhiteSpace($DesktopReadmePath)) { $DesktopReadmePath = Join-Path $repoRoot "desktop\README.md" }
if ([string]::IsNullOrWhiteSpace($MigrationDocumentPath)) { $MigrationDocumentPath = Join-Path $repoRoot "docs\history\native-backend-migration.md" }
if ([string]::IsNullOrWhiteSpace($MainViewModelPath)) { $MainViewModelPath = Join-Path $repoRoot "desktop\EDetection.Desktop\ViewModels\MainViewModel.cs" }
if ([string]::IsNullOrWhiteSpace($ChangelogPath)) { $ChangelogPath = Join-Path $repoRoot "docs\CHANGELOG.md" }
if ([string]::IsNullOrWhiteSpace($PackageHealthScriptPath)) { $PackageHealthScriptPath = Join-Path $deliveryScriptDir "Test-DesktopPackageHealth.ps1" }
if ([string]::IsNullOrWhiteSpace($InstallerScriptPath)) { $InstallerScriptPath = Join-Path $repoRoot "desktop\installer\E-Detection.Desktop.iss" }

function Get-Text([string]$Path) {
    return Get-Content -LiteralPath ([System.IO.Path]::GetFullPath((Resolve-Path $Path).Path)) -Raw
}

function Assert-Contains([string]$Text, [string]$Expected, [string]$Message) {
    if ($Text.IndexOf($Expected, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "Release posture check failed: $Message"
    }
}

function Assert-NotContains([string]$Text, [string]$Unexpected, [string]$Message) {
    if ($Text.IndexOf($Unexpected, [System.StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "Release posture check failed: $Message"
    }
}

function Get-WorkflowStepBody([string]$Workflow, [string]$StepName) {
    $lines = $Workflow -split "\r?\n"
    $start = -1
    $indent = 0
    for ($i = 0; $i -lt $lines.Count; $i++) {
        $pattern = '^(?<indent>\s*)- name:\s*' + [regex]::Escape($StepName) + '\s*$'
        if ($lines[$i] -match $pattern) {
            $start = $i
            $indent = $Matches['indent'].Length
            break
        }
    }

    if ($start -lt 0) {
        return $null
    }

    $body = [System.Collections.Generic.List[string]]::new()
    for ($i = $start + 1; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ([string]::IsNullOrWhiteSpace($line)) {
            $body.Add($line)
            continue
        }

        $lineIndent = $line.Length - $line.TrimStart().Length
        if ($lineIndent -le $indent -and $line.TrimStart().StartsWith('- ')) {
            break
        }
        if ($lineIndent -le $indent -and $line.TrimStart() -match '^[A-Za-z][^:]*:') {
            break
        }
        $body.Add($line)
    }

    return ($body -join "`n")
}

function Assert-StepContains([string]$Workflow, [string]$StepName, [string]$Expected, [string]$Message) {
    $stepBody = Get-WorkflowStepBody $Workflow $StepName
    if ($null -eq $stepBody) {
        throw "Release posture check failed: workflow step '$StepName' was not found."
    }
    Assert-Contains $stepBody $Expected $Message
}

function Get-WorkflowJobBody([string]$Workflow, [string]$JobName) {
    $lines = $Workflow -split "\r?\n"
    $start = -1
    for ($i = 0; $i -lt $lines.Count; $i++) {
        if ($lines[$i] -match ('^  ' + [regex]::Escape($JobName) + ':\s*$')) {
            $start = $i
            break
        }
    }

    if ($start -lt 0) {
        return $null
    }

    $body = [System.Collections.Generic.List[string]]::new()
    for ($i = $start + 1; $i -lt $lines.Count; $i++) {
        $line = $lines[$i]
        if ($line -match '^  [A-Za-z][^:]*:\s*$') {
            break
        }
        $body.Add($line)
    }

    return ($body -join "`n")
}

$workflow = Get-Text $WorkflowPath
$publish = Get-Text $PublishScriptPath
$buildInstaller = Get-Text $BuildInstallerScriptPath
$installerSmoke = Get-Text $InstallerSmokeScriptPath
$nativeBackendSmoke = Get-Text $NativeBackendSmokeScriptPath
$packageHealthFixture = Get-Text $PackageHealthFixtureScriptPath
$pathSafety = Get-Text $PathSafetyScriptPath
$scriptSafetySmoke = Get-Text $ScriptSafetySmokeScriptPath
$install = Get-Text $InstallScriptPath
$uninstall = Get-Text $UninstallScriptPath
$desktopProject = Get-Text $DesktopProjectPath
$rootReadme = Get-Text $RootReadmePath
$desktopReadme = Get-Text $DesktopReadmePath
$migrationDocument = Get-Text $MigrationDocumentPath
$changelog = Get-Text $ChangelogPath
$packageHealth = Get-Text $PackageHealthScriptPath
$installerScript = Get-Text $InstallerScriptPath
$mainViewModelFile = (Resolve-Path $MainViewModelPath).Path
$mainViewModelDirectory = Split-Path -Parent $mainViewModelFile
$mainViewModel = (Get-ChildItem -LiteralPath $mainViewModelDirectory -Filter 'MainViewModel*.cs' -File |
    Sort-Object Name |
    ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw }) -join [Environment]::NewLine

$desktopProjectXml = [xml]$desktopProject
if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = [string]($desktopProjectXml.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1)
}
$Version = $Version.Trim()
if ($Version -notmatch '^(?<numericVersion>\d+\.\d+\.\d+)(?:[-+].+)?$') {
    throw "Release posture check failed: desktop package version '$Version' must look like 1.2.3."
}
$numericVersion = $Matches['numericVersion']
$expectedAssemblyVersion = "$numericVersion.0"
$expectedFileVersion = "$numericVersion.0"

$assemblyVersion = [string]($desktopProjectXml.Project.PropertyGroup.AssemblyVersion | Where-Object { $_ } | Select-Object -First 1)
$fileVersion = [string]($desktopProjectXml.Project.PropertyGroup.FileVersion | Where-Object { $_ } | Select-Object -First 1)
if ($assemblyVersion -ne $expectedAssemblyVersion) {
    throw "Release posture check failed: AssemblyVersion must be $expectedAssemblyVersion for package version $Version."
}
if ($fileVersion -ne $expectedFileVersion) {
    throw "Release posture check failed: FileVersion must be $expectedFileVersion for package version $Version."
}

Assert-StepContains $workflow "Publish" "run: ./eng/Publish-Desktop.ps1 -RuntimeIdentifier win-x64" "workflow must publish the native package."
Assert-StepContains $workflow "Settings migration and optional network smoke" "run: ./eng/Test-DesktopSettingsMigrationSmoke.ps1" "workflow must run settings migration and optional-network regressions."
Assert-StepContains $workflow "Delivery script safety smoke" "run: ./desktop/scripts/Test-DesktopScriptSafetySmoke.ps1" "workflow must run destructive path and startup ownership regressions."
Assert-StepContains $workflow "Verify formatting" "run: dotnet format desktop/EDetection.Desktop.slnx --verify-no-changes --no-restore" "workflow must enforce repository formatting."
Assert-StepContains $workflow "Package health" "run: ./artifacts/desktop/win-x64/publish/Test-DesktopPackageHealth.ps1 -PackagePath ./artifacts/desktop/win-x64/publish" "workflow must validate the published package."
Assert-StepContains $workflow "Install smoke" "run: ./artifacts/desktop/win-x64/publish/Test-DesktopInstallSmoke.ps1 -PackagePath ./artifacts/desktop/win-x64/publish" "workflow must validate portable installation."
Assert-StepContains $workflow "Build setup installer" "run: ./eng/Build-DesktopInstaller.ps1 -RuntimeIdentifier win-x64" "workflow must build the native installer."
Assert-StepContains $workflow "Installer smoke" "run: ./eng/Test-DesktopInstallerSmoke.ps1 -InstallerPath ./artifacts/desktop/win-x64/installer/EDetection-Setup-win-x64.exe" "workflow must validate installer upgrade behavior."
Assert-StepContains $workflow "Publish GitHub release" 'if ($portableBackend -ne "native")' "release job must reject a non-native portable package."
Assert-StepContains $workflow "Publish GitHub release" '& $portableHealthScript -PackagePath $portablePackageRoot' "release job must re-run package health after download."
Assert-Contains (Get-WorkflowJobBody $workflow "release") "needs: winui-build" "release job must depend on the native build."

foreach ($removedWorkflowToken in @("actions/setup-python", "pip install", "pyproject.toml", "requirements-runtime.lock", "PackageProfile")) {
    Assert-NotContains $workflow $removedWorkflowToken "workflow must not retain removed implementation dependency '$removedWorkflowToken'."
}

Assert-Contains $publish '"DetectionBackend=native"' "release-info must identify the native backend."
Assert-Contains $publish '"PackageContents=Native C# + .NET runtime only"' "release-info must describe native-only contents."
Assert-Contains $publish '$zipPath = Join-Path $artifactRoot "EDetection-$RuntimeIdentifier.zip"' "publish must use the stable native archive name."
Assert-Contains $publish '$installerName = "EDetection-Setup-$RuntimeIdentifier.exe"' "publish must use the stable native installer name."
Assert-Contains $publish '"DesktopPathSafety.ps1"' "publish must include the shared path-safety helper."
Assert-Contains $publish '"DesktopUiAutomation.ps1"' "publish must include the shared UI-automation helper."
Assert-Contains $publish '"Test-DesktopScriptSafetySmoke.ps1"' "publish must include the script-safety smoke."
foreach ($removedPublishToken in @("PackageProfile", "python-runtime", "python-wheelhouse", "BundledPython", "PythonPath", "SkipPythonWheelhouse")) {
    Assert-NotContains $publish $removedPublishToken "publish must not retain '$removedPublishToken'."
}

foreach ($scriptText in @($buildInstaller, $installerSmoke)) {
    Assert-NotContains $scriptText "PackageProfile" "installer build and smoke scripts must have no profile switch."
    Assert-NotContains $scriptText "InstallerProfileSuffix" "installer build and smoke scripts must have no profile suffix."
}
Assert-Contains $installerSmoke '"python-runtime\python.exe"' "installer smoke must cover cleanup of a legacy runtime on upgrade."
Assert-Contains $nativeBackendSmoke 'desktop\EDetection.SmokeTests\EDetection.SmokeTests.csproj' "native backend smoke must run the native smoke test project."
Assert-NotContains $nativeBackendSmoke 'Get-Command python' "native backend smoke must not require Python."
Assert-Contains $packageHealthFixture 'DetectionBackend=native' "package-health fixture must cover native release metadata."
Assert-Contains $pathSafety 'function Test-PathInsideDirectory' "shared path safety must enforce canonical containment."
Assert-Contains $pathSafety 'function Get-RegisteredExecutablePath' "shared path safety must parse registered commands."
Assert-Contains $pathSafety 'function Test-RegisteredCommandTargetsInstall' "shared path safety must compare startup executables exactly."
Assert-Contains $scriptSafetySmoke 'win-x64-backup' "script safety smoke must cover sibling-prefix output paths."
Assert-Contains $scriptSafetySmoke 'App With Space' "script safety smoke must cover quoted and unquoted commands."
Assert-NotContains $buildInstaller '$outputFull.StartsWith($artifactRootFull' "installer output safety must not use a raw prefix check."
Assert-NotContains $publish '$publishDirFull.StartsWith($artifactRootFull' "publish cleanup safety must not use a raw prefix check."
Assert-Contains $install '. (Join-Path $scriptDir "DesktopPathSafety.ps1")' "portable install must load shared path safety."
Assert-Contains $uninstall '. (Join-Path $scriptDir "DesktopPathSafety.ps1")' "portable uninstall must load shared path safety."
Assert-Contains $uninstall 'Test-RegisteredCommandTargetsInstall $startupValue $installFull $entryPoint' "startup registry cleanup must compare the executable exactly."
Assert-Contains $uninstall "SelectSingleNode(`"//*[local-name()='Exec']/*[local-name()='Command']`")" "scheduled-task cleanup must parse the executable command from XML."
Assert-NotContains $uninstall '$startupValue.IndexOf($installFull' "startup cleanup must not use substring path matching."
Assert-NotContains $uninstall '$xml.IndexOf($installFull' "scheduled-task cleanup must not search raw XML for the install path."

Assert-Contains $desktopProject "<Version>$Version</Version>" "desktop package version must be $Version."
Assert-Contains $desktopProject "<AssemblyVersion>$expectedAssemblyVersion</AssemblyVersion>" "assembly version must be $expectedAssemblyVersion."
Assert-Contains $desktopProject "<FileVersion>$expectedFileVersion</FileVersion>" "file version must be $expectedFileVersion."
Assert-Contains $workflow '安装包有意未签名' "release workflow must explicitly identify unsigned assets in Chinese."
Assert-Contains $workflow '## 校验（推荐）' "release workflow must provide a recommended verification section."
Assert-Contains $workflow '校验值只验证文件完整性，不能验证发布者身份' "release workflow must distinguish integrity from publisher identity in Chinese."
Assert-Contains $workflow 'EDetection Windows Installer (Recommended)' "release workflow must label the setup installer with the English brand label."
Assert-Contains $workflow 'EDetection Portable ZIP' "release workflow must label the portable package with the English brand label."
Assert-Contains $workflow 'SHA-256：' "release workflow must show a separate SHA-256 value for each artifact."
Assert-Contains $workflow '$setupSha' "release workflow must embed the setup SHA-256 in the release notes."
Assert-Contains $workflow '$zipSha' "release workflow must embed the portable SHA-256 in the release notes."
Assert-Contains $workflow 'Get-FileHash .\EDetection-Setup-win-x64.exe -Algorithm SHA256' "release workflow must provide a one-command setup verification."
Assert-Contains $workflow 'Get-FileHash .\EDetection-win-x64.zip -Algorithm SHA256' "release workflow must provide a one-command portable verification."
Assert-NotContains $workflow 'sha256sum -c SHA256SUMS' "release workflow must not require a combined SHA256SUMS block."
Assert-NotContains $workflow 'EDetection-win-x64.sha256.txt' "release workflow must not upload a separate checksum asset."
Assert-Contains $publish 'intentionally unsigned' "package text must explicitly identify unsigned assets."
Assert-Contains $publish 'SHA-256 verifies file integrity, not publisher identity' "package text must distinguish integrity from publisher identity."
foreach ($documentation in @($rootReadme, $desktopReadme, $migrationDocument)) {
    Assert-Contains $documentation '未签名' "release documentation must disclose unsigned release risks."
    Assert-Contains $documentation 'SHA-256 仅验证文件完整性，不能验证发布者身份' "release documentation must explain the checksum trust boundary."
}
Assert-NotContains $rootReadme '正式 GitHub Release 必须通过 Authenticode 签名门禁' "root README must not claim that this release requires signing."
Assert-NotContains $desktopReadme '正式发布必须满足 GitHub 工作流的签名' "desktop README must not claim that this release requires signing."
Assert-NotContains $migrationDocument '正式 GitHub Release 仍须通过 Authenticode 签名' "migration notes must not claim that this release requires signing."
Assert-Contains $mainViewModel 'SHA-256 仅验证文件完整性，不能验证发布者身份' "updater success copy must state the checksum trust boundary."
Assert-Contains $mainViewModel '如更新程序未签名' "updater success copy must distinguish optional release signing."
Assert-StepContains $workflow "Publish GitHub release" 'docs/CHANGELOG.md' "release notes must be generated from docs/CHANGELOG.md."
Assert-StepContains $workflow "Publish GitHub release" 'changelogSectionPattern' "release notes must extract the matching CHANGELOG section."
Assert-StepContains $workflow "Publish GitHub release" '$labeled = $false' "release asset labels must retry transient API failures."
Assert-NotContains $workflow '$forceUnsigned' "workflow must not special-case unsigned tags."
Assert-NotContains $workflow 'v2.0.2' "workflow must not hardcode v2.0.2."
Assert-NotContains $workflow '$tag -eq "v2.' "workflow must not hardcode release notes for a specific version."
Assert-NotContains $workflow '“' "workflow PowerShell must not contain typographic opening double quotes."
Assert-NotContains $workflow '”' "workflow PowerShell must not contain typographic closing double quotes."
Assert-Contains $publish '"LICENSE"' "publish must copy LICENSE into the package."
Assert-Contains $publish '"THIRD-PARTY-NOTICES.md"' "publish must copy THIRD-PARTY-NOTICES.md into the package."
Assert-Contains $publish 'docs\THIRD-PARTY-NOTICES.md' "publish must source third-party notices from docs/."
Assert-Contains $packageHealth '"LICENSE"' "package health must require LICENSE."
Assert-Contains $packageHealth '"THIRD-PARTY-NOTICES.md"' "package health must require THIRD-PARTY-NOTICES.md."
Assert-Contains $installerScript 'LicenseFile={#SourceDir}\LICENSE' "installer must display the bundled MIT license."

[pscustomobject]@{
    WorkflowPath = [System.IO.Path]::GetFullPath((Resolve-Path $WorkflowPath).Path)
    PublishScriptPath = [System.IO.Path]::GetFullPath((Resolve-Path $PublishScriptPath).Path)
    CheckedAt = (Get-Date).ToString("o")
    Passed = $true
} | ConvertTo-Json
