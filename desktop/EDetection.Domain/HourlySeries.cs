using System.Globalization;

namespace EDetection.Domain;

public sealed class HourlySeries
{
    private readonly HashSet<int> _hours = [];
    public int Count => _hours.Count;
    public bool HasInvalidTime { get; private set; }
    public bool Complete => !HasInvalidTime && Count == 24;

    public bool Add(string time, out int hour)
    {
        if (TryHour(time, out hour) && _hours.Add(hour)) return true;
        HasInvalidTime = true;
        return false;
    }

    public static bool TryHour(string time, out int hour)
    {
        var value = time.Trim();
        hour = -1;
        if (value.EndsWith(":00:00", StringComparison.Ordinal))
        {
            value = value[..^6];
        }
        else if (value.EndsWith(":00", StringComparison.Ordinal))
        {
            value = value[..^3];
        }
        else if (value.EndsWith('时'))
        {
            value = value[..^1];
        }
        return value.Length is 1 or 2 && !value.Contains('\0') &&
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out hour) && hour is >= 0 and < 24;
    }
}
