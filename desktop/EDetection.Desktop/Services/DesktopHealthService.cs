using EDetection.Desktop.Models;
using Microsoft.Win32;
using Microsoft.Windows.AppNotifications;

namespace EDetection.Desktop.Services;

public sealed class DesktopHealthService
{
    public DesktopHealthSnapshot Build(
        StartupIntegrationSnapshot startupStatus,
        SettingsService settings)
    {
        var notificationText = BuildNotificationText();
        var startupText = startupStatus.StatusText;
        var settingsText = BuildSettingsText(settings);
        var packageText = DesktopPackageHealth.BuildPackageText();
        const string backendText = "检测功能可用";
        var installText = BuildInstallText();
        // Only the four rows rendered in the About card may contribute to the
        // visible summary.  Settings and backend still travel in
        // DesktopHealthSnapshot for the copied diagnostics.
        var attentionItems = DesktopHealthPolicy.CollectAttention(
            ("系统通知", notificationText),
            ("登录自启动", startupText),
            ("应用文件", packageText),
            ("安装状态", installText));

        return new DesktopHealthSnapshot(
            DesktopHealthPolicy.BuildSummaryText(attentionItems.Count),
            notificationText,
            startupText,
            settingsText,
            packageText,
            backendText,
            installText,
            attentionItems.Count);
    }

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
                AppNotificationSetting.DisabledByManifest => "系统通知被应用配置关闭",
                _ => "系统通知状态异常",
            };
        }
        catch (Exception)
        {
            return "系统通知状态异常";
        }
    }

    private static string BuildSettingsText(SettingsService settings) =>
        settings.StoreStatusText;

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
