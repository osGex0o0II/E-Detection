namespace EDetection.Desktop.Services;

/// <summary>
/// Windows can withdraw a transient window material at any time: high contrast,
/// the "transparency effects" switch and battery saver all make Mica/Acrylic
/// read as an opaque or unreadable surface.  The decision is kept WinUI-free so
/// the shell's runtime re-evaluation can be tested without a desktop session.
/// </summary>
public static class AppearanceFallbackPolicy
{
    public static bool ShouldSuppressBackdrop(
        bool highContrast,
        bool advancedEffectsEnabled,
        bool energySaverOn) =>
        highContrast || !advancedEffectsEnabled || energySaverOn;
}
