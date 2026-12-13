namespace EDetection.Desktop.Services;

/// <summary>
/// Keeps a completed run on screen long enough to be perceived.  The hold is
/// display-only: it runs after the backend returned and the stopwatch stopped,
/// so it never inflates the elapsed time or the progress percentage.
/// </summary>
public static class RunDisplayTimingPolicy
{
    public const int MinimumVisibleRunMilliseconds = 400;

    public static TimeSpan RemainingHold(TimeSpan elapsed)
    {
        var remaining = MinimumVisibleRunMilliseconds
            - Math.Max(0, elapsed.TotalMilliseconds);
        return TimeSpan.FromMilliseconds(Math.Max(0, remaining));
    }
}
