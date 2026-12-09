using EDetection.Desktop.Models;
using Microsoft.Win32;
using Microsoft.Windows.AppNotifications;

namespace EDetection.Desktop.Services;

public sealed class DesktopHealthService
{
    private static readonly string[] CommonRequiredPackageFiles =
    [
        "EDetection.exe",
        "config.json",
        Path.Combine("Assets", "Icons", "app.ico"),
        Path.Combine("Assets", "Icons", "running.ico"),
        "App.xbf",
        "MainWindow.xbf",
        "EDetection.pri",
        Path.Combine("Styles", "Common.xbf"),
        Path.Combine("Views", "AppShellView.xbf"),
        Path.Combine("Views", "DetectionWorkbenchView.xbf"),
        Path.Combine("Views", "RunSetupView.xbf"),
        Path.Combine("Views", "SettingsView.xbf"),
        "Install-Desktop.ps1",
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
        "Test-DesktopInstallSmoke.ps1",
        "Test-DesktopDiagnosticsRedactionSmoke.ps1",
        "Test-DesktopSignatureStatus.ps1",
        "release-info.txt",
        "install-files.txt",
        "INSTALL.txt",
    ];

    public DesktopHealthSnapshot Build(
        StartupIntegrationSnapshot startupStatus,
        SettingsService settings)
    {
        var notificationText = BuildNotificationText();
        var startupText = startupStatus.StatusText;
        var settingsText = BuildSettingsText(settings);
        var packageText = BuildPackageText();
        const string backendText = "检测功能";
        var installText = BuildInstallText();
        var attentionItems = CollectAttention(
            ("系统通知", notificationText),
            ("登录自启动", startupText),
            ("设置保存位置", settingsText),
            ("应用文件", packageText),
            ("检测功能", backendText),
            ("安装状态", installText));

        return new DesktopHealthSnapshot(
            BuildSummaryText(attentionItems),
            notificationText,
            startupText,
            settingsText,
            packageText,
            backendText,
            installText);
    }

    private static string BuildSummaryText(IReadOnlyList<string> attentionItems) =>
        attentionItems.Count == 0
            ? "应用状态正常"
            : $"有 {attentionItems.Count} 项需要检查，请打开“关于”中的诊断";

    private static IReadOnlyList<string> CollectAttention(
        params (string Label, string Value)[] values) =>
        values
            .Where(item => NeedsAttention(item.Value))
            .Select(item => item.Label)
            .ToArray();

    private static bool NeedsAttention(string value) =>
        value.Contains("不可用", StringComparison.OrdinalIgnoreCase)
        || value.Contains("不支持", StringComparison.OrdinalIgnoreCase)
        || value.Contains("关闭", StringComparison.OrdinalIgnoreCase)
        || value.Contains("失败", StringComparison.OrdinalIgnoreCase)
        || value.Contains("不完整", StringComparison.OrdinalIgnoreCase)
        || value.Contains("缺失", StringComparison.OrdinalIgnoreCase);

    private static string BuildNotificationText()
    {
        try
        {
            if (!AppNotificationManager.IsSupported())
            {
                return "当前系统不支持桌面通知";
            }

            return AppNotificationManager.Default.Setting switch
            {
                AppNotificationSetting.Enabled => "系统通知可用",
                AppNotificationSetting.DisabledForApplication => "系统通知被应用设置关闭",
                AppNotificationSetting.DisabledForUser => "系统通知被用户关闭",
                AppNotificationSetting.DisabledByGroupPolicy => "系统通知被组策略关闭",
                AppNotificationSetting.DisabledByManifest => "系统通知被清单配置关闭",
                _ => $"系统通知状态: {AppNotificationManager.Default.Setting}",
            };
        }
        catch (Exception ex)
        {
            return $"系统通知检查失败 · {ex.Message}";
        }
    }

    private static string BuildSettingsText(SettingsService settings) =>
        settings.StoreStatusText;

    public static string BuildPackageText(string? baseDirectory = null)
    {
        var packageRoot = baseDirectory ?? AppContext.BaseDirectory;
        var requiredPackageFiles = CommonRequiredPackageFiles;
        var missing = requiredPackageFiles
            .Where(file => !File.Exists(Path.Combine(packageRoot, file)))
            .ToArray();
        return missing.Length == 0
            ? "应用文件完整"
            : "应用文件不完整，请重新安装";
    }

    private static string BuildInstallText()
    {
        var appPathsKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\EDetection.exe";
        using var key = Registry.CurrentUser.OpenSubKey(appPathsKey, writable: false);
        var registeredPath = key?.GetValue("") as string;
        var processPath = Environment.ProcessPath ?? "";
        if (!string.IsNullOrWhiteSpace(registeredPath)
            && string.Equals(registeredPath, processPath, StringComparison.OrdinalIgnoreCase))
        {
            return "已安装";
        }

        return "便携版";
    }

}
