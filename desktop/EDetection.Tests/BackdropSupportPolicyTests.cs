using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class BackdropSupportPolicyTests
{
    [Fact]
    public void LegacyIndicesMapToTheOfficialMaterialNames()
    {
        Assert.Equal(BackdropSupportPolicy.Mica, BackdropSupportPolicy.FromLegacyIndex(0));
        Assert.Equal(BackdropSupportPolicy.Acrylic, BackdropSupportPolicy.FromLegacyIndex(1));
        Assert.Equal(BackdropSupportPolicy.Mica, BackdropSupportPolicy.FromLegacyIndex(2));
    }

    [Fact]
    public void LegacyIndexIsDualWrittenWithMicaAltDowngradedToMica()
    {
        Assert.Equal(0, BackdropSupportPolicy.ToLegacyIndex(BackdropSupportPolicy.Mica));
        Assert.Equal(0, BackdropSupportPolicy.ToLegacyIndex(BackdropSupportPolicy.MicaAlt));
        Assert.Equal(1, BackdropSupportPolicy.ToLegacyIndex(BackdropSupportPolicy.Acrylic));
    }

    [Fact]
    public void UnsupportedMaterialsFallBackToSolid()
    {
        Assert.Equal(
            BackdropSupportPolicy.None,
            BackdropSupportPolicy.ResolveMode(BackdropSupportPolicy.Mica, micaSupported: false, acrylicSupported: true));
        Assert.Equal(
            BackdropSupportPolicy.None,
            BackdropSupportPolicy.ResolveMode(BackdropSupportPolicy.Acrylic, micaSupported: true, acrylicSupported: false));
    }

    [Fact]
    public void SupportedMaterialsArePreserved()
    {
        Assert.Equal(
            BackdropSupportPolicy.Mica,
            BackdropSupportPolicy.ResolveMode(BackdropSupportPolicy.Mica, true, true));
        Assert.Equal(
            BackdropSupportPolicy.MicaAlt,
            BackdropSupportPolicy.ResolveMode(BackdropSupportPolicy.MicaAlt, true, true));
        Assert.Equal(
            BackdropSupportPolicy.Acrylic,
            BackdropSupportPolicy.ResolveMode(BackdropSupportPolicy.Acrylic, true, true));
    }

    [Fact]
    public void MaterialNamesAreOfficialEnglishLabelsWithoutRecommendationCopy()
    {
        Assert.Equal("Mica", BackdropSupportPolicy.Mica);
        Assert.Equal("Mica Alt", BackdropSupportPolicy.MicaAlt);
        Assert.Equal("Acrylic", BackdropSupportPolicy.Acrylic);

        var support = BackdropSupportPolicy.SupportText(true, true);
        Assert.DoesNotContain("推荐", support, StringComparison.Ordinal);
        Assert.Contains("透明效果", support, StringComparison.Ordinal);
        Assert.Contains("节电", support, StringComparison.Ordinal);
        Assert.Contains("高对比度", support, StringComparison.Ordinal);
        Assert.Contains("纯色", support, StringComparison.Ordinal);
    }

    [Fact]
    public void UnsupportedMaterialsAreExplained()
    {
        Assert.Contains("不支持 Acrylic", BackdropSupportPolicy.SupportText(true, false), StringComparison.Ordinal);
        Assert.Contains("不支持 Mica", BackdropSupportPolicy.SupportText(false, true), StringComparison.Ordinal);
        Assert.Contains("纯色背景", BackdropSupportPolicy.SupportText(false, false), StringComparison.Ordinal);
    }
}
