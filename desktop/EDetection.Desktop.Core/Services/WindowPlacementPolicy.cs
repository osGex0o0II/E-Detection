namespace EDetection.Desktop.Services;

/// <summary>
/// Window placement used to be persisted as physical pixels.  That made a
/// 1240x760 DIP default shrink into a near-full-width window on a 150% display
/// and grow far beyond the intended size after a DPI change.  Version 1 stores
/// every dimension in DIPs; version 0 keeps the legacy physical-pixel restore
/// so an existing installation can still start normally.
/// </summary>
public static class WindowPlacementPolicy
{
    public const int CurrentVersion = 1;

    public const int LegacyVersion = 0;

    public const int LegacyDefaultWidthDip = 1240;

    public const int LegacyDefaultHeightDip = 760;

    public const int DefaultWidthDip = 1120;

    public const int DefaultHeightDip = 720;

    public const int MinWidthDip = 960;

    public const int MinHeightDip = 520;

    public const double MaxWorkAreaRatio = 0.92;

    private const double LegacyDefaultToleranceDip = 2;

    public readonly record struct StoredPlacement(
        int Version,
        int Left,
        int Top,
        int Width,
        int Height,
        bool IsMaximized);

    public readonly record struct RestoredPlacement(
        int Left,
        int Top,
        int Width,
        int Height,
        bool IsMaximized,
        bool Center);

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

    public static int MaxRestoredDimension(int workAreaDimension, int minDimension)
    {
        var capped = Math.Max(
            minDimension,
            (int)Math.Floor(workAreaDimension * MaxWorkAreaRatio));
        return Math.Min(capped, Math.Max(minDimension, workAreaDimension));
    }

    public static bool MatchesLegacyDefault(StoredPlacement stored, double scale) =>
        stored.Version < CurrentVersion
        && stored.Width > 0
        && stored.Height > 0
        && Math.Abs(ToDip(stored.Width, scale) - LegacyDefaultWidthDip)
            <= LegacyDefaultToleranceDip
        && Math.Abs(ToDip(stored.Height, scale) - LegacyDefaultHeightDip)
            <= LegacyDefaultToleranceDip;

    /// <summary>
    /// Resolves a persisted placement into physical pixels.  The caller still
    /// decides whether the saved position is visible on the current work area;
    /// <see cref="RestoredPlacement.Center"/> marks the cases where the saved
    /// position must be ignored (first launch, legacy default migration).
    /// </summary>
    public static RestoredPlacement Resolve(
        StoredPlacement stored,
        double scale,
        int minWidthPixels,
        int minHeightPixels,
        int maxWidthPixels,
        int maxHeightPixels)
    {
        var version = stored.Version >= CurrentVersion ? CurrentVersion : LegacyVersion;
        int width;
        int height;
        int left;
        int top;
        var center = false;

        if (stored.Width <= 0 || stored.Height <= 0)
        {
            width = ToPixels(DefaultWidthDip, scale);
            height = ToPixels(DefaultHeightDip, scale);
            left = -1;
            top = -1;
            center = true;
        }
        else if (version == CurrentVersion)
        {
            width = ToPixels(stored.Width, scale);
            height = ToPixels(stored.Height, scale);
            left = PositionToPixels(stored.Left, scale);
            top = PositionToPixels(stored.Top, scale);
        }
        else if (MatchesLegacyDefault(stored, scale))
        {
            // The old 1240x760 default was never a deliberate user choice;
            // migrate it to the 14:9 default once and center the window.
            width = ToPixels(DefaultWidthDip, scale);
            height = ToPixels(DefaultHeightDip, scale);
            left = -1;
            top = -1;
            center = true;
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

        width = Math.Clamp(width, minWidthPixels, Math.Max(minWidthPixels, maxWidthPixels));
        height = Math.Clamp(height, minHeightPixels, Math.Max(minHeightPixels, maxHeightPixels));

        return new RestoredPlacement(
            center ? -1 : left,
            center ? -1 : top,
            width,
            height,
            stored.IsMaximized,
            center);
    }
}
