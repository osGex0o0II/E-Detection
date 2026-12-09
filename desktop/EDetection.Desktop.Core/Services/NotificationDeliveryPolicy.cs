using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public readonly record struct NotificationDeliveryPlan(bool ShowDesktop, bool ForwardToRemote);

/// <summary>
/// Keeps the local toast decision separate from remote forwarding.  The
/// desktop notification switch must only control the local toast; ntfy and
/// Bark are independent channels and must keep working when it is off.
/// </summary>
public static class NotificationDeliveryPolicy
{
    public static NotificationDeliveryPlan Resolve(
        DesktopNotificationRequest request,
        bool desktopNotificationsEnabled,
        bool ntfyNotificationsEnabled,
        bool barkNotificationsEnabled) =>
        new(
            ShowDesktop: desktopNotificationsEnabled,
            ForwardToRemote: request.ForwardToRemoteNotifications
                && (ntfyNotificationsEnabled || barkNotificationsEnabled));
}
