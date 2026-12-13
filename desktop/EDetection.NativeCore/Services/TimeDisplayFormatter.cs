using System.Globalization;
using System.Text.RegularExpressions;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Normalizes the time cell found in the source CSV files.  The files in the
/// field use several spellings ("8", "8:00", "8时", "8时30分"), and the
/// workbench must not report a perfectly readable value as "时间未知".
/// </summary>
public static partial class TimeDisplayFormatter
{
    /// <summary>Parses a clock value and returns only its time-of-day part.</summary>
    public static bool TryParse(string? value, out TimeSpan time)
    {
        time = default;
        var text = (value ?? "").Trim();
        if (text is "" or "-")
        {
            return false;
        }

        if (text.All(char.IsAsciiDigit)
            && text.Length <= 2
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var bareHour)
            && bareHour is >= 0 and <= 23)
        {
            time = TimeSpan.FromHours(bareHour);
            return true;
        }

        var match = ChineseTimePattern().Match(text);
        if (!match.Success)
        {
            match = ClockPattern().Match(text);
        }

        if (match.Success
            && int.TryParse(
                match.Groups["hour"].Value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var hour)
            && hour is >= 0 and <= 23)
        {
            var minute = 0;
            if (match.Groups["minute"].Success
                && (!int.TryParse(
                        match.Groups["minute"].Value,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out minute)
                    || minute is < 0 or > 59))
            {
                return false;
            }

            time = new TimeSpan(hour, minute, 0);
            return true;
        }

        // A full timestamp ("2026-12-12 08:00") still carries a usable clock.
        if (DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out var parsed))
        {
            time = parsed.TimeOfDay;
            return true;
        }

        return false;
    }

    /// <summary>Formats a parsable clock as HH:mm; unparsable text is preserved.</summary>
    public static string Format(string? value)
    {
        var text = (value ?? "").Trim();
        if (text is "" or "-")
        {
            return "";
        }

        return TryParse(text, out var time)
            ? $"{time.Hours:00}:{time.Minutes:00}"
            : text;
    }

    [GeneratedRegex(
        @"^(?<hour>\d{1,2})\s*(?:时|点)(?:\s*(?<minute>\d{1,2})\s*分?)?(?:\s*\d{1,2}\s*秒)?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ChineseTimePattern();

    [GeneratedRegex(
        @"^(?<hour>\d{1,2}):(?<minute>\d{2})(?::\d{2})?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ClockPattern();
}
