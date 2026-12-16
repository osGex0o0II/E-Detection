namespace EDetection.Desktop.Services;

/// <summary>
/// Distinguishes a published package from a development output before checking
/// application files.  Debug/bin runs do not carry release-info.txt,
/// install-files.txt or the release smoke scripts, so treating every missing
/// optional release file as damage produced a false "应用文件不完整" warning in
/// About.  Core UI files are still checked in both modes.
/// </summary>
public static class DesktopPackageHealth
{
    private const string ReleaseInfoFileName = "release-info.txt";
    private const string DevelopmentRuntimeConfigFileName = "E-Detection.runtimeconfig.dev.json";

    private static readonly string[] CorePackageFiles =
    [
        "E-Detection.exe",
        "E-Detection.dll",
        "EDetection.NativeCore.dll",
        "EDetection.Desktop.Core.dll",
        "EDetection.Domain.dll",
        "EDetection.Infrastructure.dll",
        "Assets\\Icons\\app.ico",
        "Assets\\Icons\\running.ico",
        "App.xbf",
        "MainWindow.xbf",
        "E-Detection.pri",
        "Styles\\Common.xbf",
        "Views\\AppShellView.xbf",
        "Views\\DetectionWorkbenchView.xbf",
        "Views\\RunSetupView.xbf",
        "Views\\SettingsView.xbf",
        "Views\\Settings\\AboutSettingsSection.xbf",
        "Views\\Settings\\DetectionRulesSettingsSection.xbf",
        "Views\\Settings\\PushChannelsSettingsSection.xbf",
        "Controls\\PoetryStatusView.xbf",
        "Controls\\InlineStatusRow.xbf",
        "Controls\\BrandMark.xbf",
    ];

    private static readonly string[] ReleasePackageFiles =
    [
        .. CorePackageFiles,
        "config.json",
        "DesktopPathSafety.ps1",
        "DesktopUiAutomation.ps1",
        "Install-Desktop.ps1",
        "Update-DesktopEntryPoint.ps1",
        "Uninstall-Desktop.ps1",
        "Test-DesktopPackageHealth.ps1",
        "Test-DesktopVisualSmoke.ps1",
        "Test-DesktopTrayMenuSmoke.ps1",
        "Test-DesktopSingleInstanceSmoke.ps1",
        "Test-DesktopSessionEndingSmoke.ps1",
        "Test-DesktopStartupIntegrationSmoke.ps1",
        "Test-DesktopRunStateSmoke.ps1",
        "Test-DesktopRunCompletionSmoke.ps1",
        "Test-DesktopNativeRunReportSmoke.ps1",
        "Test-DesktopSettingsSmoke.ps1",
        "Test-DesktopSettingsTextScaleSmoke.ps1",
        "Test-DesktopInstallSmoke.ps1",
        "Test-DesktopDiagnosticsRedactionSmoke.ps1",
        "Test-DesktopSignatureStatus.ps1",
        "Test-DesktopScriptSafetySmoke.ps1",
        ReleaseInfoFileName,
        "install-files.txt",
        "INSTALL.txt",
        "LICENSE",
        "THIRD-PARTY-NOTICES.md",
    ];

    public static string BuildPackageText(string? baseDirectory = null)
    {
        var packageRoot = baseDirectory ?? AppContext.BaseDirectory;
        if (IsDevelopmentBuild(packageRoot))
        {
            // A development output may legitimately lack the published
            // helper scripts and release metadata.  Only the pieces required
            // to launch the UI are checked, and the result says so instead of
            // recommending a reinstall.
            return HasMissingFiles(packageRoot, CorePackageFiles)
                ? "开发版文件不完整，请重新构建"
                : "开发版运行（未检查发布附加文件）";
        }

        return HasMissingFiles(packageRoot, ReleasePackageFiles)
            ? "应用文件不完整，请重新安装"
            : "应用文件完整";
    }

    public static bool IsDevelopmentBuild(string? baseDirectory = null)
    {
        var packageRoot = baseDirectory ?? AppContext.BaseDirectory;
        return File.Exists(Path.Combine(packageRoot, DevelopmentRuntimeConfigFileName))
            && !File.Exists(Path.Combine(packageRoot, ReleaseInfoFileName));
    }

    private static bool HasMissingFiles(string packageRoot, IReadOnlyList<string> requiredFiles) =>
        requiredFiles.Any(file => !File.Exists(Path.Combine(packageRoot, file)));
}
