namespace EDetection.Domain;

public sealed record PowerTrend(string Device, DateOnly Date, int PriorDays, int ReverseHours,
    double MedianReverseHours, int RecurringHours, int NewHours, int? SimultaneousUpstreamHours);

/// <summary>Retain only sign and overlap counts within this run. A duplicate date is ambiguous.</summary>
public sealed class DailyPowerHistory
{
    public const int MinimumDays = 3;
    public const int WindowDays = 7;
    private sealed record Day(bool[] Reverse, string? Upstream);
    private readonly Dictionary<string, SortedDictionary<DateOnly, Day?>> _devices =
        new(StringComparer.OrdinalIgnoreCase);

    public void Observe(string device, DateOnly date, IReadOnlyDictionary<int, double>? active, string? upstream)
    {
        if (!_devices.TryGetValue(device, out var days))
        {
            days = [];
            _devices.Add(device, days);
        }
        if (days.ContainsKey(date) || active is not { Count: 24 })
        {
            days[date] = null;
            return;
        }
        var reverse = new bool[24];
        for (var hour = 0; hour < 24; hour++)
        {
            if (!active.TryGetValue(hour, out var value) || !double.IsFinite(value))
            {
                days[date] = null;
                return;
            }
            reverse[hour] = value < 0;
        }
        days.Add(date, new Day(reverse, upstream));
    }

    public IEnumerable<PowerTrend> Compare(Func<DateOnly, string, IReadOnlyDictionary<int, double>?> upstream)
    {
        foreach (var (name, days) in _devices)
        {
            if (days.Count <= MinimumDays) continue;
            var (date, today) = days.Last();
            if (today is null) continue;
            var prior = days.Where(p => p.Value is not null && p.Key < date &&
                date.DayNumber - p.Key.DayNumber <= WindowDays).Select(p => p.Value!).ToArray();
            if (prior.Length < MinimumDays) continue;
            var counts = prior.Select(d => d.Reverse.Count(v => v)).Order().ToArray();
            var median = (counts[(counts.Length - 1) / 2] + counts[counts.Length / 2]) / 2d;
            var hours = Enumerable.Range(0, 24).Where(h => today.Reverse[h]).ToArray();
            if (hours.Length == 0 && counts[^1] == 0) continue;
            var feeder = today.Upstream is { Length: > 0 } id ? upstream(date, id) : null;
            int? overlap = feeder is { Count: 24 } && Enumerable.Range(0, 24).All(feeder.ContainsKey)
                ? hours.Count(h => feeder[h] < 0) : null;
            yield return new PowerTrend(name, date, prior.Length, hours.Length, median,
                hours.Count(h => prior.All(d => d.Reverse[h])),
                hours.Count(h => prior.All(d => !d.Reverse[h])), overlap);
        }
    }
}
