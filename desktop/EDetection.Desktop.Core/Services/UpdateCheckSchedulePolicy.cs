namespace EDetection.Desktop.Services;

/// <summary>
/// The automatic update check is a one-shot timer, so every tick asks this
/// policy for the next delay instead of chaining a repeating interval.  The
/// delays are intentionally independent from the update metadata service so
/// the scheduling rules stay testable without UI or network access.
/// </summary>
public static class UpdateCheckSchedulePolicy
{
    public static readonly TimeSpan StartupDelay = TimeSpan.FromSeconds(60);

    public static readonly TimeSpan BusyDelay = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan FailureRetryDelay = TimeSpan.FromHours(1);

    public static readonly TimeSpan DailyInterval = TimeSpan.FromHours(24);

    public static readonly TimeSpan ThreeDayInterval = TimeSpan.FromDays(3);

    public static readonly TimeSpan WeeklyInterval = TimeSpan.FromDays(7);

    public static readonly IReadOnlyList<TimeSpan> Intervals =
    [
        DailyInterval,
        ThreeDayInterval,
        WeeklyInterval,
    ];

    public static TimeSpan GetInterval(int selectedIndex) =>
        Intervals[Math.Clamp(selectedIndex, 0, Intervals.Count - 1)];

    /// <summary>
    /// Resolves the next timer delay for an automatic attempt.  A canceled
    /// attempt must not be re-armed by an older tick; the window restarts the
    /// plan when it becomes visible again.  A busy attempt retries quickly,
    /// while a real failure uses the longer retry delay.
    /// </summary>
    public static TimeSpan ResolveAfterAutomaticAttempt(
        UpdateCheckAttemptOutcome outcome,
        int selectedIntervalIndex) =>
        outcome switch
        {
            UpdateCheckAttemptOutcome.Canceled => Timeout.InfiniteTimeSpan,
            UpdateCheckAttemptOutcome.Busy => BusyDelay,
            UpdateCheckAttemptOutcome.Failure => FailureRetryDelay,
            _ => GetInterval(selectedIntervalIndex),
        };

    /// <summary>
    /// A manual check resets the automatic cadence.  When the app has been
    /// running longer than the configured interval, the next check should run
    /// after a short settle period rather than immediately stacking another
    /// request on top of the manual one.
    /// </summary>
    public static TimeSpan ResolveAfterManualCheck(
        DateTimeOffset checkedAtUtc,
        DateTimeOffset nowUtc,
        int selectedIntervalIndex)
    {
        var interval = GetInterval(selectedIntervalIndex);
        var elapsed = nowUtc - checkedAtUtc;
        if (elapsed < TimeSpan.Zero || elapsed >= interval)
        {
            return interval;
        }

        return interval - elapsed;
    }
}

public enum UpdateCheckAttemptOutcome
{
    Success,
    Failure,
    Busy,
    Canceled,
}
