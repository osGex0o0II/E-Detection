using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdatePromptPolicyTests
{
    [Theory]
    [InlineData(true, false, true, false, true)]
    [InlineData(false, true, true, false, true)]
    [InlineData(false, false, false, false, true)]
    [InlineData(false, false, true, true, true)]
    [InlineData(false, false, true, false, false)]
    public void HiddenClosedMinimizedOrRootlessWindowCannotShowTheModal(
        bool isClosed,
        bool isHiddenToTray,
        bool appWindowVisible,
        bool isMinimized,
        bool hasXamlRoot)
    {
        Assert.False(UpdatePromptPolicy.CanShow(
            isClosed,
            isHiddenToTray,
            appWindowVisible,
            isMinimized,
            hasXamlRoot));
    }

    [Fact]
    public void VisibleRestoredWindowWithARootCanShowTheModal()
    {
        Assert.True(UpdatePromptPolicy.CanShow(
            isClosed: false,
            isHiddenToTray: false,
            appWindowVisible: true,
            isMinimized: false,
            hasXamlRoot: true));
    }
}
