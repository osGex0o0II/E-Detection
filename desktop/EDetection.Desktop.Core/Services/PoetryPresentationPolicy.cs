namespace EDetection.Desktop.Services;

/// <summary>
/// Restore-side visibility rules for the poetry strip.  The strip may only
/// receive a prefetched poem while it is genuinely off-screen; a notification
/// click, second-instance activation or tray double-click that lands on an
/// already visible workbench must not replace the poem the user is reading.
/// </summary>
public static class PoetryPanelRestorePolicy
{
    public static bool IsWindowHidden(bool hiddenToTray, bool windowVisible, bool minimized) =>
        hiddenToTray || !windowVisible || minimized;

    public static bool CanApplyPendingWhileHidden(bool isHidden, bool panelVisible) =>
        isHidden && !panelVisible;
}

/// <summary>
/// Tracks the one-shot "settings change may update the visible strip" intent.
/// A normal background prefetch must never inherit the intent after the
/// settings request was throttled, failed, cancelled or produced no pending
/// poem.  Every request captures a version; only the request that owns the
/// still-active version may consume it for a single cross-fade.
/// </summary>
public sealed class PoetryVisibleUpdateTracker
{
    private int _latestRequestVersion;
    private int _visibleUpdateVersion;

    public int BeginConfigurationRefresh()
    {
        var version = Interlocked.Increment(ref _latestRequestVersion);
        Interlocked.Exchange(ref _visibleUpdateVersion, version);
        return version;
    }

    public int Capture(out bool configurationRefresh)
    {
        var version = Volatile.Read(ref _latestRequestVersion);
        configurationRefresh = version > 0
            && Volatile.Read(ref _visibleUpdateVersion) == version;
        return version;
    }

    public bool IsConfigurationRefresh(int requestVersion) =>
        requestVersion > 0
        && Volatile.Read(ref _visibleUpdateVersion) == requestVersion;

    /// <summary>
    /// Ends the request's claim.  Returns true exactly once for the request
    /// that owns the visible-update intent, even under concurrent background
    /// completions.
    /// </summary>
    public bool Complete(int requestVersion)
    {
        if (requestVersion <= 0)
        {
            return false;
        }

        return Interlocked.CompareExchange(
            ref _visibleUpdateVersion,
            0,
            requestVersion) == requestVersion;
    }

    public void Cancel() => Interlocked.Exchange(ref _visibleUpdateVersion, 0);
}
