using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public readonly record struct NotificationDeliveryPlan(bool ShowDesktop, bool ForwardToRemote);

/// <summary>
/// Keeps the local toast decision separate from remote forwarding.  The
/// desktop notification switch must only control the local toast; push
/// channels are independent and must keep working when it is off.
/// </summary>
public static class NotificationDeliveryPolicy
{
    public static NotificationDeliveryPlan Resolve(
        DesktopNotificationRequest request,
        bool desktopNotificationsEnabled,
        bool anyRemoteChannelEnabled) =>
        new(
            ShowDesktop: desktopNotificationsEnabled,
            ForwardToRemote: request.ForwardToRemoteNotifications
                && anyRemoteChannelEnabled);

    public static NotificationDeliveryPlan Resolve(
        DesktopNotificationRequest request,
        bool desktopNotificationsEnabled,
        bool ntfyNotificationsEnabled,
        bool barkNotificationsEnabled) =>
        Resolve(
            request,
            desktopNotificationsEnabled,
            ntfyNotificationsEnabled || barkNotificationsEnabled);
}
