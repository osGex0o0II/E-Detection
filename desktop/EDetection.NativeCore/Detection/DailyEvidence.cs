using EDetection.Domain;
using EDetection.NativeCore.Services;
using System.Globalization;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Detection;

// Observations, not inferred equipment failures. Never infer upstream identity from correlation.
internal sealed partial class DailyEvidence
{
    internal List<EDetection.NativeCore.Services.FeederDay> FeederDays { get; } = [];
    private readonly List<string> _notes = [];
    private int _zeroFiles;
    private int _zeroSamples;
    private readonly Dictionary<(string Date, string Circuit), Dictionary<int, double>> _feeders = [];
    private readonly List<(string Name, string Date, string Circuit, Dictionary<int, double> Values)> _links = [];
    private readonly DailyPowerHistory _history = new();
    private int _completeCoreHours;
    private int _files;
    private int _circuits;
    private int _unratedFeeders;

    public void Observe(string name, string date, DeviceProfile? profile,
        IEnumerable<(string Time, IReadOnlyDictionary<string, double> Values)> samples,
        IReadOnlyList<ReportDetailPreview> details, string[] columns)
    {
        _files++;
        var power = new Dictionary<int, double>();
        var valid = new HashSet<string>(columns);
        var voltageSum = 0d;
        var hours = new HourlySeries();
        var complete = new HashSet<int>();
        var reverse = new List<string>();
        var ratios = new List<(double B, double C)>();
        int count = 0, zeros = 0;
        foreach (var (time, values) in samples)
        {
            count++;
            valid.IntersectWith(values.Keys);
            var unique = hours.Add(time, out var hour);
            if (unique && values.ContainsKey("Uab") && values.ContainsKey("Ubc") && values.ContainsKey("Uca")
                && values.ContainsKey("Ia") && values.ContainsKey("Ib") && values.ContainsKey("Ic")
                && values.ContainsKey("有功功率"))
            {
                complete.Add(hour);
            }
            else if (!unique && HourlySeries.TryHour(time, out var duplicate))
            {
                complete.Remove(duplicate);
            }
            if (values.TryGetValue("无功功率", out var q) && q == 0)
            {
                zeros++;
            }
            if (values.TryGetValue("有功功率", out var p) &&
                values.Keys.Any(k => k is "Ia" or "Ib" or "Ic"))
            {
                if (unique)
                {
                    power[hour] = p;
                }
                if (p < 0)
                {
                    reverse.Add(time);
                }
            }
            if (values.TryGetValue("Uab", out var a) && a > 0 &&
                values.TryGetValue("Ubc", out var b) && b > 0 &&
                values.TryGetValue("Uca", out var c) && c > 0)
            {
                voltageSum += (a + b + c) / 3;
                ratios.Add((b / a, c / a));
            }
        }

        _completeCoreHours += complete.Count;
        if (ReportDateText.TryParse(date, out var parsed))
        {
            var key = DeviceProfiles.Key(name);
            var day = DateOnly.FromDateTime(parsed);
            _history.Observe(key, day, hours.Complete ? power : null, profile?.VerifiedUpstream);
            RecordDay(new DeviceDay(key, day, IssueKeys(details),
                hours.Complete && complete.Count == 24 && valid.Count == columns.Length,
                hours.Complete && power.Count == 24 ? power.Where(p => p.Value < 0).Sum(p => 1 << p.Key) : null,
                hours.Complete && ratios.Count == 24 ? voltageSum / 24 : null, columns), details);
        }
        if (count == zeros)
        {
            _zeroFiles++;
            _zeroSamples += count;
        }
        if (reverse.Count > 0)
        {
            var source = profile?.Photovoltaic switch { true => "已登记光伏", false => "未接入光伏", _ => "光伏接入待核实" };
            var policy = profile?.ReviewReversePower() switch
            {
                ReversePowerReview.Permitted => "允许反送，保留方向记录",
                ReversePowerReview.VerifyRestriction => "禁止反送，需复核计量方向与并网约定",
                _ => "反送约定未知",
            };
            var times = string.Join("、", reverse.Take(24)) + (reverse.Count > 24 ? "…" : "");
            _notes.Add($"{name} 负有功 {reverse.Count} 个采样点（{times}），{source}，{policy}。");
        }
        if (!hours.Complete)
        {
            _notes.Add($"{name} 共 {count} 条采样，能唯一识别的整点为 {hours.Count} 个，未确认全天覆盖。");
            return;
        }
        if (profile?.VerifiedUpstream is { Length: > 0 } circuit && date.Length > 0 && date != "日期未知")
        {
            _links.Add((name, date, circuit, power));
        }

        // Advisory only. Require a complete hourly series and two stable, material deviations.
        if (ratios.Count == 24 && StableDeviation(ratios.Select(r => r.B)) && StableDeviation(ratios.Select(r => r.C)))
        {
            _notes.Add($"{name} 24 个整点电压固定比例偏差，Ubc/Uab ≈ {ratios.Average(r => r.B):P2}，Uca/Uab ≈ {ratios.Average(r => r.C):P2}。请核对计量与测点映射。");
        }
    }

