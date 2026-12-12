using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class WindowPlacementPolicyTests
{
    private const int MinWidth = 960;
    private const int MinHeight = 520;
    private const int MaxWidth = 1920;
    private const int MaxHeight = 1080;

    [Fact]
    public void LegacyDefaultSizeMigratesToTheNewFourteenByNineDefaultAndCenters()
    {
        var restored = WindowPlacementPolicy.Resolve(
            new WindowPlacementPolicy.StoredPlacement(
                WindowPlacementPolicy.LegacyVersion,
                Left: 100,
                Top: 80,
                Width: 1860,
                Height: 1140,
                IsMaximized: false),
            scale: 1.5,
            minWidthPixels: MinWidth * 3 / 2,
            minHeightPixels: MinHeight * 3 / 2,
            maxWidthPixels: 2500,
            maxHeightPixels: 1300);

        Assert.True(restored.Center);
        Assert.Equal(WindowPlacementPolicy.ToPixels(WindowPlacementPolicy.DefaultWidthDip, 1.5), restored.Width);
        Assert.Equal(WindowPlacementPolicy.ToPixels(WindowPlacementPolicy.DefaultHeightDip, 1.5), restored.Height);
        Assert.Equal(-1, restored.Left);
        Assert.Equal(-1, restored.Top);
    }

    [Fact]
    public void LegacyCustomSizeKeepsItsOldPhysicalMeaning()
    {
        var restored = WindowPlacementPolicy.Resolve(
            new WindowPlacementPolicy.StoredPlacement(
                WindowPlacementPolicy.LegacyVersion,
                Left: 40,
                Top: 50,
                Width: 1400,
                Height: 900,
                IsMaximized: false),
            scale: 1.25,
            minWidthPixels: MinWidth,
            minHeightPixels: MinHeight,
            maxWidthPixels: MaxWidth,
            maxHeightPixels: MaxHeight);

        Assert.False(restored.Center);
        Assert.Equal(1400, restored.Width);
        Assert.Equal(900, restored.Height);
        Assert.Equal(40, restored.Left);
        Assert.Equal(50, restored.Top);
    }

    [Fact]
    public void VersionOneSizesAreStoredInDipAndConvertedBackToPixels()
    {
        var restored = WindowPlacementPolicy.Resolve(
            new WindowPlacementPolicy.StoredPlacement(
                WindowPlacementPolicy.CurrentVersion,
                Left: 100,
                Top: 60,
                Width: 1120,
                Height: 720,
                IsMaximized: false),
            scale: 1.5,
            minWidthPixels: MinWidth,
            minHeightPixels: MinHeight,
            maxWidthPixels: MaxWidth * 2,
            maxHeightPixels: MaxHeight * 2);

        Assert.False(restored.Center);
        Assert.Equal(1680, restored.Width);
        Assert.Equal(1080, restored.Height);
        Assert.Equal(150, restored.Left);
        Assert.Equal(90, restored.Top);
    }

    [Fact]
    public void MissingSizeUsesTheDefaultAndCenters()
    {
        var restored = WindowPlacementPolicy.Resolve(
            new WindowPlacementPolicy.StoredPlacement(
                WindowPlacementPolicy.CurrentVersion,
                Left: -1,
                Top: -1,
                Width: 0,
                Height: 0,
                IsMaximized: false),
            scale: 1.0,
            minWidthPixels: MinWidth,
            minHeightPixels: MinHeight,
            maxWidthPixels: MaxWidth,
            maxHeightPixels: MaxHeight);

        Assert.True(restored.Center);
        Assert.Equal(1120, restored.Width);
        Assert.Equal(720, restored.Height);
    }

    [Fact]
    public void RestoreClampsToTheMinimumAndTheNinetyTwoPercentMaximum()
    {
        var tiny = WindowPlacementPolicy.Resolve(
            new WindowPlacementPolicy.StoredPlacement(
                WindowPlacementPolicy.CurrentVersion,
                Left: 0,
                Top: 0,
                Width: 200,
                Height: 100,
                IsMaximized: false),
            scale: 1.0,
            minWidthPixels: MinWidth,
            minHeightPixels: MinHeight,
            maxWidthPixels: MaxWidth,
            maxHeightPixels: MaxHeight);

        Assert.Equal(MinWidth, tiny.Width);
        Assert.Equal(MinHeight, tiny.Height);

        var huge = WindowPlacementPolicy.Resolve(
            new WindowPlacementPolicy.StoredPlacement(
                WindowPlacementPolicy.CurrentVersion,
                Left: 0,
                Top: 0,
                Width: 9000,
                Height: 9000,
                IsMaximized: false),
            scale: 1.0,
            minWidthPixels: MinWidth,
            minHeightPixels: MinHeight,
            maxWidthPixels: MaxWidth,
            maxHeightPixels: MaxHeight);

        Assert.Equal(MaxWidth, huge.Width);
        Assert.Equal(MaxHeight, huge.Height);
    }

    [Fact]
    public void MaxRestoredDimensionKeepsTheNinetyTwoPercentRuleButNeverGoesBelowMinimum()
    {
        Assert.Equal(920, WindowPlacementPolicy.MaxRestoredDimension(1000, 500));
        Assert.Equal(960, WindowPlacementPolicy.MaxRestoredDimension(1000, 960));
        Assert.Equal(1200, WindowPlacementPolicy.MaxRestoredDimension(1000, 1200));
    }

    [Theory]
    [InlineData(150, 1.5, 100)]
    [InlineData(1875, 1.5, 1250)]
    [InlineData(-320, 1.25, -256)]
    public void PositionConversionRoundTripsDpiIndependentCoordinates(
        int pixels,
        double scale,
        int expectedDip)
    {
        Assert.Equal(expectedDip, WindowPlacementPolicy.PositionToDip(pixels, scale));
        Assert.Equal(
            (int)Math.Round(expectedDip * scale, MidpointRounding.AwayFromZero),
            WindowPlacementPolicy.PositionToPixels(expectedDip, scale));
    }
}
