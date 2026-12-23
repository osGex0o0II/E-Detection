using static EDetection.NativeCore.Services.TelemetryCsv;
using EDetection.Domain;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Detection;

namespace EDetection.NativeCore.Services;

public static class FeederReportReader
{
    private static readonly string[] Suffixes = ["Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "有功功率", "无功功率"];

    private static string? CircuitAt(IReadOnlyList<string> header, int start)
    {
        if (header[start].Length <= 4 || !header[start].EndsWith("-Uab", StringComparison.Ordinal)) return null;
        var id = header[start][..^4];
        for (var offset = 1; offset < Suffixes.Length; offset++)
        {
            var cell = header[start + offset].AsSpan();
            if (cell.Length != id.Length + 1 + Suffixes[offset].Length || cell[id.Length] != '-' ||
                !cell[..id.Length].SequenceEqual(id) || !cell[(id.Length + 1)..].SequenceEqual(Suffixes[offset])) return null;
        }
        return id;
    }

    public static bool IsFeeder(string path)
    {
        if (Path.GetFileName(path).Contains("高压", StringComparison.Ordinal)) return true;
        try { return Discover(path).Any(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return false;
        }
    }

    public static IEnumerable<string> Discover(string path)
    {
        var first = ReadCsv(path, CancellationToken.None, lines => lines.MoveNext() ? lines.Current.ToString() : null, headerOnly: true);
        if (first == null) yield break;
        var header = SplitCsvLine(first);
        if (FindTimeColumnIndex(header, out var matched) != 0 || !matched) yield break;
        for (var i = 1; i + 7 < header.Count; i += 8)
        {
            if (CircuitAt(header, i) is { } id) yield return id;
        }
    }

    // Every circuit uses the same clock. Validate once, keeping at most 24
    // unique hourly samples. ReadCsv drains the rest for decoder and quote errors.
    private sealed record Day(IReadOnlyList<string> Header)
    {
        internal List<(TelemetryRow Cells, string Time, int Hour)> Rows { get; } = new(24);
        internal bool Invalid { get; set; }
    }

    private static Day? ReadDay(IEnumerator<ReadOnlyMemory<char>> lines)
    {
        if (!lines.MoveNext()) return null;
        var header = SplitCsvLine(lines.Current.ToString());
        if (!lines.MoveNext()) return null;
        var day = new Day(header);
        var hours = new HourlySeries();
        do
        {
            if (lines.Current.Span.IsWhiteSpace()) continue;
            var cells = new TelemetryRow(header.Count);
            cells.Parse(lines.Current.ToString());
            var time = cells[0].ToString();
            if (IsStatisticsTailRow(time)) continue;
            if (cells.Count != header.Count || !hours.Add(time, out var hour))
            {
                day.Invalid = true;
                day.Rows.Clear();
                break;
            }
            day.Rows.Add((cells, time, hour));
        } while (lines.MoveNext());
        return day;
    }

    internal static NativeFileAnalysis Inspect(DetectionSourceInfo info, string fileKey,
        IReadOnlyDictionary<string, DeviceProfile> profiles, DailyEvidence evidence, CancellationToken token)
    {
        var (path, source, _, _, date) = info;
        NativeFileAnalysis Skip(string reason)
        {
            evidence.AddNote(reason);
            return NativeFileAnalysis.Skipped(reason);
        }
        Day? day;
        try
        {
            day = ReadCsv(path, token, ReadDay);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return Skip($"{source} 高压日报读取失败，未参与核对。");
        }

        if (day == null)
        {
            return Skip($"{source} 高压日报没有数据行，未参与核对。");
        }
        var header = day.Header;
        if (header.Count == 0 || FindTimeColumnIndex(header, out var matched) != 0 || !matched)
        {
            return Skip($"{source} 高压日报未识别首列时间，未参与核对。");
        }
        var details = new List<ReportDetailPreview>();
        var checkedCircuits = 0;
        var incomplete = false;
        var ids = Enumerable.Range(0, (header.Count - 1) / 8)
            .Select(index => CircuitAt(header, 1 + index * 8)).ToArray();
        var duplicates = ids.OfType<string>().GroupBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        incomplete = duplicates.Count > 0;
        foreach (var duplicate in duplicates)
        {
            evidence.AddNote($"{source} 回路 {duplicate} 重名，未参与检测。");
            evidence.ObserveFeeder(date, duplicate, [], 0);
        }
        var allZero = new List<string>();
        var circuits = new List<(string Name, decimal? Kv, Dictionary<int, double> Voltages)>();
        var width = header.Count - (header[^1].Length == 0 ? 1 : 0);
        if (width <= 1 || (width - 1) % 8 != 0)
        {
            incomplete = true;
            evidence.AddNote($"{source} 高压列组不完整，请核对八列回路模板。");
        }
        for (var i = 1; i + 7 < header.Count; i += 8)
        {
            token.ThrowIfCancellationRequested();
            if (ids[(i - 1) / 8] is not { } id)
            {
                incomplete = true;
                evidence.AddNote($"{source} 第 {i + 1} 列起的回路表头不匹配，未参与核对。");
                continue;
            }
            if (duplicates.Contains(id)) continue;
            if (day.Invalid)
            {
                evidence.AddNote($"{source} {id} 时间重复、非整点或列数不匹配，未进行阈值判断。");
                evidence.ObserveFeeder(date, id, [], 0);
                continue;
            }
            var key = DeviceProfiles.FeederKey(fileKey, id);
            var profile = profiles.GetValueOrDefault(key);
            var kv = profile?.RatedVoltageKv;
            var limits = DeviceProfiles.Resolve(profiles, key);
            var scale = limits?.InputInVolts == true ? 1000d : 1d;
            var start = details.Count;
            var voltages = new Dictionary<int, double>(day.Rows.Count);
            var power = new Dictionary<int, double>(day.Rows.Count);
            var zeroHours = 0;
            var abnormalHours = 0;
            var sampled = 0;
            var complete = true;
            var inconsistent = 0;
            foreach (var (row, time, hour) in day.Rows)
            {
                token.ThrowIfCancellationRequested();
                double? Read(int offset)
                {
                    var (quality, value) = Measurement(Suffixes[offset], row[i + offset]);
                    if (offset < 3 && !double.IsFinite(value / scale * 1000)) return null;
                    return quality == MeasurementQuality.Valid ? value : null;
                }
                var p = Read(6);
                if (p.HasValue) power.Add(hour, p.Value);
                var a = Read(0) / scale;
                var b = Read(1) / scale;
                var c = Read(2) / scale;
                var ia = Read(3);
                var ib = Read(4);
                var ic = Read(5);
                complete &= a > 0 && b > 0 && c > 0 && ia.HasValue && ib.HasValue && ic.HasValue;
                var before = details.Count;
                FeederRules.Evaluate(info, id, time, limits, a, b, c, ia, ib, ic, details);
                sampled++;
                if (details.Count > before) abnormalHours++;
                if (a > 0 && b > 0 && c > 0)
                {
                    voltages.Add(hour, (a.Value + b.Value + c.Value) / 3);
                }
                if (a == 0 && b == 0 && c == 0)
                {
                    zeroHours++;
                    if (p == 0 && (ia > 0 || ib > 0 || ic > 0)) inconsistent++;
                }
            }
            if (power.Count + voltages.Count > 0)
                checkedCircuits++;
            if (sampled == 0 || power.Count + voltages.Count == 0) incomplete = true;
            if (sampled > 0)
                evidence.FeederDays.Add(new(fileKey, id, date, sampled, abnormalHours, details.Count - start, limits, info.RelativePath, complete));
            if (zeroHours == 24) allZero.Add(id);
            evidence.ObserveFeeder(date, id, power, inconsistent);
            circuits.Add((id, kv, voltages));
        }

        if (allZero.Count > 0)
        {
            evidence.AddNote($"{source} 有 {allZero.Count} 个回路在 24 个整点三组电压均为零，未参与电压比较（{string.Join("、", allZero)}）。");
        }
        var unique = circuits.Where(c => c.Voltages.Count > 0).ToList();
        evidence.RecordUnratedFeeders(unique.Count(c => c.Kv is null));
        foreach (var group in unique.Where(c => c.Kv > 0).GroupBy(c => c.Kv))
        {
            var peers = group.ToList();
            if (peers.Count < FeederComparison.MinimumPeers)
            {
                evidence.AddNote($"{source} 已登记且电压有效的 {group.Key} kV 回路仅 {peers.Count} 个，未达到同级比较所需的 {FeederComparison.MinimumPeers} 个（{string.Join("、", peers.Select(c => c.Name))}）。");
                continue;
            }
            var (deviations, comparedHours) = FeederComparison.Compare(peers.Select(c => c.Voltages).ToList());
            if (comparedHours < FeederComparison.MinimumHours)
            {
                evidence.AddNote($"{source} {group.Key} kV 仅有 {comparedHours} 个整点满足至少 {FeederComparison.MinimumPeers} 个同级有效回路的条件，无法判断持续偏差（{string.Join("、", peers.Select(c => c.Name))}）。");
                continue;
            }
            for (var index = 0; index < peers.Count; index++)
            {
                if (deviations[index] >= FeederComparison.MinimumHours)
                {
                    evidence.AddNote($"{source} {peers[index].Name} 在 {deviations[index]} 个整点的三组电压均值与同表 {group.Key} kV 回路中位数偏差达到 10%，请核对测量数据。");
                }
            }
        }

        if (details.Count > 0)
            return NativeFileAnalysis.Anomaly(source, details.Count,
                string.Join("、", details.Select(x => x.IssueType).Distinct()), detailPreview: details);
        return checkedCircuits == 0
            ? Skip($"{source} 无可检测的高压回路。")
            : new NativeFileAnalysis("normal", $"{source} 已核对 {checkedCircuits} 个高压回路，未配置的阈值不参与判定。", Incomplete: incomplete);
    }
}
