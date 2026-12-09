using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class BackdropSupportPolicyTests
{
    [Fact]
    public void UnsupportedMicaFallsBackToAcrylicWhenAvailable()
    {
        Assert.Equal(1, BackdropSupportPolicy.NormalizeIndex(0, micaSupported: false, acrylicSupported: true));
    }

    [Fact]
    public void UnsupportedMicaAndAcrylicFallsBackToSolid()
    {
        Assert.Equal(2, BackdropSupportPolicy.NormalizeIndex(0, micaSupported: false, acrylicSupported: false));
        Assert.Equal(2, BackdropSupportPolicy.NormalizeIndex(1, micaSupported: false, acrylicSupported: false));
    }

    [Fact]
    public void SupportedChoicesArePreserved()
    {
        Assert.Equal(0, BackdropSupportPolicy.NormalizeIndex(0, micaSupported: true, acrylicSupported: true));
        Assert.Equal(1, BackdropSupportPolicy.NormalizeIndex(1, micaSupported: true, acrylicSupported: true));
        Assert.Equal(2, BackdropSupportPolicy.NormalizeIndex(2, micaSupported: true, acrylicSupported: true));
    }

    [Fact]
    public void UnsupportedMicaIsNotLabelledAsRecommended()
    {
        Assert.Equal("云母（当前系统不支持）", BackdropSupportPolicy.MicaLabel(supported: false));
        Assert.Equal("云母（推荐）", BackdropSupportPolicy.MicaLabel(supported: true));
        Assert.Contains("不支持云母", BackdropSupportPolicy.SupportText(false, true), StringComparison.Ordinal);
    }
}
