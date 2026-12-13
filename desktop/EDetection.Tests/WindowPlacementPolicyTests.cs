using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class WindowPlacementPolicyTests
{
    private const int MinWidth = 920;
    private const int MinHeight = 580;

    private static readonly WindowPlacementPolicy.WorkArea Primary =
        new(Left: 0, Top: 0, Width: 1920, Height: 1040);

    private static WindowPlacementPolicy.StoredPlacement Stored(
        int version,
        int left,
        int top,
        int width,
        int height,
        int dpi = 0) =>
        new(version, left, top, width, height, IsMaximized: false, dpi);

    private static WindowPlacementPolicy.RestoredPlacement Resolve(
        WindowPlacementPolicy.StoredPlacement stored,
        double targetScale,
        double legacyScale = 1.0) =>
        WindowPlacementPolicy.Resolve(stored, targetScale, legacyScale);

    [Fact]
    public void CurrentVersionKeepsTheDefaultAtFourteenByNineDips()
    {
        Assert.Equal(2, WindowPlacementPolicy.CurrentVersion);
        Assert.Equal(0, WindowPlacementPolicy.LegacyPhysicalVersion);
        Assert.Equal(1, WindowPlacementPolicy.LegacyDipVersion);
        Assert.Equal(1120, WindowPlacementPolicy.DefaultWidthDip);
        Assert.Equal(720, WindowPlacementPolicy.DefaultHeightDip);
        Assert.Equal(920, WindowPlacementPolicy.MinWidthDip);
        Assert.Equal(580, WindowPlacementPolicy.MinHeightDip);
        Assert.InRange(
            (double)WindowPlacementPolicy.MinWidthDip / WindowPlacementPolicy.MinHeightDip,
            1.55,
            1.65);
        Assert.Equal(
            WindowPlacementPolicy.DefaultWidthDip * 9,
            WindowPlacementPolicy.DefaultHeightDip * 14);
        Assert.Equal(0.92, WindowPlacementPolicy.MaxWorkAreaRatio);
        Assert.Equal(48, WindowPlacementPolicy.MinimumRecordedDpi);
    }

    [Fact]
    public void VersionTwoKeepsThePhysicalPositionAndScalesTheDipSizeWithTheTargetDpi()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: -1800,
                top: 100,
                width: 1400,
                height: 900,
                dpi: 144),
            targetScale: 1.5,
            legacyScale: 2.0);

        Assert.False(restored.Center);
        Assert.Equal(-1800, restored.Left);
        Assert.Equal(100, restored.Top);
        Assert.Equal(2100, restored.Width);
        Assert.Equal(1350, restored.Height);
    }

    [Fact]
    public void MixedDpiRestoreKeepsTheLogicalSizeAtOneHundredAndFiftyPercent()
    {
        // Saved on a 100% display: 1120x720 DIP.  Restored on a 150% display
        // under the saved physical point.
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: 2000,
                top: 100,
                width: 1120,
                height: 720,
                dpi: 96),
            targetScale: 1.5);
        var secondary = new WindowPlacementPolicy.WorkArea(
            Left: 1920,
            Top: 0,
            Width: 2880,
            Height: 1620);

        Assert.Equal(1680, restored.Width);
        Assert.Equal(1080, restored.Height);

        var fitted = WindowPlacementPolicy.FitToWorkArea(
            restored,
            secondary,
            Primary,
            minWidthPixels: 1440,
            minHeightPixels: 780);

        Assert.Equal(2000, fitted.Left);
        Assert.Equal(100, fitted.Top);
        Assert.Equal(1680, fitted.Width);
        Assert.Equal(1080, fitted.Height);
    }

    [Fact]
    public void MixedDpiRestoreShrinksBackAtOneHundredPercent()
    {
        // Saved on a 150% display as 1120x720 DIP; a 100% target must not
        // reuse the old 1680x1080 physical size.
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: 40,
                top: 50,
                width: 1120,
                height: 720,
                dpi: 144),
            targetScale: 1.0);

        Assert.Equal(1120, restored.Width);
        Assert.Equal(720, restored.Height);
        Assert.Equal(40, restored.Left);
        Assert.Equal(50, restored.Top);
    }

    [Fact]
    public void VersionZeroCustomSizeKeepsItsOldPhysicalMeaning()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.LegacyPhysicalVersion,
                left: 40,
                top: 50,
                width: 1400,
                height: 900),
            targetScale: 1.5);

        Assert.False(restored.Center);
        Assert.Equal(1400, restored.Width);
        Assert.Equal(900, restored.Height);
        Assert.Equal(40, restored.Left);
        Assert.Equal(50, restored.Top);
    }

    [Fact]
    public void VersionOneDipsUseTheLegacyScaleForPositionAndTheTargetScaleForSize()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.LegacyDipVersion,
                left: 40,
                top: 50,
                width: 1400,
                height: 900),
            targetScale: 1.5,
            legacyScale: 1.25);

        Assert.False(restored.Center);
        Assert.Equal(2100, restored.Width);
        Assert.Equal(1350, restored.Height);
        Assert.Equal(50, restored.Left);
        Assert.Equal(63, restored.Top);
    }

    [Theory]
    [InlineData(WindowPlacementPolicy.LegacyPhysicalVersion, 1860, 1140)]
    [InlineData(WindowPlacementPolicy.LegacyDipVersion, 1240, 760)]
    public void LegacyDefaultMigratesToTheNewDefaultAndCenters(
        int version,
        int width,
        int height)
    {
        var stored = Stored(
            version,
            left: 100,
            top: 80,
            width: width,
            height: height);

        Assert.True(WindowPlacementPolicy.MatchesLegacyDefault(stored, fallbackScale: 1.5));

        var restored = Resolve(stored, targetScale: 1.5, legacyScale: 1.5);

        Assert.True(restored.Center);
        Assert.Equal(WindowPlacementPolicy.ToPixels(WindowPlacementPolicy.DefaultWidthDip, 1.5), restored.Width);
        Assert.Equal(WindowPlacementPolicy.ToPixels(WindowPlacementPolicy.DefaultHeightDip, 1.5), restored.Height);
        Assert.Equal(-1, restored.Left);
        Assert.Equal(-1, restored.Top);
    }

    [Fact]
    public void LegacyPhysicalDefaultAt150PercentIsRecognizedOnA100PercentStartupDisplay()
    {
        // Version 0 has no saved DPI.  The 150% shape (1860x1140 physical)
        // must still be recognized when the app starts on a 100% primary.
        var stored = Stored(
            WindowPlacementPolicy.LegacyPhysicalVersion,
            left: 100,
            top: 80,
            width: 1860,
            height: 1140);

        Assert.True(WindowPlacementPolicy.MatchesLegacyDefault(stored, fallbackScale: 1.0));

        var restored = Resolve(stored, targetScale: 1.0, legacyScale: 1.0);

        Assert.True(restored.Center);
        Assert.Equal(1120, restored.Width);
        Assert.Equal(720, restored.Height);
        Assert.False(WindowPlacementPolicy.MatchesLegacyDefault(
            Stored(
                WindowPlacementPolicy.LegacyPhysicalVersion,
                left: 100,
                top: 80,
                width: 4096,
                height: 2304),
            fallbackScale: 1.0));
    }

    [Fact]
    public void CustomVersionOneDefaultIsNotMistakenForTheLegacyDefault()
    {
        var stored = Stored(
            WindowPlacementPolicy.LegacyDipVersion,
            left: 100,
            top: 80,
            width: 1240,
            height: 800);

        Assert.False(WindowPlacementPolicy.MatchesLegacyDefault(stored, fallbackScale: 1.5));
    }

    [Fact]
    public void MissingSizeUsesTheDefaultAndCenters()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: -1,
                top: -1,
                width: 0,
                height: 0,
                dpi: 96),
            targetScale: 1.0);

        Assert.True(restored.Center);
        Assert.Equal(1120, restored.Width);
        Assert.Equal(720, restored.Height);

        var centered = WindowPlacementPolicy.FitToWorkArea(
            restored,
            Primary,
            Primary,
            MinWidth,
            MinHeight);

        Assert.Equal(400, centered.Left);
        Assert.Equal(160, centered.Top);
        Assert.Equal(1120, centered.Width);
        Assert.Equal(720, centered.Height);
    }

    [Fact]
    public void NegativeSecondaryCoordinatesArePreservedOnTheTargetDisplay()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: -1800,
                top: 100,
                width: 1200,
                height: 800,
                dpi: 96),
            targetScale: 1.0);
        var secondary = new WindowPlacementPolicy.WorkArea(
            Left: -1920,
            Top: 0,
            Width: 1920,
            Height: 1080);

        var fitted = WindowPlacementPolicy.FitToWorkArea(
            restored,
            secondary,
            Primary,
            MinWidth,
            MinHeight);

        Assert.Equal(-1800, fitted.Left);
        Assert.Equal(100, fitted.Top);
        Assert.Equal(1200, fitted.Width);
        Assert.Equal(800, fitted.Height);
    }

    [Fact]
    public void OffscreenPlacementFallsBackToThePrimaryCenter()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: -5000,
                top: -5000,
                width: 1200,
                height: 800,
                dpi: 96),
            targetScale: 1.0);

        var fitted = WindowPlacementPolicy.FitToWorkArea(
            restored,
            Primary,
            Primary,
            MinWidth,
            MinHeight);

        Assert.Equal(360, fitted.Left);
        Assert.Equal(120, fitted.Top);
        Assert.Equal(1200, fitted.Width);
        Assert.Equal(800, fitted.Height);
    }

    [Fact]
    public void PartiallyOffscreenPlacementIsClampedIntoTheTargetWorkArea()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: 1600,
                top: 800,
                width: 1200,
                height: 800,
                dpi: 96),
            targetScale: 1.0);

        var fitted = WindowPlacementPolicy.FitToWorkArea(
            restored,
            Primary,
            Primary,
            MinWidth,
            MinHeight);

        Assert.Equal(720, fitted.Left);
        Assert.Equal(240, fitted.Top);
        Assert.Equal(1200, fitted.Width);
        Assert.Equal(800, fitted.Height);
    }

    [Fact]
    public void RestoreClampsToTheMinimumAndTheNinetyTwoPercentMaximum()
    {
        var tiny = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: 0,
                top: 0,
                width: 200,
                height: 100,
                dpi: 96),
            targetScale: 1.0);
        var tinyFit = WindowPlacementPolicy.FitToWorkArea(
            tiny,
            Primary,
            Primary,
            MinWidth,
            MinHeight);

        Assert.Equal(MinWidth, tinyFit.Width);
        Assert.Equal(MinHeight, tinyFit.Height);

        var huge = Resolve(
            Stored(
                WindowPlacementPolicy.LegacyPhysicalVersion,
                left: 100,
                top: 80,
                width: 4096,
                height: 2304),
            targetScale: 1.0);
        var hugeFit = WindowPlacementPolicy.FitToWorkArea(
            huge,
            Primary,
            Primary,
            MinWidth,
            MinHeight);

        Assert.Equal(1766, hugeFit.Width);
        Assert.Equal(956, hugeFit.Height);
        Assert.Equal(100, hugeFit.Left);
        Assert.Equal(80, hugeFit.Top);
    }

    [Fact]
    public void CustomSizeInsideTheWorkAreaIsPreserved()
    {
        var restored = Resolve(
            Stored(
                WindowPlacementPolicy.CurrentVersion,
                left: 80,
                top: 60,
                width: 1400,
                height: 900,
                dpi: 96),
            targetScale: 1.0);
        var large = new WindowPlacementPolicy.WorkArea(
            Left: 0,
            Top: 0,
            Width: 2560,
            Height: 1400);

        var fitted = WindowPlacementPolicy.FitToWorkArea(
            restored,
            large,
            large,
            MinWidth,
            MinHeight);

        Assert.Equal(80, fitted.Left);
        Assert.Equal(60, fitted.Top);
        Assert.Equal(1400, fitted.Width);
        Assert.Equal(900, fitted.Height);
    }

    [Fact]
    public void MaxRestoredDimensionKeepsTheNinetyTwoPercentRuleButNeverGoesBelowMinimum()
    {
        Assert.Equal(920, WindowPlacementPolicy.MaxRestoredDimension(1000, 500));
        Assert.Equal(960, WindowPlacementPolicy.MaxRestoredDimension(1000, 960));
        Assert.Equal(1200, WindowPlacementPolicy.MaxRestoredDimension(1000, 1200));
        Assert.Equal(1766, WindowPlacementPolicy.MaxRestoredDimension(1920, 960));
    }

    [Fact]
    public void SavedScalePrefersTheRecordedDpiAndFallsBackForLegacyFiles()
    {
        Assert.Equal(
            1.5,
            WindowPlacementPolicy.SavedScale(
                Stored(WindowPlacementPolicy.CurrentVersion, 0, 0, 1120, 720, dpi: 144),
                fallbackScale: 2.0));
        Assert.Equal(
            2.0,
            WindowPlacementPolicy.SavedScale(
                Stored(WindowPlacementPolicy.LegacyDipVersion, 0, 0, 1120, 720),
                fallbackScale: 2.0));
        Assert.Equal(
            2.0,
            WindowPlacementPolicy.SavedScale(
                Stored(WindowPlacementPolicy.CurrentVersion, 0, 0, 1120, 720, dpi: 0),
                fallbackScale: 2.0));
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
