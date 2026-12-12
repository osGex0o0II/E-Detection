namespace EDetection.Desktop.Services;

/// <summary>
/// The window position used to be persisted in DIPs on top of being restored
/// with whatever DPI the window happened to start with.  On a mixed-DPI
/// desktop that multiplied a window saved on a 150% display by the primary
/// display's scale, so it landed off-screen or at the wrong size.  Version 2
/// stores the position in physical pixels (never scaled again), the size in
/// DIPs, and the DPI of the display that saved it.  Restore finds the display
/// under the saved physical point and converts the DIP size with the target
/// display's DPI, which keeps the window at the same logical size on 100%,
/// 150% and 200% monitors.  Versions 0 (legacy physical pixels) and 1 (legacy
/// DIP) are still readable once for migration.
/// </summary>
public static class WindowPlacementPolicy
{
    public const int CurrentVersion = 2;

    public const int LegacyPhysicalVersion = 0;

    public const int LegacyDipVersion = 1;

    public const int LegacyVersion = LegacyPhysicalVersion;

    public const int LegacyDefaultWidthDip = 1240;

    public const int LegacyDefaultHeightDip = 760;

    public const int DefaultWidthDip = 1120;

    public const int DefaultHeightDip = 720;

    public const int MinWidthDip = 960;

    public const int MinHeightDip = 520;

    public const double MaxWorkAreaRatio = 0.92;

    public const int MinimumVisiblePlacementWidth = 320;

    public const int MinimumVisiblePlacementHeight = 220;

    /// <summary>
    /// Version 2 stores the real DPI (96 = 100%).  Values below 48 cannot be a
    /// real display DPI and mean "not recorded" (all legacy formats).
    /// </summary>
    public const int MinimumRecordedDpi = 48;

    private const double LegacyDefaultToleranceDip = 2;

    // Windows' common scaling steps.  Legacy physical files did not record
    // the DPI they were saved at, so the old 1240x760 default can only be
    // recognized by converting the saved pixels with each plausible scale.
    private static readonly double[] LegacyDefaultScales =
    [
        1.0,
        1.25,
        1.5,
        1.75,
        2.0,
        2.25,
        2.5,
        3.0,
    ];

    public readonly record struct StoredPlacement(
        int Version,
        int Left,
        int Top,
        int Width,
        int Height,
        bool IsMaximized,
        int Dpi = 0);

    public readonly record struct RestoredPlacement(
        int Left,
        int Top,
        int Width,
        int Height,
        bool IsMaximized,
        bool Center);

    public readonly record struct WorkArea(
        int Left,
        int Top,
        int Width,
        int Height);

    public readonly record struct PixelRect(
        int Left,
        int Top,
        int Width,
        int Height);

    public static int ToDip(int pixels, double scale) =>
        scale > 0
            ? (int)Math.Round(pixels / scale, MidpointRounding.AwayFromZero)
            : pixels;

    public static int ToPixels(int dip, double scale) =>
        Math.Max(1, (int)Math.Ceiling(dip * Math.Max(scale, 1.0 / 64)));

    public static int PositionToDip(int pixels, double scale) =>
        scale > 0
            ? (int)Math.Round(pixels / scale, MidpointRounding.AwayFromZero)
            : pixels;

    public static int PositionToPixels(int dip, double scale) =>
        (int)Math.Round(dip * Math.Max(scale, 1.0 / 64), MidpointRounding.AwayFromZero);

    /// <summary>
    /// The save-time scale for a placement.  Version 2 records the DPI of the
    /// display it was saved on; legacy files fall back to the caller's scale.
    /// </summary>
    public static double SavedScale(StoredPlacement stored, double fallbackScale) =>
        stored.Dpi >= MinimumRecordedDpi
            ? stored.Dpi / 96.0
            : fallbackScale;

    public static int MaxRestoredDimension(int workAreaDimension, int minDimension)
    {
        var capped = Math.Max(
            minDimension,
            (int)Math.Floor(workAreaDimension * MaxWorkAreaRatio));
        return Math.Min(capped, Math.Max(minDimension, workAreaDimension));
    }

    public static bool MatchesLegacyDefault(StoredPlacement stored, double fallbackScale)
    {
        if (stored.Width <= 0 || stored.Height <= 0)
        {
            return false;
        }

        var version = NormalizeVersion(stored.Version);
        if (version == CurrentVersion)
        {
            return false;
        }

        // Version 1 already stored DIPs, so the size can be compared without
        // any scale.  The old migration converted it a second time, which is
        // why the 1240x760 default was never recognized on a scaled display.
        if (version == LegacyDipVersion)
        {
            return Math.Abs(stored.Width - LegacyDefaultWidthDip) <= LegacyDefaultToleranceDip
                && Math.Abs(stored.Height - LegacyDefaultHeightDip) <= LegacyDefaultToleranceDip;
        }

        // A legacy physical file has no DPI.  Try the startup scale first,
        // then the standard Windows steps, so a default saved at 150% is
        // still migrated after the app starts on a 100% primary display.
        IEnumerable<double> scales = stored.Dpi >= MinimumRecordedDpi
            ? [stored.Dpi / 96.0]
            : LegacyDefaultScales.Append(fallbackScale).Distinct();
        return scales.Any(scale =>
            Math.Abs(ToDip(stored.Width, scale) - LegacyDefaultWidthDip) <= LegacyDefaultToleranceDip
            && Math.Abs(ToDip(stored.Height, scale) - LegacyDefaultHeightDip) <= LegacyDefaultToleranceDip);
    }

