using EDetection.Domain;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Detection;

internal sealed partial class DailyEvidence
{
    private readonly Dictionary<(string Key, DateOnly Date), DeviceDay?> _current = [];

    private static string[] IssueKeys(IReadOnlyList<ReportDetailPreview> details) =>
        details.SelectMany(d => d.SourceIssueTypes.Count > 0 ? d.SourceIssueTypes : new[] { d.IssueType ?? "" })
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t.StartsWith("设备离线", StringComparison.Ordinal) ? "设备离线" :
                t.StartsWith("传感器故障(", StringComparison.Ordinal) ? t.Split(',')[0] + ")" : t)
            .Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

    private readonly Dictionary<(string Key, DateOnly Date), IReadOnlyList<ReportDetailPreview>> _details = [];

    private void RecordDay(DeviceDay day, IReadOnlyList<ReportDetailPreview> details)
    {
        var identity = (day.Device.ToUpperInvariant(), day.Date);
        if (!_current.TryAdd(identity, day)) _current[identity] = null;
        else if (details.Count > 0) _details[identity] = details;
    }

    public IReadOnlyList<DeviceDay> PrepareHistory(IDeviceHistory store, string policy, CancellationToken token)
    {
        var accepted = _current.Values.OfType<DeviceDay>().ToArray();
        if (accepted.Length < _current.Count)
            AddNote("同一设备同日有多份日报，重复日期不写入设备历史。");
        if (accepted.Length == 0) return [];
        var through = accepted.Max(d => d.Date);
        var devices = accepted.Select(d => d.Device).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var prior = store.Read(policy, DateOnly.MinValue, through, token)
            .Where(d => devices.Contains(d.Device) && !_current.ContainsKey((d.Device.ToUpperInvariant(), d.Date)))
            .ToArray();
        var latest = accepted.GroupBy(d => d.Device, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Max(d => d.Date), StringComparer.OrdinalIgnoreCase);
        foreach (var day in prior)
        {
            token.ThrowIfCancellationRequested();
            var age = latest[day.Device].DayNumber - day.Date.DayNumber;
            if (age is > 0 and <= DailyPowerHistory.WindowDays && day.ReverseMask is int mask)
                _history.Observe(day.Device, day.Date, Enumerable.Range(0, 24)
                    .ToDictionary(h => h, h => (mask & (1 << h)) != 0 ? -1d : 1d), null);
        }
        foreach (var review in DeviceTimeline.Review(prior.Concat(accepted)))
        {
            token.ThrowIfCancellationRequested();
            var day = review.Day;
            if (_current.GetValueOrDefault((day.Device.ToUpperInvariant(), day.Date)) is not null &&
                _details.TryGetValue((day.Device.ToUpperInvariant(), day.Date), out var rows))
            {
                var comparison = review.Description;
                if (!day.Complete) comparison += " · 采样不完整，未比较日均电压";
                else if (day.MeanVoltage is double mean && review.VoltageBaseline is double reference)
                    comparison += $" · 日均 {mean:F1} V，前 {DeviceTimeline.Lookback} 天内 {review.BaselineDays} 个有效日中位数 {reference:F1} V";
                else comparison += " · 暂无可比电压基线";
                foreach (var row in rows) row.HistoryEvidence = comparison;
            }
            if (latest[day.Device] != day.Date) continue;
            if (review.Changes.Length > 0)
                AddNote($"{day.Device} {day.Date:yyyy-MM-dd} · {review.Description}");
            if (review.VoltageBaseline is double baseline && day.MeanVoltage is double value && day.Complete)
                AddNote($"{day.Device} {day.Date:yyyy-MM-dd} 三组电压日均 {value:F1} V，此前 30 天内 {review.BaselineDays} 个完整日中位数 {baseline:F1} V，偏差 {(value / baseline - 1):+0.0%;-0.0%;0.0%}。");
        }
        return accepted;
    }
}
