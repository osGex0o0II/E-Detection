param(
    [string]$InstallerPath = "",

    [string]$InstallDirectory = "",

    [string]$UnsafeInstallDirectory = "",

    [switch]$KeepInstallDirectory
)

$ErrorActionPreference = "Stop"

function Resolve-FullPath([string]$Path) {
    return [System.IO.Path]::GetFullPath($Path)
}

function Assert-SmokeInstallPath([string]$Path) {
    $full = Resolve-FullPath $Path
    $allowedToken = "E-Detection-Desktop-InstallerSmoke"
    $artifactToken = [System.IO.Path]::Combine("artifacts", "desktop", "installer-smoke")
    if ($full.IndexOf($allowedToken, [System.StringComparison]::OrdinalIgnoreCase) -lt 0 `
        -and $full.IndexOf($artifactToken, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "Refusing to run installer smoke outside a smoke directory: $full"
    }
}

function Invoke-Native {
    param(
        [string]$FilePath,
        [string[]]$Arguments,
        [string]$FailureMessage
    )

    $process = Start-Process `
        -FilePath $FilePath `
        -ArgumentList $Arguments `
        -Wait `
        -PassThru `
        -NoNewWindow
    if ($process.ExitCode -ne 0) {
        throw "$FailureMessage ExitCode=$($process.ExitCode)"
    }
}

function Get-RegistryValueSnapshot([string]$KeyPath, [string]$Name) {
    $key = Get-Item -Path $KeyPath -ErrorAction SilentlyContinue
    if ($null -eq $key) {
        return [pscustomobject]@{
            Exists = $false
            KeyExists = $false
            Name = $Name
            Value = $null
        }
    }

    $value = $key.GetValue($Name)
    return [pscustomobject]@{
        Exists = ($null -ne $value)
        KeyExists = $true
        Name = $Name
        Value = $value
    }
}

function Restore-RegistryValueSnapshot($Snapshot, [string]$KeyPath) {
    if ($Snapshot.Exists) {
        New-Item -Path $KeyPath -Force | Out-Null
        New-ItemProperty -Path $KeyPath -Name $Snapshot.Name -Value $Snapshot.Value -PropertyType String -Force | Out-Null
    }
    elseif (Test-Path $KeyPath) {
        Remove-ItemProperty -Path $KeyPath -Name $Snapshot.Name -Force -ErrorAction SilentlyContinue
    }
}

function Get-ScheduledTaskXml([string]$TaskName) {
    try {
        $output = & schtasks.exe /Query /TN $TaskName /XML 2>$null
    }
    catch {
        $global:LASTEXITCODE = 0
        return $null
    }

    if ($LASTEXITCODE -ne 0) {
        $global:LASTEXITCODE = 0
        return $null
    }

    return ($output -join [Environment]::NewLine)
}

function Remove-ScheduledTaskIfExists([string]$TaskName) {
    try {
        & schtasks.exe /Delete /TN $TaskName /F 2>$null | Out-Null
    }
    catch {
    }

    if ($LASTEXITCODE -ne 0) {
        $global:LASTEXITCODE = 0
    }
}

function Restore-ScheduledTaskXml([string]$TaskName, [string]$TaskXml) {
    if ([string]::IsNullOrWhiteSpace($TaskXml)) {
        return
    }

    $tempPath = Join-Path ([System.IO.Path]::GetTempPath()) "EDetectionDesktopTaskRestore-$([Guid]::NewGuid().ToString('N')).xml"
    try {
        Set-Content -Path $tempPath -Value $TaskXml -Encoding Unicode
        & schtasks.exe /Create /TN $TaskName /XML $tempPath /F | Out-Null
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to restore scheduled task '$TaskName'."
        }
    }
    finally {
        Remove-Item -LiteralPath $tempPath -Force -ErrorAction SilentlyContinue
    }
}

