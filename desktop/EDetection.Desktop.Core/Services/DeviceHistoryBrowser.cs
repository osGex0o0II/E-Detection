using EDetection.Domain;

namespace EDetection.Desktop.Services;

public enum HistoryFilter { All, Issues, Incomplete, Recovered, Normal }

public sealed record DeviceHistoryItem(string Device, string Date, string Detail, string Week, string WeekDescription);
public sealed record DeviceHistoryPage(int Number, int Pages, int Matches, IReadOnlyList<DeviceHistoryItem> Items);

public sealed class DeviceHistoryBrowser
{
    public const int PageSize = 25;
    private readonly Dictionary<(string Key, DateOnly Date), DeviceReview> _lookup = [];
    private readonly List<(DeviceReview Review, string Date, string Text)> _entries = [];

    public DeviceHistoryBrowser(IEnumerable<DeviceReview> reviews)
    {
        foreach (var review in reviews)
        {
            var day = review.Day;
            _lookup[(day.Device.ToUpperInvariant(), day.Date)] = review;
            var coverage = !day.Complete && review.Changes.Length > 0 ? " · 采样不完整" : "";
            var voltage = day.MeanVoltage is double mean ? $" · 日均 {mean:F1} V" : "";
            var baseline = review.VoltageBaseline is double reference ? $" · 基线 {reference:F1} V" : "";
            _entries.Add((review, day.Date.ToString("yyyy-MM-dd"), $"{review.Description}{coverage}{voltage}{baseline}"));
        }
    }

    public int Count => _entries.Count;

    public DeviceHistoryPage Search(string query, HistoryFilter filter, int page)
    {
        query = query.Trim();
        var matches = query.Length == 0 && filter == HistoryFilter.All ? _entries : _entries.Where(entry =>
        {
            var day = entry.Review.Day;
            if (query.Length > 0 && !day.Device.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !entry.Text.Contains(query, StringComparison.OrdinalIgnoreCase)
                && !entry.Date.Contains(query, StringComparison.Ordinal)) return false;
            return filter switch
            {
                HistoryFilter.Issues => day.Issues.Length > 0,
                HistoryFilter.Incomplete => !day.Complete,
                HistoryFilter.Recovered => entry.Review.Changes.Any(c => c.StartsWith("已恢复 · ", StringComparison.Ordinal)),
                HistoryFilter.Normal => day.Complete && entry.Review.Changes.Length == 0 && day.Issues.Length == 0,
                _ => true,
            };
        }).ToList();
        var pages = Math.Max(1, (matches.Count + PageSize - 1) / PageSize);
        page = Math.Clamp(page, 1, pages);
        var items = matches.Skip((page - 1) * PageSize).Take(PageSize)
            .Select(e => Format(e.Review.Day, e.Text)).ToList();
        return new(page, pages, matches.Count, items);
    }

    private DeviceHistoryItem Format(DeviceDay day, string detail)
    {
        const string suffix = "变压器运行日报";
        var name = day.Device.EndsWith(suffix, StringComparison.Ordinal) && day.Device.Length > suffix.Length
            ? day.Device[..^suffix.Length] : day.Device;
        var key = day.Device.ToUpperInvariant();
        var symbols = new List<string>();
        var descriptions = new List<string>();
        for (var offset = 6; offset >= 0; offset--)
        {
            if (day.Date.DayNumber < offset) { symbols.Add("–"); continue; }
            var date = day.Date.AddDays(-offset);
            _lookup.TryGetValue((key, date), out var sample);
            var (symbol, label) = sample switch
            {
                null => ("–", "无记录"),
                { Day.Issues.Length: > 0 } => ("●", "有异常"),
                { Day.Complete: false } => ("△", "不完整"),
                { Changes.Length: > 0 } => ("◇", "状态变化"),
                _ => ("○", "正常"),
            };
            symbols.Add(symbol);
            descriptions.Add($"{date:MM-dd} {label}");
        }
        return new(name, day.Date.ToString("yyyy-MM-dd"), detail,
            string.Join(" ", symbols), string.Join(Environment.NewLine, descriptions));
    }
}
