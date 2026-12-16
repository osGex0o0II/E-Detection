namespace EDetection.Domain;

public sealed record DeviceDay(string Device, DateOnly Date, string[] Issues, bool Complete,
    int? ReverseMask, double? MeanVoltage, string[] Columns);

public interface IDeviceHistory
{
    IReadOnlyList<DeviceDay> Read(string policy, DateOnly from, DateOnly through, CancellationToken token);
    void Save(string policy, IReadOnlyList<DeviceDay> days, CancellationToken token);
}

public sealed record DeviceReview(DeviceDay Day, string[] Changes, double? VoltageBaseline, int BaselineDays)
{
    public string Description => Changes.Length == 0
        ? Day.Complete ? "未见异常" : "采样不完整"
        : string.Join("，", Changes.Select(text => text.Split(" · ", 2))
            .GroupBy(parts => parts[0])
            .Select(group => $"{group.Key} · {string.Join("、", group.Select(parts => parts.Last()))}"));
}

public static class DeviceTimeline
{
    public const int Lookback = 30;
    public const int MinimumBaselineDays = 7;

    public static IEnumerable<DeviceReview> Review(IEnumerable<DeviceDay> days)
    {
        foreach (var group in days.GroupBy(d => d.Device, StringComparer.OrdinalIgnoreCase))
        {
            var active = new Dictionary<string, DeviceDay>(StringComparer.Ordinal);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var prior = new Queue<DeviceDay>();
            foreach (var day in group.OrderBy(d => d.Date))
            {
                while (prior.Count > 0 && day.Date.DayNumber - prior.Peek().Date.DayNumber > Lookback)
                    prior.Dequeue();
                var voltage = prior.Where(d => d.MeanVoltage.HasValue && d.Complete)
                    .Select(d => d.MeanVoltage!.Value).Order().ToArray();
                double? median = voltage.Length < MinimumBaselineDays ? null :
                    (voltage[(voltage.Length - 1) / 2] + voltage[voltage.Length / 2]) / 2;
                var changes = new List<string>();
                foreach (var issue in day.Issues.Distinct(StringComparer.Ordinal))
                {
                    var status = !seen.Add(issue) ? "再次出现" : "首次记录";
                    if (active.TryGetValue(issue, out var last))
                        status = day.Date.DayNumber - last.Date.DayNumber == 1 ? "持续" : "间隔后再见";
                    changes.Add($"{status} · {issue}");
                    active[issue] = day;
                }
                foreach (var (issue, last) in active.ToArray())
                {
                    if (last.Date == day.Date) continue;
                    if (!day.Complete || !last.Columns.All(c => day.Columns.Contains(c)))
                    {
                        changes.Add($"待核实 · {issue}");
                        continue;
                    }
                    active.Remove(issue);
                    changes.Add($"已恢复 · {issue}");
                }
                prior.Enqueue(day);
                yield return new DeviceReview(day, changes.ToArray(), median, voltage.Length);
            }
        }
    }
}