function New-SmokeScheduledStartupTask([string]$TaskName, [string]$ExecutablePath) {
    $taskCommand = "`"$ExecutablePath`" --background-startup"
    try {
        & schtasks.exe /Create /TN $TaskName /SC ONLOGON /TR $taskCommand /F 2>$null | Out-Null
    }
    catch {
        $global:LASTEXITCODE = 1
    }

    if ($LASTEXITCODE -ne 0) {
        $global:LASTEXITCODE = 0
        return $false
    }

    return $true
}

function Get-UninstallKeyPath {
    $uninstallRoot = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall"
    if (!(Test-Path $uninstallRoot)) {
        return $null
    }

    $match = Get-ChildItem -Path $uninstallRoot -ErrorAction SilentlyContinue |
        Where-Object {
            $item = Get-ItemProperty -LiteralPath $_.PSPath -ErrorAction SilentlyContinue
            $item.DisplayName -eq "E-Detection" -and
                $item.InstallLocation -is [string] -and
                $item.InstallLocation.StartsWith($smokeRoot, [System.StringComparison]::OrdinalIgnoreCase)
        } |
        Select-Object -First 1
    if ($null -eq $match) {
        return $null
    }

    return $match.PSPath
}

function Assert-UninstallRegistryEntry([string]$ExpectedVersion, [string]$ExpectedInstallLocation) {
    $keyPath = Get-UninstallKeyPath
    if ($null -eq $keyPath) {
        throw "Installer smoke failed: E-Detection uninstall registry entry was not created."
    }

    $entry = Get-ItemProperty -LiteralPath $keyPath
    if ($entry.DisplayName -ne "E-Detection") {
        throw "Installer smoke failed: uninstall DisplayName is '$($entry.DisplayName)'."
    }
    if ($entry.DisplayVersion -ne $ExpectedVersion) {
        throw "Installer smoke failed: uninstall DisplayVersion is '$($entry.DisplayVersion)', expected '$ExpectedVersion'."
    }
    if ([string]::IsNullOrWhiteSpace($entry.InstallLocation) -or
        ![string]::Equals(
            (Resolve-FullPath $entry.InstallLocation).TrimEnd('\'),
            (Resolve-FullPath $ExpectedInstallLocation).TrimEnd('\'),
            [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Installer smoke failed: uninstall InstallLocation is '$($entry.InstallLocation)'."
    }
    if ($entry.DisplayIcon -notlike "*E-Detection.exe*") {
        throw "Installer smoke failed: uninstall DisplayIcon is '$($entry.DisplayIcon)'."
    }
    if ($entry.UninstallString -notlike "*unins000.exe*") {
        throw "Installer smoke failed: uninstall command is '$($entry.UninstallString)'."
    }
    if ($entry.QuietUninstallString -notlike "*unins000.exe*") {
        throw "Installer smoke failed: quiet uninstall command is '$($entry.QuietUninstallString)'."
    }
    if ($entry.Publisher -ne "E-Detection OSS") {
        throw "Installer smoke failed: uninstall Publisher is '$($entry.Publisher)'."
    }

    return $entry
}

function Read-ExtendedString([string]$Path, [string]$Key) {
    $lines = Get-Content -LiteralPath $Path
    $line = $lines | Where-Object { $_ -like "$Key=*" } | Select-Object -First 1
    if (!$line) {
        return $null
    }

    return ($line -replace "^$([regex]::Escape($Key))=", "").Trim()
}

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$repoRoot = Resolve-Path (Join-Path $scriptDir "..")

if ([string]::IsNullOrWhiteSpace($InstallerPath)) {
    $InstallerPath = Join-Path $repoRoot "artifacts\desktop\win-x64\installer\EDetection-Setup-win-x64.exe"
}

$installerFull = Resolve-FullPath ((Resolve-Path $InstallerPath).Path)

if ([string]::IsNullOrWhiteSpace($InstallDirectory)) {
    $InstallDirectory = Join-Path ([System.IO.Path]::GetTempPath()) "E-Detection-Desktop-InstallerSmoke\app"
}

$installFull = Resolve-FullPath $InstallDirectory
Assert-SmokeInstallPath $installFull

$smokeRoot = Split-Path -Parent $installFull
New-Item -ItemType Directory -Force -Path $smokeRoot | Out-Null

$installLog = Join-Path $smokeRoot "install.log"
$updateLog = Join-Path $smokeRoot "update.log"
$unsafeInstallLog = Join-Path $smokeRoot "unsafe-install.log"
$nonProductInstallLog = Join-Path $smokeRoot "non-product-install.log"
$falsePositiveProductInstallLog = Join-Path $smokeRoot "false-positive-product-install.log"
$uninstallLog = Join-Path $smokeRoot "uninstall.log"
$reinstallLog = Join-Path $smokeRoot "reinstall.log"
$entryPoint = "E-Detection.exe"
$installedExe = Join-Path $installFull $entryPoint
$appPathsKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\App Paths\$entryPoint"
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
$startupEntryName = "EDetection"
$startupTaskName = "EDetection Autostart"
$startupSnapshot = Get-RegistryValueSnapshot $runKey $startupEntryName
$startupTaskSnapshot = Get-ScheduledTaskXml $startupTaskName
$previousLocalAppData = $env:LOCALAPPDATA
$smokeLocalAppData = Join-Path $smokeRoot "localappdata"
New-Item -ItemType Directory -Force -Path $smokeLocalAppData | Out-Null
# Isolate settings tests from the user's real %LOCALAPPDATA%.  The installer
# and the cleanup script both inherit this environment for child processes.
$env:LOCALAPPDATA = $smokeLocalAppData
$settingsDirectory = Join-Path $smokeLocalAppData "E-Detection\Desktop"
$settingsPath = Join-Path $settingsDirectory "settings.json"
$settingsExisted = Test-Path $settingsPath
$settingsBackup = if ($settingsExisted) {
    Get-Content -Path $settingsPath -Raw
}
else {
    $null
}

$installerVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($installerFull).ProductVersion
if ([string]::IsNullOrWhiteSpace($installerVersion)) {
    throw "Installer smoke failed: the setup executable has no product version."
}

$expectedVersion = $installerVersion
$sourcePublishDir = Join-Path $repoRoot "artifacts\desktop\win-x64\publish"
if (Test-Path (Join-Path $sourcePublishDir "release-info.txt")) {
    $sourceVersion = Read-ExtendedString (Join-Path $sourcePublishDir "release-info.txt") "Version"
    if (![string]::IsNullOrWhiteSpace($sourceVersion)) {
        $expectedVersion = $sourceVersion
    }
}

$signature = Get-AuthenticodeSignature -LiteralPath $installerFull
if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::NotSigned -and
    $signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid) {
    throw "Installer smoke failed: setup signature status is '$($signature.Status)'."
}

$versionInfo = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($installerFull)
if ($versionInfo.ProductName.Trim() -ne "E-Detection") {
    throw "Installer smoke failed: setup ProductName is '$($versionInfo.ProductName)'."
}
if ($versionInfo.CompanyName.Trim() -ne "E-Detection OSS") {
    throw "Installer smoke failed: setup CompanyName is '$($versionInfo.CompanyName)'."
}
if ($versionInfo.FileDescription -notmatch '安装程序') {
    throw "Installer smoke failed: setup FileDescription is not the expected Chinese text: '$($versionInfo.FileDescription)'."
}
if ([string]::IsNullOrWhiteSpace($versionInfo.LegalCopyright)) {
    throw "Installer smoke failed: setup LegalCopyright is empty."
}

try {
    if (Test-Path $installFull) {
        Remove-Item -LiteralPath $installFull -Recurse -Force
    }

    if (![string]::IsNullOrWhiteSpace($UnsafeInstallDirectory)) {
        $unsafeFull = Resolve-FullPath $UnsafeInstallDirectory
        Assert-SmokeInstallPath $unsafeFull
        New-Item -ItemType Directory -Force -Path $unsafeFull | Out-Null
        $unsafeProcess = Start-Process `
            -FilePath $installerFull `
            -ArgumentList @(
                "/VERYSILENT",
                "/SUPPRESSMSGBOXES",
                "/NORESTART",
                "/SP-",
                "/LANG=chinesesimplified",
                "/DIR=$unsafeFull",
                "/LOG=$unsafeInstallLog"
            ) `
            -Wait `
            -PassThru `
            -NoNewWindow
        if ($unsafeProcess.ExitCode -eq 0) {
            throw "Installer smoke failed: unsafe install directory was accepted: $unsafeFull"
        }
    }

    $nonProductFull = Join-Path $smokeRoot "existing-user-folder"
    $nonProductMarker = Join-Path $nonProductFull "important-user-file.txt"
    New-Item -ItemType Directory -Force -Path $nonProductFull | Out-Null
    Set-Content -Path $nonProductMarker -Value "must survive rejected install" -Encoding ASCII
    $nonProductProcess = Start-Process `
        -FilePath $installerFull `
        -ArgumentList @(
            "/VERYSILENT",
            "/SUPPRESSMSGBOXES",
            "/NORESTART",
            "/SP-",
            "/LANG=chinesesimplified",
            "/DIR=$nonProductFull",
            "/LOG=$nonProductInstallLog"
        ) `
        -Wait `
        -PassThru `
        -NoNewWindow
    if ($nonProductProcess.ExitCode -eq 0) {
        throw "Installer smoke failed: non-product install directory was accepted: $nonProductFull"
    }

    if (!(Test-Path $nonProductMarker)) {
        throw "Installer smoke failed: non-product directory marker was removed: $nonProductMarker"
    }

    if (Test-Path (Join-Path $nonProductFull $entryPoint)) {
        throw "Installer smoke failed: app was installed into rejected non-product directory: $nonProductFull"
    }

    $falsePositiveProductFull = Join-Path $smokeRoot "false-positive-product-folder"
    $falsePositiveProductAssets = Join-Path $falsePositiveProductFull "Assets"
    $falsePositiveProductMarker = Join-Path $falsePositiveProductAssets "important-user-file.txt"
    New-Item -ItemType Directory -Force -Path $falsePositiveProductAssets | Out-Null
    Set-Content -Path (Join-Path $falsePositiveProductFull "install-manifest.json") -Value '{"Product":"not E-Detection"}' -Encoding ASCII
    Set-Content -Path $falsePositiveProductMarker -Value "must survive rejected install" -Encoding ASCII
    $falsePositiveProductProcess = Start-Process `
        -FilePath $installerFull `
        -ArgumentList @(
            "/VERYSILENT",
            "/SUPPRESSMSGBOXES",
            "/NORESTART",
            "/SP-",
            "/LANG=chinesesimplified",
            "/DIR=$falsePositiveProductFull",
            "/LOG=$falsePositiveProductInstallLog"
        ) `
        -Wait `
        -PassThru `
        -NoNewWindow
    if ($falsePositiveProductProcess.ExitCode -eq 0) {
        throw "Installer smoke failed: false-positive product directory was accepted: $falsePositiveProductFull"
    }

    if (!(Test-Path $falsePositiveProductMarker)) {
        throw "Installer smoke failed: false-positive product directory marker was removed: $falsePositiveProductMarker"
    }

    if (Test-Path (Join-Path $falsePositiveProductFull $entryPoint)) {
        throw "Installer smoke failed: app was installed into rejected false-positive product directory: $falsePositiveProductFull"
    }

    New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
    $settingsMarker = "installer-smoke-$([Guid]::NewGuid().ToString('N'))"
    [pscustomobject]@{
        SettingsVersion = 10
        InstallerSmokeMarker = $settingsMarker
    } | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

    # Secrets live beside settings.json.  Uninstall must remove the store and
    # marker while leaving settings/report files untouched.
    $secretStorePath = Join-Path $settingsDirectory "secrets.dat"
    $secretMarkerPath = Join-Path $settingsDirectory "secrets.migrated"
    $secretTempPath = Join-Path $settingsDirectory "secrets.dat.deadbeef.tmp"
    $secretCorruptPath = Join-Path $settingsDirectory "secrets.dat.corrupt-20260101-abc"
    Set-Content -LiteralPath $secretStorePath -Value "encrypted-placeholder" -Encoding UTF8
    Set-Content -LiteralPath $secretMarkerPath -Value "migrated" -Encoding UTF8
    Set-Content -LiteralPath $secretTempPath -Value "temporary" -Encoding UTF8
    Set-Content -LiteralPath $secretCorruptPath -Value "damaged" -Encoding UTF8

    Invoke-Native `
        -FilePath $installerFull `
        -Arguments @(
            "/VERYSILENT",
            "/SUPPRESSMSGBOXES",
            "/NORESTART",
            "/SP-",
            "/LANG=chinesesimplified",
            "/DIR=$installFull",
            "/LOG=$installLog"
        ) `
        -FailureMessage "Installer smoke failed: setup did not complete successfully."

    if (!(Test-Path $installedExe)) {
        throw "Installer smoke failed: installed executable was not found at $installedExe"
    }

    if (!(Test-Path (Join-Path $installFull "unins000.exe"))) {
        throw "Installer smoke failed: Inno uninstaller was not created in the install directory."
    }

    if (!(Test-Path (Join-Path $installFull "unins000.dat"))) {
        throw "Installer smoke failed: Inno uninstall data was not created in the install directory."
    }

    if (!(Test-Path $appPathsKey)) {
        throw "Installer smoke failed: App Paths entry was not created at $appPathsKey"
    }

    $installLogText = Get-Content -LiteralPath $installLog -Raw
    if ($installLogText -notmatch 'chinesesimplified') {
        throw "Installer smoke failed: the install log does not show the Simplified Chinese language selection."
    }

    $installedVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($installedExe).FileVersion
    if ($installedVersion -ne "$expectedVersion.0") {
        throw "Installer smoke failed: installed executable version is '$installedVersion', expected '$expectedVersion.0'."
    }

    $uninstallEntry = Assert-UninstallRegistryEntry $expectedVersion $installFull
    if ($uninstallEntry.NoRepair -ne 1) {
        throw "Installer smoke failed: uninstall NoRepair must be 1 because repair runs through setup."
    }

    $healthScript = Join-Path $installFull "Test-DesktopPackageHealth.ps1"
    if (!(Test-Path $healthScript)) {
        throw "Installer smoke failed: package health script was not installed at $healthScript"
    }

    & $healthScript -PackagePath $installFull

    # Simulate an upgrade from the retired implementation. The native
    # installer must remove the former runtime directory without touching
    # user settings or untracked user files.
    $settingsBeforeUpdate = [ordered]@{
        SettingsVersion = 8
        InstallerUpdateSmokeMarker = $settingsMarker
    }
    $settingsBeforeUpdate | ConvertTo-Json | Set-Content -Path $settingsPath -Encoding UTF8

    $legacyPythonExecutable = Join-Path $installFull "python-runtime\python.exe"
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $legacyPythonExecutable) | Out-Null
    Set-Content -Path $legacyPythonExecutable -Value "legacy runtime" -Encoding ASCII

    $userOwnedTopLevelFile = Join-Path $installFull "user-owned-notes.txt"
    $staleManifestTopLevelFile = Join-Path $installFull "obsolete-product-root-file.txt"
    $installFilesManifest = Join-Path $installFull "install-files.txt"
    $staleRuntimeDirectory = Join-Path $installFull "python-runtime\obsolete-package"
    New-Item -ItemType Directory -Force -Path $staleRuntimeDirectory | Out-Null
    Set-Content -Path $userOwnedTopLevelFile -Value "user-owned file" -Encoding ASCII
    Set-Content -Path $staleManifestTopLevelFile -Value "stale product file" -Encoding ASCII
    Set-Content -Path (Join-Path $staleRuntimeDirectory "stale.txt") -Value "stale runtime file" -Encoding ASCII
    if (!(Test-Path $installFilesManifest)) {
        throw "Installer smoke failed: install files manifest was not installed at $installFilesManifest"
    }

    Add-Content -Path $installFilesManifest -Value "obsolete-product-root-file.txt" -Encoding UTF8

    Set-Content -Path $installedExe -Value "corrupted by installer update smoke" -Encoding ASCII
    Invoke-Native `
        -FilePath $installerFull `
        -Arguments @(
            "/VERYSILENT",
            "/SUPPRESSMSGBOXES",
            "/NORESTART",
            "/SP-",
            "/LANG=chinesesimplified",
            "/DIR=$installFull",
            "/LOG=$updateLog"
        ) `
        -FailureMessage "Installer smoke failed: update/repair setup did not complete successfully."

    $repairedVersion = [System.Diagnostics.FileVersionInfo]::GetVersionInfo($installedExe).FileVersion
    if ($repairedVersion -ne "$expectedVersion.0") {
        throw "Installer smoke failed: repair did not restore the installed executable (version '$repairedVersion')."
    }

    & $healthScript -PackagePath $installFull -AllowUntrackedFiles
    if (!(Test-Path $userOwnedTopLevelFile)) {
        throw "Installer smoke failed: user-owned top-level file was removed during update: $userOwnedTopLevelFile"
    }

    if (Test-Path $staleManifestTopLevelFile) {
        throw "Installer smoke failed: stale manifest top-level file was not removed during update: $staleManifestTopLevelFile"
    }

    if (Test-Path $staleRuntimeDirectory) {
        throw "Installer smoke failed: stale runtime directory was not removed during update: $staleRuntimeDirectory"
    }

    $settingsAfterUpdate = Get-Content -Path $settingsPath -Raw | ConvertFrom-Json
    if ($settingsAfterUpdate.InstallerUpdateSmokeMarker -ne $settingsMarker) {
        throw "Installer smoke failed: user settings were not preserved during update/repair install."
    }

    if (Test-Path $legacyPythonExecutable) {
        throw "Installer smoke failed: native update did not remove retired runtime: $legacyPythonExecutable"
    }

    New-Item -Path $runKey -Force | Out-Null
    New-ItemProperty -Path $runKey -Name $startupEntryName -Value "`"$installedExe`" --background-startup" -PropertyType String -Force | Out-Null
    Remove-ScheduledTaskIfExists $startupTaskName
    $startupTaskCreated = New-SmokeScheduledStartupTask $startupTaskName $installedExe

    Invoke-Native `
        -FilePath (Join-Path $installFull "unins000.exe") `
        -Arguments @(
            "/VERYSILENT",
            "/SUPPRESSMSGBOXES",
            "/NORESTART",
            "/LANG=chinesesimplified",
            "/LOG=$uninstallLog"
        ) `
        -FailureMessage "Installer smoke failed: uninstall did not complete successfully."

    if (Test-Path $installedExe) {
        throw "Installer smoke failed: installed executable still exists after uninstall: $installedExe"
    }

    if ($null -ne (Get-UninstallKeyPath)) {
        throw "Installer smoke failed: uninstall registry entry still exists after uninstall."
    }

    if (Test-Path $appPathsKey) {
        throw "Installer smoke failed: App Paths entry still exists after uninstall: $appPathsKey"
    }

    if (!(Test-Path $settingsPath)) {
        throw "Installer smoke failed: default uninstall removed user settings at $settingsDirectory."
    }

    $settingsAfterUninstall = Get-Content -Path $settingsPath -Raw | ConvertFrom-Json
    if ($settingsAfterUninstall.InstallerUpdateSmokeMarker -ne $settingsMarker) {
        throw "Installer smoke failed: default uninstall changed preserved user settings."
    }

    foreach ($secretArtifact in @($secretStorePath, $secretMarkerPath, $secretTempPath, $secretCorruptPath)) {
        if (Test-Path -LiteralPath $secretArtifact) {
            throw "Installer smoke failed: default uninstall left saved application secrets at $secretArtifact."
        }
    }

    $runKeyAfterUninstall = Get-Item -Path $runKey -ErrorAction SilentlyContinue
    $startupAfterUninstall = if ($null -ne $runKeyAfterUninstall) {
        $runKeyAfterUninstall.GetValue($startupEntryName)
    }
    else {
        $null
    }
    $startupEntryTargetsInstall = $startupAfterUninstall -is [string] `
        -and $startupAfterUninstall.IndexOf($installedExe, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
    if ($startupEntryTargetsInstall) {
        throw "Installer smoke failed: startup entry still points at installed executable: $startupAfterUninstall"
    }

    if ($startupTaskCreated) {
        $taskAfterUninstall = Get-ScheduledTaskXml $startupTaskName
        $startupTaskTargetsInstall = ![string]::IsNullOrWhiteSpace($taskAfterUninstall) `
            -and $taskAfterUninstall.IndexOf($installedExe, [System.StringComparison]::OrdinalIgnoreCase) -ge 0
        if ($startupTaskTargetsInstall) {
            throw "Installer smoke failed: scheduled startup task still points at installed executable."
        }
    }

    # Reinstall after a full uninstall must succeed into a clean directory and
    # must not require the removed settings or stale App Paths entry.  A
    # directory left with unrelated user files is intentionally rejected by
    # the installer's non-product guard, so start the reinstall cleanly.
    if (Test-Path $installFull) {
        Remove-Item -LiteralPath $installFull -Recurse -Force
    }

    Invoke-Native `
        -FilePath $installerFull `
        -Arguments @(
            "/VERYSILENT",
            "/SUPPRESSMSGBOXES",
            "/NORESTART",
            "/SP-",
            "/LANG=chinesesimplified",
            "/DIR=$installFull",
            "/LOG=$reinstallLog"
        ) `
        -FailureMessage "Installer smoke failed: reinstall did not complete successfully."

    if (!(Test-Path $installedExe)) {
        throw "Installer smoke failed: reinstall did not produce $installedExe"
    }

    Assert-UninstallRegistryEntry $expectedVersion $installFull | Out-Null
    if (!(Test-Path $settingsPath)) {
        throw "Installer smoke failed: reinstall did not preserve the user settings file."
    }

    # Explicit -RemoveSettings must delete the per-user settings directory even
    # when the script delegates the program-file removal to the Inno
    # uninstaller.
    $removeSettingsUninstaller = Join-Path $installFull "Uninstall-Desktop.ps1"
    if (!(Test-Path $removeSettingsUninstaller)) {
        throw "Installer smoke failed: uninstall helper script was not installed at $removeSettingsUninstaller"
    }

    $removeSettingsProcess = Start-Process `
        -FilePath "powershell.exe" `
        -ArgumentList @(
            "-NoProfile",
            "-ExecutionPolicy", "Bypass",
            "-File", "`"$removeSettingsUninstaller`"",
            "-InstallDirectory", "`"$installFull`"",
            "-RemoveSettings",
            "-Quiet"
        ) `
        -Wait `
        -PassThru `
        -NoNewWindow
    if ($removeSettingsProcess.ExitCode -ne 0) {
        throw "Installer smoke failed: Uninstall-Desktop.ps1 -RemoveSettings exited with $($removeSettingsProcess.ExitCode)."
    }

    if (Test-Path $installedExe) {
        throw "Installer smoke failed: -RemoveSettings uninstall left the installed executable."
    }

    if ($null -ne (Get-UninstallKeyPath)) {
        throw "Installer smoke failed: -RemoveSettings uninstall left the uninstall registry entry."
    }

    if (Test-Path $settingsDirectory) {
        throw "Installer smoke failed: -RemoveSettings did not delete $settingsDirectory."
    }
}
finally {
    if (Test-Path $installFull) {
        $uninstaller = Join-Path $installFull "unins000.exe"
        if (Test-Path $uninstaller) {
            try {
                Start-Process `
                    -FilePath $uninstaller `
                    -ArgumentList @("/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LANG=chinesesimplified") `
                    -Wait `
                    -NoNewWindow | Out-Null
            }
            catch {
            }
        }
    }

    Restore-RegistryValueSnapshot $startupSnapshot $runKey
    Remove-ScheduledTaskIfExists $startupTaskName
    Restore-ScheduledTaskXml $startupTaskName $startupTaskSnapshot

    $uninstallKeyPath = Get-UninstallKeyPath
    if ($null -ne $uninstallKeyPath) {
        $uninstallEntry = Get-ItemProperty -LiteralPath $uninstallKeyPath -ErrorAction SilentlyContinue
        if ($null -ne $uninstallEntry -and $uninstallEntry.InstallLocation -is [string]) {
            try {
                $entryLocation = Resolve-FullPath $uninstallEntry.InstallLocation
                if ($entryLocation.StartsWith($smokeRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
                    Remove-Item -LiteralPath $uninstallKeyPath -Recurse -Force -ErrorAction SilentlyContinue
                }
            }
            catch {
            }
        }
    }

    if (Test-Path $appPathsKey) {
        $appPathValue = (Get-ItemProperty -Path $appPathsKey -ErrorAction SilentlyContinue).Path
        if ($appPathValue -is [string] -and $appPathValue.StartsWith($smokeRoot, [System.StringComparison]::OrdinalIgnoreCase)) {
            Remove-Item -Path $appPathsKey -Recurse -Force -ErrorAction SilentlyContinue
        }
    }

    if ($settingsExisted) {
        New-Item -ItemType Directory -Force -Path $settingsDirectory | Out-Null
        Set-Content -Path $settingsPath -Value $settingsBackup -Encoding UTF8
    }
    else {
        Remove-Item -LiteralPath $settingsPath -Force -ErrorAction SilentlyContinue
    }

    if (!$KeepInstallDirectory -and (Test-Path $smokeRoot)) {
        Assert-SmokeInstallPath $smokeRoot
        Remove-Item -LiteralPath $smokeRoot -Recurse -Force -ErrorAction SilentlyContinue
    }

    if ($null -eq $previousLocalAppData) {
        Remove-Item -Path "Env:LOCALAPPDATA" -ErrorAction SilentlyContinue
    }
    else {
        $env:LOCALAPPDATA = $previousLocalAppData
    }
}

Write-Host "Installer smoke passed: $installerFull"
$global:LASTEXITCODE = 0
exit 0
