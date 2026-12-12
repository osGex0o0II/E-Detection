using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdatePromptPolicyTests
{
    [Theory]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    public void HiddenClosedOrRootlessWindowCannotShowTheModal(
        bool isClosed,
        bool isHiddenToTray,
        bool appWindowVisible,
        bool hasXamlRoot)
    {
        Assert.False(UpdatePromptPolicy.CanShow(
            isClosed,
            isHiddenToTray,
            appWindowVisible,
            hasXamlRoot));
    }

    [Fact]
    public void VisibleWindowWithARootCanShowTheModal()
    {
        Assert.True(UpdatePromptPolicy.CanShow(
            isClosed: false,
            isHiddenToTray: false,
            appWindowVisible: true,
            hasXamlRoot: true));
    }
}
