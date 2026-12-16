using EDetection.Desktop.Models;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;

namespace EDetection.Desktop.Services;

public sealed class DesktopNotificationService
{
    private const string ActionKey = "action";
    private const string ReportPathKey = "reportPath";
    private const string ActionUrlKey = "actionUrl";

    private AppNotificationManager? _manager;

    public event EventHandler<DesktopNotificationActivation>? Activated;

    public bool Register()
    {
        if (_manager is not null) return true;

        AppNotificationManager? manager = null;
        try
        {
            if (!AppNotificationManager.IsSupported()) return false;

            manager = AppNotificationManager.Default;
            manager.NotificationInvoked += NotificationInvoked;
            var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", "app.ico");
            if (File.Exists(iconPath))
            {
                manager.Register("E-Detection", new Uri(iconPath));
            }
            else
            {
                manager.Register();
            }

            _manager = manager;
            return true;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.WriteException("Notification registration failed", ex);
            if (manager is not null) Detach(manager);
            return false;
        }
    }

    private void Detach(AppNotificationManager manager)
    {
        try
        {
            manager.NotificationInvoked -= NotificationInvoked;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.WriteException("Notification handler cleanup failed", ex);
        }
    }

    public void Unregister()
    {
        if (_manager is not { } manager) return;
        _manager = null;
        Detach(manager);
        try
        {
            manager.Unregister();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.WriteException("Notification unregistration failed", ex);
        }
    }

    public bool Show(DesktopNotificationRequest request)
    {
        if (!Register() || _manager is not { } manager) return false;

        try
        {
            if (manager.Setting is not AppNotificationSetting.Enabled)
            {
                return false;
            }

            var defaultAction = string.IsNullOrWhiteSpace(request.ActionUrl)
                ? DesktopNotificationActivation.OpenWorkbenchAction
                : DesktopNotificationActivation.OpenUpdateAction;
            var builder = new AppNotificationBuilder()
                .AddArgument(ActionKey, defaultAction)
                .AddText(request.Title)
                .AddText(request.Message)
                .SetAttributionText("E-Detection");

            if (!string.IsNullOrWhiteSpace(request.ActionUrl))
            {
                var actionText = request.Kind is DesktopNotificationKind.Update
                    ? "打开下载页面"
                    : "打开详情";
                builder.AddArgument(ActionUrlKey, request.ActionUrl)
                    .AddButton(new AppNotificationButton(actionText)
                        .AddArgument(ActionKey, DesktopNotificationActivation.OpenUpdateAction)
                        .AddArgument(ActionUrlKey, request.ActionUrl));
            }
            else
            {
                builder.AddButton(new AppNotificationButton("打开工作台")
                    .AddArgument(ActionKey, DesktopNotificationActivation.OpenWorkbenchAction));
            }

            if (!string.IsNullOrWhiteSpace(request.ReportPath))
            {
                builder.AddButton(new AppNotificationButton("打开报告")
                    .AddArgument(ActionKey, DesktopNotificationActivation.OpenReportAction)
                    .AddArgument(ReportPathKey, request.ReportPath));
            }

            if (request.Kind is DesktopNotificationKind.Error)
            {
                builder.SetScenario(AppNotificationScenario.Urgent);
            }

            var notification = builder.BuildNotification();
            notification.Tag = request.Kind is DesktopNotificationKind.Update ? "update" : "detection";
            notification.Group = request.Kind is DesktopNotificationKind.Update ? "updates" : "runs";
            notification.ExpiresOnReboot = true;
            manager.Show(notification);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private void NotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args)
    {
        try
        {
            var action = args.Arguments.TryGetValue(ActionKey, out var actionValue)
                ? actionValue
                : DesktopNotificationActivation.OpenWorkbenchAction;
            var reportPath = args.Arguments.TryGetValue(ReportPathKey, out var reportPathValue)
                ? reportPathValue
                : null;
            var actionUrl = args.Arguments.TryGetValue(ActionUrlKey, out var actionUrlValue)
                ? actionUrlValue
                : null;

            Activated?.Invoke(
                this,
                new DesktopNotificationActivation(action, reportPath, actionUrl));
        }
        catch
        {
        }
    }
}
