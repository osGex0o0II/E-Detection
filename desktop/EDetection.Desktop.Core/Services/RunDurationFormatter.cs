namespace EDetection.Desktop.Services;

/// <summary>
/// Formats a run duration for the telemetry strip.  Sub-second runs are shown
/// in milliseconds instead of round-tripping through "0秒"; longer runs round
/// to whole seconds before being split into seconds, minutes and hours.
/// </summary>
public static class RunDurationFormatter
{
    public const string Zero = "0毫秒";

    public static string Format(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
        {
            return Zero;
        }

        if (duration < TimeSpan.FromMilliseconds(1))
        {
            return "1毫秒";
        }

        if (duration < TimeSpan.FromSeconds(1))
        {
            return $"{Math.Floor(duration.TotalMilliseconds)}毫秒";
        }

        var totalSeconds = (long)Math.Round(
            duration.TotalSeconds,
            MidpointRounding.AwayFromZero);
        if (totalSeconds < 60)
        {
            return $"{totalSeconds}秒";
        }

        var totalMinutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        if (totalMinutes < 60)
        {
            return $"{totalMinutes}分{seconds}秒";
        }

        return $"{totalMinutes / 60}小时{totalMinutes % 60}分";
    }
}
