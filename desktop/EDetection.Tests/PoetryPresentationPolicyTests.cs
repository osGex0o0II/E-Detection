using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PoetryPresentationPolicyTests
{
    [Theory]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, true, true)]
    [InlineData(false, true, false, false)]
    public void IsWindowHidden_RequiresARealHiddenOrMinimizedState(
        bool hiddenToTray,
        bool windowVisible,
        bool minimized,
        bool expected)
    {
        Assert.Equal(
            expected,
            PoetryPanelRestorePolicy.IsWindowHidden(hiddenToTray, windowVisible, minimized));
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    public void CanApplyPendingWhileHidden_RequiresHiddenWindowAndHiddenPanel(
        bool isHidden,
        bool panelVisible,
        bool expected)
    {
        Assert.Equal(
            expected,
            PoetryPanelRestorePolicy.CanApplyPendingWhileHidden(isHidden, panelVisible));
    }

    [Fact]
    public void VisibleUpdateTracker_ConsumesTheIntentExactlyOnce()
    {
        var tracker = new PoetryVisibleUpdateTracker();
        var version = tracker.BeginConfigurationRefresh();

        Assert.True(tracker.IsConfigurationRefresh(version));
        Assert.True(tracker.Complete(version));
        Assert.False(tracker.IsConfigurationRefresh(version));
        Assert.False(tracker.Complete(version));
    }

    [Fact]
    public void VisibleUpdateTracker_AfterFailureOrThrottleNormalPrefetchDoesNotFade()
    {
        var tracker = new PoetryVisibleUpdateTracker();
        var version = tracker.BeginConfigurationRefresh();

        // Failure, throttle, cancellation and dedupe all end the request
        // without a fade and must clear the settings intent.
        tracker.Complete(version);

        var normalVersion = tracker.Capture(out var configurationRefresh);
        Assert.Equal(version, normalVersion);
        Assert.False(configurationRefresh);
        Assert.False(tracker.Complete(normalVersion));
    }

    [Fact]
    public void VisibleUpdateTracker_NewerConfigurationSurvivesOlderCompletion()
    {
        var tracker = new PoetryVisibleUpdateTracker();
        var older = tracker.BeginConfigurationRefresh();
        var newer = tracker.BeginConfigurationRefresh();

        Assert.False(tracker.Complete(older));
        Assert.True(tracker.IsConfigurationRefresh(newer));
        Assert.True(tracker.Complete(newer));
        Assert.False(tracker.IsConfigurationRefresh(newer));
    }

    [Fact]
    public void VisibleUpdateTracker_CancelClearsTheActiveIntent()
    {
        var tracker = new PoetryVisibleUpdateTracker();
        var version = tracker.BeginConfigurationRefresh();

        tracker.Cancel();

        Assert.False(tracker.IsConfigurationRefresh(version));
        Assert.Equal(version, tracker.Capture(out var configurationRefresh));
        Assert.False(configurationRefresh);
    }
}
