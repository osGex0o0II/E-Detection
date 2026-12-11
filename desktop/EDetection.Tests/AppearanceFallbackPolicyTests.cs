using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class AppearanceFallbackPolicyTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, true, false)]
    public void SuppressesTheBackdropWhenWindowsRequestsASolidSurface(
        bool highContrast,
        bool advancedEffectsEnabled,
        bool energySaverOn)
    {
        Assert.True(AppearanceFallbackPolicy.ShouldSuppressBackdrop(
            highContrast,
            advancedEffectsEnabled,
            energySaverOn));
    }

    [Fact]
    public void KeepsTheBackdropOnlyWhenAllSystemSwitchesAllowIt()
    {
        Assert.False(AppearanceFallbackPolicy.ShouldSuppressBackdrop(
            highContrast: false,
            advancedEffectsEnabled: true,
            energySaverOn: false));
    }
}