    /// <summary>
    /// Resolves the persisted placement into physical pixels.  The position of
    /// a version 2 placement is already physical and is never scaled; its DIP
    /// size is multiplied by <paramref name="targetScale"/> (the display under
    /// that physical point).  Legacy version 1 positions were DIP and can only
    /// be approximated with <paramref name="legacyScale"/> until the next save
    /// rewrites the file as version 2.  <see cref="RestoredPlacement.Center"/>
    /// marks values that have no usable position and must be centered.
    /// </summary>
    public static RestoredPlacement Resolve(
        StoredPlacement stored,
        double targetScale,
        double legacyScale)
    {
        var version = NormalizeVersion(stored.Version);
        int width;
        int height;
        int left;
        int top;
        var center = false;

        if (stored.Width <= 0 || stored.Height <= 0)
        {
            width = ToPixels(DefaultWidthDip, targetScale);
            height = ToPixels(DefaultHeightDip, targetScale);
            left = -1;
            top = -1;
            center = true;
        }
        else if (version == CurrentVersion)
        {
            width = ToPixels(stored.Width, targetScale);
            height = ToPixels(stored.Height, targetScale);
            left = stored.Left;
            top = stored.Top;
        }
        else if (MatchesLegacyDefault(stored, legacyScale))
        {
            // The old 1240x760 default was never a deliberate user choice;
            // migrate it to the 14:9 default once and center the window.
            width = ToPixels(DefaultWidthDip, targetScale);
            height = ToPixels(DefaultHeightDip, targetScale);
            left = -1;
            top = -1;
            center = true;
        }
        else if (version == LegacyDipVersion)
        {
            width = ToPixels(stored.Width, targetScale);
            height = ToPixels(stored.Height, targetScale);
            left = PositionToPixels(stored.Left, legacyScale);
            top = PositionToPixels(stored.Top, legacyScale);
        }
        else
        {
            // A custom legacy size is physical and must keep its old meaning.
            // A DPI change intentionally does not resize it.
            width = stored.Width;
            height = stored.Height;
            left = stored.Left;
            top = stored.Top;
        }

        return new RestoredPlacement(
            center ? -1 : left,
            center ? -1 : top,
            width,
            height,
            stored.IsMaximized,
            center);
    }

    /// <summary>
    /// Fits a restored placement into the work area of the display that owns
    /// the saved physical point.  A placement that is entirely outside that
    /// display, or has no saved position, is centered on the primary work
    /// area instead.  The visible-size rules stay in physical pixels: 92% of
    /// the work area and the 960x520 DIP minimum supplied by the shell.
    /// </summary>
    public static PixelRect FitToWorkArea(
        RestoredPlacement placement,
        WorkArea targetWorkArea,
        WorkArea primaryWorkArea,
        int minWidthPixels,
        int minHeightPixels)
    {
        var maxWidth = MaxRestoredDimension(targetWorkArea.Width, minWidthPixels);
        var maxHeight = MaxRestoredDimension(targetWorkArea.Height, minHeightPixels);
        var width = Math.Clamp(placement.Width, minWidthPixels, Math.Max(minWidthPixels, maxWidth));
        var height = Math.Clamp(placement.Height, minHeightPixels, Math.Max(minHeightPixels, maxHeight));

        if (placement.Center
            || !IsSavedPlacementUsable(
                targetWorkArea,
                placement.Left,
                placement.Top,
                width,
                height))
        {
            return CenterIn(primaryWorkArea, width, height);
        }

        var left = Math.Clamp(
            placement.Left,
            targetWorkArea.Left,
            Math.Max(targetWorkArea.Left, targetWorkArea.Left + targetWorkArea.Width - width));
        var top = Math.Clamp(
            placement.Top,
            targetWorkArea.Top,
            Math.Max(targetWorkArea.Top, targetWorkArea.Top + targetWorkArea.Height - height));
        return new PixelRect(left, top, width, height);
    }

    public static PixelRect CenterIn(WorkArea workArea, int width, int height)
    {
        var safeWidth = Math.Min(width, Math.Max(1, workArea.Width));
        var safeHeight = Math.Min(height, Math.Max(1, workArea.Height));
        var left = workArea.Left + Math.Max(0, (workArea.Width - safeWidth) / 2);
        var top = workArea.Top + Math.Max(0, (workArea.Height - safeHeight) / 2);
        return new PixelRect(left, top, safeWidth, safeHeight);
    }

    private static bool IsSavedPlacementUsable(
        WorkArea workArea,
        int left,
        int top,
        int width,
        int height)
    {
        // -1 is the "never saved" sentinel from AppSettings, not a real
        // coordinate.  Treating it as valid pinned the first launch to the
        // work-area origin instead of the centered default placement.
        if (left == -1 || top == -1 || left <= -30000 || top <= -30000 || width <= 0 || height <= 0)
        {
            return false;
        }

        var right = left + width;
        var bottom = top + height;
        var visibleLeft = Math.Max(left, workArea.Left);
        var visibleTop = Math.Max(top, workArea.Top);
        var visibleRight = Math.Min(right, workArea.Left + workArea.Width);
        var visibleBottom = Math.Min(bottom, workArea.Top + workArea.Height);
        return visibleRight - visibleLeft >= Math.Min(MinimumVisiblePlacementWidth, width)
            && visibleBottom - visibleTop >= Math.Min(MinimumVisiblePlacementHeight, height);
    }

    private static int NormalizeVersion(int version) =>
        version switch
        {
            >= CurrentVersion => CurrentVersion,
            LegacyDipVersion => LegacyDipVersion,
            _ => LegacyPhysicalVersion,
        };
}
