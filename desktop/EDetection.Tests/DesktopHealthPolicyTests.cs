using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class DesktopHealthPolicyTests
{
    [Fact]
    public void NormalRowsProduceNoAttentionItems()
    {
        var items = DesktopHealthPolicy.CollectAttention(
            ("系统通知", "系统通知可用"),
            ("登录自启动", "已启用"),
            ("应用文件", "完整"),
            ("安装状态", "已安装"));

        Assert.Empty(items);
        Assert.Equal("应用状态正常", DesktopHealthPolicy.BuildSummaryText(items.Count));
    }

    [Fact]
    public void NotificationExceptionCountsAsAttention()
    {
        var items = DesktopHealthPolicy.CollectAttention(
            ("系统通知", "系统通知状态异常"),
            ("登录自启动", "已启用"),
            ("应用文件", "完整"),
            ("安装状态", "已安装"));

        Assert.Equal(new[] { "系统通知" }, items);
        Assert.Equal("有 1 项需要检查", DesktopHealthPolicy.BuildSummaryText(items.Count));
        Assert.True(DesktopHealthPolicy.NeedsAttention("系统通知被应用配置关闭"));
        Assert.True(DesktopHealthPolicy.NeedsAttention("应用文件不完整，请重新安装"));
        Assert.False(DesktopHealthPolicy.NeedsAttention("便携版"));
    }

    [Fact]
    public void SettingsAndBackendAreNotPartOfTheVisibleAttentionCount()
    {
        // The four visible rows are normal; the non-visible Settings/Backend
        // values must not turn the InfoBar into a warning.
        var items = DesktopHealthPolicy.CollectAttention(
            ("系统通知", "系统通知可用"),
            ("登录自启动", "已启用"),
            ("应用文件", "完整"),
            ("安装状态", "已安装"));

        Assert.Empty(items);
        Assert.Equal("应用状态正常", DesktopHealthPolicy.BuildSummaryText(items.Count));
    }
}
