using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class StartupLaunchPolicyTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, true)]
    public void OnlyLoginMayHide(bool login, bool hide, bool expected) =>
        Assert.Equal(expected, StartupLaunchPolicy.ShouldStartHidden(login, hide));
}
