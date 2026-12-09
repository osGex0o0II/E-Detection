using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class NotificationDeliveryPolicyTests
{
    [Fact]
    public void DesktopOff_NtfyOn_StillForwardsRemote()
    {
        var plan = NotificationDeliveryPolicy.Resolve(
            CreateRequest(),
            desktopNotificationsEnabled: false,
            ntfyNotificationsEnabled: true,
            barkNotificationsEnabled: false);

        Assert.False(plan.ShowDesktop);
        Assert.True(plan.ForwardToRemote);
    }

    [Fact]
    public void DesktopOff_BarkOn_StillForwardsRemote()
    {
        var plan = NotificationDeliveryPolicy.Resolve(
            CreateRequest(),
            desktopNotificationsEnabled: false,
            ntfyNotificationsEnabled: false,
            barkNotificationsEnabled: true);

        Assert.False(plan.ShowDesktop);
        Assert.True(plan.ForwardToRemote);
    }

    [Fact]
    public void DesktopOff_NoRemoteEnabled_DeliversNothing()
    {
        var plan = NotificationDeliveryPolicy.Resolve(
            CreateRequest(),
            desktopNotificationsEnabled: false,
            ntfyNotificationsEnabled: false,
            barkNotificationsEnabled: false);

        Assert.False(plan.ShowDesktop);
        Assert.False(plan.ForwardToRemote);
    }

    [Fact]
    public void DesktopOn_NoRemoteEnabled_ShowsOnlyTheLocalToast()
    {
        var plan = NotificationDeliveryPolicy.Resolve(
            CreateRequest(),
            desktopNotificationsEnabled: true,
            ntfyNotificationsEnabled: false,
            barkNotificationsEnabled: false);

        Assert.True(plan.ShowDesktop);
        Assert.False(plan.ForwardToRemote);
    }

    [Fact]
    public void ExplicitLocalTestNotification_DoesNotForwardRemote()
    {
        var plan = NotificationDeliveryPolicy.Resolve(
            CreateRequest(forwardToRemote: false),
            desktopNotificationsEnabled: true,
            ntfyNotificationsEnabled: true,
            barkNotificationsEnabled: true);

        Assert.True(plan.ShowDesktop);
        Assert.False(plan.ForwardToRemote);
    }

    [Fact]
    public void BothRemoteChannelsOn_ForwardOnce()
    {
        var plan = NotificationDeliveryPolicy.Resolve(
            CreateRequest(),
            desktopNotificationsEnabled: false,
            ntfyNotificationsEnabled: true,
            barkNotificationsEnabled: true);

        Assert.False(plan.ShowDesktop);
        Assert.True(plan.ForwardToRemote);
    }

    private static DesktopNotificationRequest CreateRequest(bool forwardToRemote = true) =>
        new(
            DesktopNotificationKind.Success,
            "检测成功",
            "已完成 1/1 个文件。",
            ForwardToRemoteNotifications: forwardToRemote);
}
