using System.Text;
using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class InstallerContractTests
{
    private static readonly string Desktop = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
    private static readonly string Setup = File.ReadAllText(Path.Combine(Desktop, "installer/E-Detection.Desktop.iss"));
    private static readonly string Cleanup = File.ReadAllText(Path.Combine(Desktop, "scripts/Uninstall-Desktop.ps1"));

    [Fact]
    public void SetupRetainsProductIdentityAndMaintenanceGuards()
    {
        string[] required =
        [
            "#ifndef UnsafeInstallRootOverride",
            "#define UnsafeInstallRootOverride",
            "#define UnsafeInstallRootOverride \"\"",
            "AppId={{0EAA42D9-6459-480D-9EB8-5FA69C9BADBB}",
            "#define AppDisplayName \"E-Detection\"",
            "DefaultDirName={localappdata}\\Programs\\EDetection",
            "PrivilegesRequired=lowest",
            "DisableDirPage=no",
            "UsePreviousAppDir=yes",
            "LicenseFile={#SourceDir}\\LICENSE",
            "InfoBeforeFile=feature-highlights.zh-CN.txt",
            "ShowLanguageDialog=no",
            "WizardStyle=modern dynamic windows11",
            "WizardSizePercent=120",
            "WizardKeepAspectRatio=yes",
            "UninstallDisplayName={#AppDisplayName}",
            "Uninstallable=yes",
            "UninstallDisplayIcon={app}\\{#AppExeName}",
            "VersionInfoVersion={#AppVersion}.0",
            "VersionInfoCompany=E-Detection OSS",
            "VersionInfoDescription={#AppDisplayName} 安装程序",
            "VersionInfoProductName={#AppDisplayName}",
            "VersionInfoProductVersion={#AppVersion}",
            "VersionInfoTextVersion={#AppVersion}",
            "VersionInfoCopyright=Copyright (C) E-Detection OSS",
            "CloseApplications=yes",
            "RestartApplications=no",
            "OutputBaseFilename=E-Detection-Setup",
            "[Languages]",
            "Name: \"chinesesimplified\"; MessagesFile: \"compiler:Languages\\ChineseSimplified.isl\"",
            "[InstallDelete]",
            "Type: filesandordirs; Name: \"{app}\\core\"; Check: ShouldCleanExistingProductDirectory",
            "Type: filesandordirs; Name: \"{app}\\e_detection\"; Check: ShouldCleanExistingProductDirectory",
            "Type: filesandordirs; Name: \"{app}\\python-runtime\"; Check: ShouldCleanExistingProductDirectory",
            "Type: filesandordirs; Name: \"{app}\\python-wheelhouse\"; Check: ShouldCleanExistingProductDirectory",
            "[UninstallRun]",
            "--cleanup-startup",
            "--migrate-startup",
            "Excludes: \"*.ps1,install-files.txt\"",
            "Flags: runhidden waituntilterminated",
            "RunOnceId: \"CleanupUserStartupEntries\"",
            "[UninstallDelete]",
            "Type: files; Name: \"{%LOCALAPPDATA|{localappdata}}\\E-Detection\\Desktop\\secrets.dat\"",
            "Type: files; Name: \"{%LOCALAPPDATA|{localappdata}}\\E-Detection\\Desktop\\secrets.migrated\"",
            "function IsUnsafeInstallDirectory",
            "function LooksLikeExistingProductDirectory",
            "function IsInstallDirectoryAllowed",
            "function NextButtonClick",
            "function PrepareToInstall",
            "procedure DeletePreviousInstallManifestFiles",
            "LoadStringsFromFile(AddBackslash(ExpandConstant('{app}')) + 'install-files.txt', Files)",
            "function IsSafeInstallManifestPath",
            "function ShouldPreserveInstallMarker",
            "procedure CurStepChanged",
            "DeletePreviousInstallManifestFiles;",
            "MaintenancePage: TInputOptionWizardPage",
            "CreateInputOptionPage(",
            "'修复或重新安装（保留设置与报告）'",
            "'卸载 E-Detection（默认保留设置）'",
            "MaintenancePage.SelectedValueIndex = 1",
            "function ShouldSkipPage",
            "WizardSilent or (not IsProductInstalled)",
            "function UninstallExistingProduct",
            "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /LANG=chinesesimplified",
            "#define AppExeName \"E-Detection.exe\"",
        ];
        foreach (var text in required) Assert.Contains(text, Setup, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CleanupPreservesSettingsUnlessExplicitlyRequested()
    {
        Assert.Contains("[switch]$RemoveSettings", Cleanup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Remove-Item -LiteralPath $settingsDirectory -Recurse -Force", Cleanup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("function Remove-SavedSecrets", Cleanup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secrets.dat", Cleanup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secrets.migrated", Cleanup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secrets.dat.corrupt-*", Cleanup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Windows.Security.Credentials.PasswordVault", Cleanup, StringComparison.OrdinalIgnoreCase);
        Assert.Matches(@"(?i)if\s*\(Invoke-InnoUninstallerIfAvailable\)\s*\{[\s\S]*?\$RemoveSettings[\s\S]*?Remove-Item -LiteralPath \$settingsDirectory", Cleanup);
    }

    [Fact]
    public void InstallerChecksPathsAndDelegatesUninstall()
    {
        Assert.Matches(@"(?i)function\s+NextButtonClick[\s\S]*?IsUnsafeInstallDirectory\(WizardDirValue\)[\s\S]*?IsInstallDirectoryAllowed\(WizardDirValue\)", Setup);
        Assert.Matches(@"(?i)function\s+PrepareToInstall[\s\S]*?IsUnsafeInstallDirectory\(WizardDirValue\)[\s\S]*?IsInstallDirectoryAllowed\(WizardDirValue\)", Setup);
        Assert.Matches(@"(?i)function\s+IsUnsafeInstallDirectory[\s\S]*?UnsafeInstallRootOverride[\s\S]*?commonpf[\s\S]*?commonpf32", Setup);
        Assert.Matches(@"(?i)function\s+IsUnsafeInstallDirectory[\s\S]*?DriveRoot[\s\S]*?USERPROFILE[\s\S]*?userdesktop[\s\S]*?UnsafeInstallRootOverride[\s\S]*?commonpf[\s\S]*?commonpf32", Setup);
        Assert.DoesNotMatch(@"(?i)ExpandConstant\('\{autopf\}'\)", Setup);
        Assert.Matches(@"(?i)function\s+IsInstallDirectoryAllowed[\s\S]*?not DirExists\(Dir\)[\s\S]*?IsDirectoryEmpty\(Dir\)[\s\S]*?LooksLikeExistingProductDirectory\(Dir\)", Setup);
        Assert.Matches(@"(?i)procedure\s+DeletePreviousInstallManifestFiles[\s\S]*?IsSafeInstallManifestPath\(RelativePath\)[\s\S]*?not ShouldPreserveInstallMarker\(RelativePath\)[\s\S]*?DeleteFile\(TargetPath\)", Setup);
        Assert.Matches(@"(?i)function\s+NextButtonClick[\s\S]*?CurPageID\s*=\s*MaintenancePage\.ID[\s\S]*?MaintenancePage\.SelectedValueIndex\s*=\s*1[\s\S]*?UninstallExistingProduct[\s\S]*?Abort", Setup);
        Assert.DoesNotMatch(@"(?i)(?m)^\s*AppMutex\s*=", Setup);
        Assert.Matches(@"(?i)(?ms)Assert-SafeInstallDirectory \$installFull\s*\r?\nRemove-SavedSecrets", Cleanup);
        Assert.DoesNotContain("powershell.exe", Setup, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("if (CurUninstallStep = usPostUninstall) and RemoveSettingsRequested then", Setup);
        Assert.DoesNotMatch(@"(?i)Parameters:.*-RemoveSettings", Setup);
        Assert.Matches(@"(?i)(?ms)^\[UninstallRun\].*?--cleanup-startup", Setup);
    }

    [Theory]
    [InlineData("{#AppExeName}", "E-Detection.dll")]
    [InlineData("EDetection.exe", "EDetection.dll")]
    [InlineData("EDetection.Desktop.exe", "EDetection.Desktop.dll")]
    public void RequiresMatchingProductMarkers(string exe, string dll)
    {
        static string Exists(string file) => Regex.Escape($"FileExists(AddBackslash(Dir) + '{file}')");
        var recognition = Regex.Match(Setup, @"(?s)function LooksLikeExistingProductDirectory.*?end;").Value;
        Assert.Matches($@"(?is){Exists(exe)}\s+and\s+\((?:(?!\)\s+or\s+\().)*?{Exists(dll)}", recognition);
    }

    [Fact]
    public void CleanupIsGuardedAndOnlyChineseIsShipped()
    {
        static string Section(string name)
        {
            var match = Regex.Match(Setup, $@"(?ms)^\[{name}\]\s*(.*?)(?=^\[)");
            Assert.True(match.Success, name);
            return match.Groups[1].Value;
        }
        foreach (var line in Section("InstallDelete").Split('\n'))
            if (line.TrimStart().StartsWith("Type:", StringComparison.OrdinalIgnoreCase))
                Assert.Contains("Check: ShouldCleanExistingProductDirectory", line, StringComparison.OrdinalIgnoreCase);
        var names = Regex.Matches(Section("Languages"), "(?m)^\\s*Name:\\s*\"([^\"]+)\"");
        Assert.Equal("chinesesimplified", Assert.Single(names.Cast<Match>()).Groups[1].Value);
    }

    [Fact]
    public void HighlightsUseUtf8WithBom()
    {
        var bytes = File.ReadAllBytes(Path.Combine(Desktop, "installer/feature-highlights.zh-CN.txt"));
        Assert.True(bytes.AsSpan().StartsWith(Encoding.UTF8.Preamble));
        var text = new UTF8Encoding(false, true).GetString(bytes);
        Assert.DoesNotContain("\uFFFD", text);
        Assert.Contains("软件特色", text);
        Assert.Contains("原生检测核心", text);
    }
}
