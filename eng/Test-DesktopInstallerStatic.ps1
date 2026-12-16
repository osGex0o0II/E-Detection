[CmdletBinding()]
param(
    [string]$InstallerScriptPath = ""
)

$ErrorActionPreference = "Stop"

$scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
if ([string]::IsNullOrWhiteSpace($InstallerScriptPath)) {
    $InstallerScriptPath = Join-Path $scriptDir "..\desktop\installer\E-Detection.Desktop.iss"
}

$installerScriptFull = [System.IO.Path]::GetFullPath((Resolve-Path $InstallerScriptPath).Path)
$installerDirectory = Split-Path -Parent $installerScriptFull
$content = Get-Content -LiteralPath $installerScriptFull -Raw

function Assert-ContainsLiteral([string]$Text, [string]$Expected, [string]$Message) {
    if ($Text.IndexOf($Expected, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) {
        throw "Installer static check failed: $Message"
    }
}

function Assert-MatchesRegex([string]$Text, [string]$Pattern, [string]$Message) {
    if ($Text -notmatch $Pattern) {
        throw "Installer static check failed: $Message"
    }
}

function Assert-DoesNotMatch([string]$Text, [string]$Pattern, [string]$Message) {
    if ($Text -match $Pattern) {
        throw "Installer static check failed: $Message"
    }
}

$requiredLiterals = @(
    @{ Text = "#ifndef UnsafeInstallRootOverride"; Message = "UnsafeInstallRootOverride must be overrideable by installer smoke." },
    @{ Text = "#define UnsafeInstallRootOverride"; Message = "UnsafeInstallRootOverride preprocessor variable is required for installer smoke safety checks." },
    @{ Text = '#define UnsafeInstallRootOverride ""'; Message = "UnsafeInstallRootOverride default must be empty for production installers." },
    @{ Text = "AppId={{0EAA42D9-6459-480D-9EB8-5FA69C9BADBB}"; Message = "The existing AppId must stay stable so updates and uninstall recognize previous installs." },
    @{ Text = '#define AppDisplayName "E-Detection"'; Message = "The user-facing product display name must be E-Detection." },
    @{ Text = 'DefaultDirName={localappdata}\Programs\EDetection'; Message = "Installer must default to the per-user LocalAppData app directory." },
    @{ Text = "PrivilegesRequired=lowest"; Message = "Installer must remain per-user and avoid elevation by default." },
    @{ Text = "DisableDirPage=no"; Message = "The install directory page must stay available." },
    @{ Text = "UsePreviousAppDir=yes"; Message = "Updates must reuse the previous install directory." },
    @{ Text = "LicenseFile={#SourceDir}\LICENSE"; Message = "Installer must display the bundled MIT license before installation." },
    @{ Text = "InfoBeforeFile=feature-highlights.zh-CN.txt"; Message = "Installer must show the Simplified Chinese feature highlights page." },
    @{ Text = "ShowLanguageDialog=no"; Message = "The installer ships one Simplified Chinese language and must not ask for a language." },
    @{ Text = "WizardStyle=modern dynamic windows11"; Message = "Installer must use the modern dynamic Windows 11 wizard style." },
    @{ Text = "WizardSizePercent=120"; Message = "Installer wizard must use 120 percent sizing." },
    @{ Text = "WizardKeepAspectRatio=yes"; Message = "Installer wizard must keep its aspect ratio while resizing." },
    @{ Text = "UninstallDisplayName={#AppDisplayName}"; Message = "Windows Installed apps must show the E-Detection display name." },
    @{ Text = "Uninstallable=yes"; Message = "The product must remain uninstallable from Windows." },
    @{ Text = "UninstallDisplayIcon={app}\{#AppExeName}"; Message = "The uninstall entry must keep the application icon." },
    @{ Text = "VersionInfoVersion={#AppVersion}.0"; Message = "Setup executable must carry a four-part version resource." },
    @{ Text = "VersionInfoCompany=E-Detection OSS"; Message = "Setup executable must carry the publisher name." },
    @{ Text = "VersionInfoDescription={#AppDisplayName} 安装程序"; Message = "Setup executable must carry a Chinese description." },
    @{ Text = "VersionInfoProductName={#AppDisplayName}"; Message = "Setup executable must carry the product name." },
    @{ Text = "VersionInfoProductVersion={#AppVersion}"; Message = "Setup executable must carry the product version." },
    @{ Text = "VersionInfoTextVersion={#AppVersion}"; Message = "Setup executable must carry the text version." },
    @{ Text = "VersionInfoCopyright=Copyright (C) E-Detection OSS"; Message = "Setup executable must carry the copyright notice." },
    @{ Text = "CloseApplications=yes"; Message = "Setup must keep the standard close-applications behavior." },
    @{ Text = "RestartApplications=no"; Message = "Setup must not silently restart the application." },
    @{ Text = "OutputBaseFilename=EDetection-Setup-{#RuntimeIdentifier}"; Message = "Output filename must use the stable native runtime name." },
    @{ Text = "[Languages]"; Message = "The installer must declare its Simplified Chinese language." },
    @{ Text = 'Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"'; Message = "The installer must use the built-in Simplified Chinese language file." },
    @{ Text = "[InstallDelete]"; Message = "InstallDelete section is required to clean stale product directories." },
    @{ Text = 'Type: filesandordirs; Name: "{app}\core"; Check: ShouldCleanExistingProductDirectory'; Message = "InstallDelete must remove the retired core directory on upgrade." },
    @{ Text = 'Type: filesandordirs; Name: "{app}\e_detection"; Check: ShouldCleanExistingProductDirectory'; Message = "InstallDelete must remove the retired implementation directory on upgrade." },
    @{ Text = 'Type: filesandordirs; Name: "{app}\python-runtime"; Check: ShouldCleanExistingProductDirectory'; Message = "InstallDelete must remove the retired runtime directory on upgrade." },
    @{ Text = 'Type: filesandordirs; Name: "{app}\python-wheelhouse"; Check: ShouldCleanExistingProductDirectory'; Message = "InstallDelete must remove the retired wheelhouse directory on upgrade." },
    @{ Text = "[UninstallRun]"; Message = "UninstallRun section is required for desktop cleanup." },
    @{ Text = 'Uninstall-Desktop.ps1"" -InstallDirectory ""{app}"" -CleanupOnly -Quiet'; Message = "UninstallRun must invoke cleanup-only desktop uninstall script." },
    @{ Text = 'Flags: runhidden waituntilterminated'; Message = "UninstallRun must wait for cleanup to finish." },
    @{ Text = 'RunOnceId: "CleanupUserStartupEntries"'; Message = "UninstallRun must be idempotent." },
    @{ Text = "[UninstallDelete]"; Message = "UninstallDelete must cover the app-local secrets file." },
    @{ Text = 'Type: files; Name: "{localappdata}\E-Detection\Desktop\secrets.dat"'; Message = "Uninstall must delete the app-local secret store." },
    @{ Text = 'Type: files; Name: "{localappdata}\E-Detection\Desktop\secrets.migrated"'; Message = "Uninstall must delete the secret migration marker." },
    @{ Text = "function IsUnsafeInstallDirectory"; Message = "Unsafe install directory guard is required." },
    @{ Text = "function LooksLikeExistingProductDirectory"; Message = "Installer must distinguish product directories from user folders." },
    @{ Text = "function IsInstallDirectoryAllowed"; Message = "Non-product install directory guard is required." },
    @{ Text = "function NextButtonClick"; Message = "Interactive installer must block unsafe directories before continuing." },
    @{ Text = "function PrepareToInstall"; Message = "Silent installer must block unsafe directories before install." },
    @{ Text = "procedure DeletePreviousInstallManifestFiles"; Message = "Manifest-based update cleanup is required." },
    @{ Text = "LoadStringsFromFile(AddBackslash(ExpandConstant('{app}')) + 'install-files.txt', Files)"; Message = "Update cleanup must read the installed package manifest." },
    @{ Text = "function IsSafeInstallManifestPath"; Message = "Manifest cleanup must validate relative paths." },
    @{ Text = "function ShouldPreserveInstallMarker"; Message = "Manifest cleanup must preserve product markers and uninstaller files." },
    @{ Text = "procedure CurStepChanged"; Message = "Installer must hook install-step cleanup." },
    @{ Text = "DeletePreviousInstallManifestFiles;"; Message = "Install step must run manifest-based cleanup." },
    @{ Text = "MaintenancePage: TInputOptionWizardPage"; Message = "Maintenance page variable is required." },
    @{ Text = "CreateInputOptionPage("; Message = "Installed users must get a maintenance/repair page." },
    @{ Text = "'修复或重新安装（保留设置与报告）'"; Message = "Maintenance page must offer a repair option." },
    @{ Text = "'卸载 E-Detection（默认保留设置）'"; Message = "Maintenance page must offer an uninstall option." },
    @{ Text = "MaintenancePage.SelectedValueIndex = 1"; Message = "Maintenance uninstall option must be handled explicitly." },
    @{ Text = "function ShouldSkipPage"; Message = "Maintenance page must be skippable on first install and silent runs." },
    @{ Text = "WizardSilent or (not IsProductInstalled)"; Message = "Maintenance page must only appear for installed, interactive runs." },
    @{ Text = "function UninstallExistingProduct"; Message = "Maintenance uninstall must invoke the standard uninstaller." },
    @{ Text = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LANG=chinesesimplified"; Message = "Maintenance uninstall must run silently in Simplified Chinese." }
)

foreach ($required in $requiredLiterals) {
    Assert-ContainsLiteral $content $required.Text $required.Message
}

Assert-MatchesRegex `
    $content `
    "function\s+NextButtonClick[\s\S]*?IsUnsafeInstallDirectory\(WizardDirValue\)[\s\S]*?IsInstallDirectoryAllowed\(WizardDirValue\)" `
    "NextButtonClick must check unsafe directories and non-product directories."

Assert-MatchesRegex `
    $content `
    "function\s+PrepareToInstall[\s\S]*?IsUnsafeInstallDirectory\(WizardDirValue\)[\s\S]*?IsInstallDirectoryAllowed\(WizardDirValue\)" `
    "PrepareToInstall must check unsafe directories and non-product directories for silent installs."

Assert-MatchesRegex `
    $content `
    "function\s+IsUnsafeInstallDirectory[\s\S]*?UnsafeInstallRootOverride[\s\S]*?commonpf[\s\S]*?commonpf32" `
    "Unsafe install directory guard must include smoke override and machine Program Files locations."

Assert-MatchesRegex `
    $content `
    "function\s+IsUnsafeInstallDirectory[\s\S]*?DriveRoot[\s\S]*?USERPROFILE[\s\S]*?userdesktop[\s\S]*?UnsafeInstallRootOverride[\s\S]*?commonpf[\s\S]*?commonpf32" `
    "Unsafe install directory guard must reject drive roots, user roots, desktop, smoke override, and machine Program Files locations."

Assert-DoesNotMatch `
    $content `
    "ExpandConstant\('\{autopf\}'\)" `
    "The default per-user directory under {localappdata}\Programs must not be rejected as an unsafe Program Files location."

Assert-ContainsLiteral $content '#define AppExeName "E-Detection.exe"' "Unexpected desktop entry point."
$recognition = [regex]::Match($content, '(?s)function LooksLikeExistingProductDirectory.*?end;').Value
foreach ($pair in @(
    @{ Exe = '{#AppExeName}'; Dll = 'E-Detection.dll' },
    @{ Exe = 'EDetection.exe'; Dll = 'EDetection.dll' },
    @{ Exe = 'EDetection.Desktop.exe'; Dll = 'EDetection.Desktop.dll' }
)) {
    $exe = [regex]::Escape("FileExists(AddBackslash(Dir) + '$($pair.Exe)')")
    $dll = [regex]::Escape("FileExists(AddBackslash(Dir) + '$($pair.Dll)')")
    Assert-MatchesRegex $recognition "(?s)$exe\s+and\s+\((?:(?!\)\s+or\s+\().)*?$dll" "Missing executable and marker check for $($pair.Exe)."
}

Assert-MatchesRegex `
    $content `
    "function\s+IsInstallDirectoryAllowed[\s\S]*?not DirExists\(Dir\)[\s\S]*?IsDirectoryEmpty\(Dir\)[\s\S]*?LooksLikeExistingProductDirectory\(Dir\)" `
    "Installer must allow only missing directories, empty directories, or existing product directories."

Assert-MatchesRegex `
    $content `
    "procedure\s+DeletePreviousInstallManifestFiles[\s\S]*?IsSafeInstallManifestPath\(RelativePath\)[\s\S]*?not ShouldPreserveInstallMarker\(RelativePath\)[\s\S]*?DeleteFile\(TargetPath\)" `
    "Manifest cleanup must validate paths, preserve markers, and delete stale files."

Assert-MatchesRegex `
    $content `
    "function\s+NextButtonClick[\s\S]*?CurPageID\s*=\s*MaintenancePage\.ID[\s\S]*?MaintenancePage\.SelectedValueIndex\s*=\s*1[\s\S]*?UninstallExistingProduct[\s\S]*?Abort" `
    "Maintenance uninstall must run the standard uninstaller and abort setup without reinstalling."

# The installer must keep the stable per-user AppId and must not introduce a
# second-instance mutex that would block repairs while the app is running.
Assert-DoesNotMatch $content "(?m)^\s*AppMutex\s*=" "Installer must not add an AppMutex."

$installDeleteSection = [regex]::Match($content, "(?ms)^\[InstallDelete\]\s*(?<body>.*?)(?=^\[)")
if (!$installDeleteSection.Success) {
    throw "Installer static check failed: InstallDelete section could not be parsed."
}

$unprotectedInstallDeleteLines = @(
    $installDeleteSection.Groups["body"].Value -split "\r?\n" |
        Where-Object { $_.TrimStart().StartsWith("Type:", [System.StringComparison]::OrdinalIgnoreCase) } |
        Where-Object { $_.IndexOf("Check: ShouldCleanExistingProductDirectory", [System.StringComparison]::OrdinalIgnoreCase) -lt 0 }
)
if ($unprotectedInstallDeleteLines.Count -gt 0) {
    throw "Installer static check failed: every InstallDelete entry must be protected by ShouldCleanExistingProductDirectory. $($unprotectedInstallDeleteLines -join '; ')"
}

$languagesSection = [regex]::Match($content, "(?ms)^\[Languages\]\s*(?<body>.*?)(?=^\[)")
if (!$languagesSection.Success) {
    throw "Installer static check failed: Languages section could not be parsed."
}

$languageNames = @(
    [regex]::Matches($languagesSection.Groups["body"].Value, '(?m)^\s*Name:\s*"(?<name>[^"]+)"') |
        ForEach-Object { $_.Groups["name"].Value }
)
if ($languageNames.Count -ne 1 -or $languageNames[0] -ne "chinesesimplified") {
    throw "Installer static check failed: expected exactly one Simplified Chinese language, found: $($languageNames -join ', ')"
}

# The feature highlights page is a separate UTF-8 (BOM) text file so Chinese
# renders correctly in Inno Setup's InfoBeforeFile page.
$featureHighlightsPath = Join-Path $installerDirectory "feature-highlights.zh-CN.txt"
if (!(Test-Path -LiteralPath $featureHighlightsPath)) {
    throw "Installer static check failed: feature highlights were not found at $featureHighlightsPath"
}

$featureHighlightsBytes = [System.IO.File]::ReadAllBytes($featureHighlightsPath)
if ($featureHighlightsBytes.Length -lt 3 -or
    $featureHighlightsBytes[0] -ne 0xEF -or
    $featureHighlightsBytes[1] -ne 0xBB -or
    $featureHighlightsBytes[2] -ne 0xBF) {
    throw "Installer static check failed: $featureHighlightsPath must start with a UTF-8 BOM."
}

$strictUtf8 = [System.Text.UTF8Encoding]::new($false, $true)
try {
    $featureHighlights = $strictUtf8.GetString($featureHighlightsBytes, 3, $featureHighlightsBytes.Length - 3)
}
catch {
    throw "Installer static check failed: $featureHighlightsPath is not valid UTF-8. $($_.Exception.Message)"
}

if ($featureHighlights -match [char]0xFFFD) {
    throw "Installer static check failed: $featureHighlightsPath contains replacement characters."
}
if ($featureHighlights -notmatch '软件特色' -or $featureHighlights -notmatch '原生检测核心') {
    throw "Installer static check failed: feature highlights must contain Simplified Chinese product highlights."
}

# Uninstall behavior: the setup uninstaller runs the cleanup-only script and
# must preserve user settings by default.  Uninstall-Desktop.ps1 owns the
# explicit -RemoveSettings switch and must honor it even when it delegates to
# the Inno uninstaller.
$uninstallScriptPath = Join-Path $scriptDir "..\desktop\scripts\Uninstall-Desktop.ps1"
$uninstallScript = Get-Content -LiteralPath $uninstallScriptPath -Raw
Assert-ContainsLiteral $uninstallScript '[switch]$RemoveSettings' "Uninstall-Desktop.ps1 must expose -RemoveSettings."
Assert-ContainsLiteral $uninstallScript 'Remove-Item -LiteralPath $settingsDirectory -Recurse -Force' "Uninstall-Desktop.ps1 must delete the settings directory when -RemoveSettings is set."
Assert-ContainsLiteral $uninstallScript 'function Remove-SavedSecrets' "Uninstall-Desktop.ps1 must own secret-store cleanup."
Assert-ContainsLiteral $uninstallScript 'secrets.dat' "Uninstall-Desktop.ps1 must delete secrets.dat."
Assert-ContainsLiteral $uninstallScript 'secrets.migrated' "Uninstall-Desktop.ps1 must delete the secret migration marker."
Assert-ContainsLiteral $uninstallScript 'secrets.dat.corrupt-*' "Uninstall-Desktop.ps1 must clean quarantined secret files."
Assert-ContainsLiteral $uninstallScript 'Windows.Security.Credentials.PasswordVault' "Uninstall-Desktop.ps1 must clean legacy Credential Locker entries."
Assert-MatchesRegex `
    $uninstallScript `
    '(?ms)Assert-SafeInstallDirectory \$installFull\s*\r?\nRemove-SavedSecrets' `
    "Secret cleanup must run for normal and -CleanupOnly uninstalls."
$uninstallDelegationPattern = 'if\s*\(Invoke-InnoUninstallerIfAvailable\)\s*\{[\s\S]*?\$RemoveSettings[\s\S]*?Remove-Item -LiteralPath \$settingsDirectory'
Assert-MatchesRegex `
    $uninstallScript `
    $uninstallDelegationPattern `
    "Uninstall-Desktop.ps1 must delete user settings after delegating to the Inno uninstaller."
Assert-DoesNotMatch $content "Parameters:.*-RemoveSettings" "Normal setup uninstall must preserve user settings; -RemoveSettings belongs to the script."
Assert-MatchesRegex `
    $content `
    "(?ms)^\[UninstallRun\].*?-CleanupOnly -Quiet" `
    "Normal setup uninstall must run the cleanup-only script without deleting settings."

$result = [pscustomobject]@{
    InstallerScriptPath = $installerScriptFull
    FeatureHighlightsPath = $featureHighlightsPath
    Language = $languageNames[0]
    CheckedAt = (Get-Date).ToString("o")
    Passed = $true
}

$result | ConvertTo-Json
