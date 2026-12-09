using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class StartupLaunchPolicyTests
{
    [Fact]
    public void ExplicitMinimizeArgument_HidesEvenWhenPreferenceIsOff()
    {
        Assert.True(StartupLaunchPolicy.ShouldStartHidden(
            startupMinimizedArgument: true,
            startMinimizedToTray: false));
    }

    [Fact]
    public void TrayPreference_HidesWithoutAMinimizeArgument()
    {
        Assert.True(StartupLaunchPolicy.ShouldStartHidden(
            startupMinimizedArgument: false,
            startMinimizedToTray: true));
    }

    [Fact]
    public void NoArgumentAndPreferenceOff_ShowsTheWindow()
    {
        Assert.False(StartupLaunchPolicy.ShouldStartHidden(
            startupMinimizedArgument: false,
            startMinimizedToTray: false));
    }
}