    private static bool StableDeviation(IEnumerable<double> ratios) =>
        RatioBoundary.Compare(Math.Abs(ratios.Average() - 1), 0.1) >= 0 &&
        RatioBoundary.Compare(ratios.Max() - ratios.Min(), 0.005) <= 0;

    private static (string Date, string Circuit) FeederId(string date, string circuit) =>
        (date, circuit.ToUpperInvariant());

    public void RecordUnratedFeeders(int count) => _unratedFeeders += count;

    public void AddNote(string note) => _notes.Add(note);

    public void ObserveFeeder(string date, string circuit, Dictionary<int, double> power, int inconsistent)
    {
        if (power.Count == 0)
        {
            _notes.Add($"{circuit} 高压采样时间或数据无效，未参与上下游有功比对。");
            _feeders[FeederId(date, circuit)] = [];
            return;
        }
        _circuits++;
        if (power.Count != 24)
        {
            _notes.Add($"{date} {circuit} 仅有 {power.Count} 个有效整点有功值，未参与全天比对。");
        }
        if (inconsistent > 0)
        {
            _notes.Add($"{circuit} 有 {inconsistent} 个采样点电流非零但三组电压与有功均为零，请核实采集范围。");
        }
        if (!_feeders.TryAdd(FeederId(date, circuit), power))
        {
            _feeders[FeederId(date, circuit)] = [];
            _notes.Add($"{date} {circuit} 存在重复回路，未参与上下游比对。");
        }
    }

    public IReadOnlyList<string> Complete()
    {
        if (FeederDays.Any(d => d.Hours < 24))
            _notes.Add("部分高压回路未确认全天覆盖，仅按有效时段统计。");
        if (FeederDays.Any(d => d.Limits is null or
            { MinimumKv: null, MaximumKv: null, MaximumA: null, VoltageDeviationPercent: null, CurrentDeviationPercent: null }))
            _notes.Add("存在未设置阈值的高压回路，未进行越限判断。");
        if (_files > 0)
        {
            var expected = _files * 24;
            _notes.Add($"变压器日报核心字段完整率 {_completeCoreHours}/{expected}（{100d * _completeCoreHours / expected:F1}%），按三组电压、三相电流和有功均有效的唯一整点计算。");
        }
        if (_zeroFiles > 0)
        {
            _notes.Insert(0, $"{_files} 份变压器有效文件中，{_zeroFiles} 份无功功率全零，共 {_zeroSamples} 个采样点。请核对导出模板及点位配置。");
        }
        if (_circuits > 0)
        {
            _notes.Add($"高压日报另行解析 {_circuits} 组回路，按回路档案独立判定，未配置的阈值不参与判定。");
        }
        if (_unratedFeeders > 0)
        {
            _notes.Add($"有 {_unratedFeeders} 组回路具备有效电压数据，但未登记电压等级，未参与同级电压比较。可在设置的设备档案中登记。");
        }
        foreach (var link in _links)
        {
            if (_feeders.TryGetValue(FeederId(link.Date, link.Circuit), out var upstream) && upstream.Count == 24 && link.Values.Count == 24)
            {
                var both = link.Values.Count(p => p.Value < 0 && upstream[p.Key] < 0);
                var opposite = link.Values.Count(p => p.Value < 0 && upstream[p.Key] > 0);
                var zero = link.Values.Count(p => p.Value < 0 && upstream[p.Key] == 0);
                _notes.Add($"{link.Name} 与 {link.Circuit} 同日 24 个整点中，上下游同时负有功 {both} 次，下游负有功且上游为正 {opposite} 次、为零 {zero} 次。");
            }
            else
            {
                _notes.Add($"{link.Name} 上下游采样不完整或回路不唯一，未比对。");
            }
        }
        foreach (var trend in _history.Compare((day, circuit) =>
            _feeders.GetValueOrDefault(FeederId(day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), circuit))))
        {
            var overlap = trend.SimultaneousUpstreamHours is int count ? $"，其中与已确认上游同时为负 {count} 个" : "";
            _notes.Add($"{trend.Device} {trend.Date:yyyy-MM-dd} 负有功 {trend.ReverseHours} 个整点{overlap}。" +
                $"此前 7 天内 {trend.PriorDays} 个完整日的中位数为 {trend.MedianReverseHours:0.#} 个整点，" +
                $"当日有 {trend.RecurringHours} 个整点在每个对照日均为负，另有 {trend.NewHours} 个此前未出现。");
        }
        return _notes;
    }
}
