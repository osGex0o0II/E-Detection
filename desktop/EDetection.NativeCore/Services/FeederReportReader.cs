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
        return Suffixes.Select(s => $"{id}-{s}").SequenceEqual(header.Skip(start).Take(8)) ? id : null;
    }

    public static IEnumerable<string> Discover(string path)
    {
        var lines = ReadCsvLines(path, CancellationToken.None, headerOnly: true);
        if (lines.Count == 0) yield break;
        var header = SplitCsvLine(lines[0]);
        if (FindTimeColumnIndex(header, out var matched) != 0 || !matched) yield break;
        for (var i = 1; i + 7 < header.Count; i += 8)
        {
            if (CircuitAt(header, i) is { } id) yield return id;
        }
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
        IReadOnlyList<string> lines;
        try
        {
            lines = ReadCsvLines(path, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            return Skip($"{source} 高压日报读取失败，未参与核对。");
        }

        if (lines.Count < 2)
        {
            return Skip($"{source} 高压日报没有数据行，未参与核对。");
        }
        var header = SplitCsvLine(lines[0]);
        if (header.Count == 0 || FindTimeColumnIndex(header, out var matched) != 0 || !matched)
        {
            return Skip($"{source} 高压日报未识别首列时间，未参与核对。");
        }
        var rows = Records(lines, 0, true, token).ToList();
        var details = new List<ReportDetailPreview>();
        var checkedCircuits = 0;
        var duplicates = Enumerable.Range(0, (header.Count - 1) / 8)
            .Select(index => CircuitAt(header, 1 + index * 8))
            .OfType<string>().GroupBy(id => id, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1).Select(group => group.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var duplicate in duplicates)
            evidence.AddNote($"{source} 回路 {duplicate} 重名，未参与检测。");
        var allZero = new List<string>();
        var circuits = new List<(string Name, decimal? Kv, Dictionary<int, double> Voltages)>();
        var width = header.Count - (header[^1].Length == 0 ? 1 : 0);
        if (width <= 1 || (width - 1) % 8 != 0)
        {
            evidence.AddNote($"{source} 高压列组不完整，请核对八列回路模板。");
        }
        for (var i = 1; i + 7 < header.Count; i += 8)
        {
            token.ThrowIfCancellationRequested();
            if (CircuitAt(header, i) is not { } id)
            {
                evidence.AddNote($"{source} 第 {i + 1} 列起的回路表头不匹配，未参与核对。");
                continue;
            }
            if (duplicates.Contains(id)) continue;
            var profile = profiles.GetValueOrDefault(DeviceProfiles.FeederKey(fileKey, id));
            var kv = profile?.RatedVoltageKv;
            var limits = DeviceProfiles.Resolve(profiles, DeviceProfiles.FeederKey(fileKey, id));
            var scale = limits?.InputInVolts == true ? 1000d : 1d;
            var start = details.Count;
            var hours = new HourlySeries();
            var voltages = new Dictionary<int, double>();
            var power = new Dictionary<int, double>();
            var zeroHours = 0;
            var abnormalHours = 0;
            var sampled = 0;
            var inconsistent = 0;
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                if (row.Count != header.Count || !hours.Add(row[0], out var hour))
                {
                    details.RemoveRange(start, details.Count - start);
                    evidence.AddNote($"{source} {id} 时间重复、非整点或列数不匹配，未进行阈值判断。");
                    sampled = 0;
                    zeroHours = 0;
                    power.Clear();
                    voltages.Clear();
                    break;
                }
                double? Read(int offset)
                {
                    var (quality, value) = Measurement(Suffixes[offset], row[i + offset]);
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
                var before = details.Count;
                FeederRules.Evaluate(info, id, row[0], limits, a, b, c, ia, ib, ic, details);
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
            if (hours.Count > 0 && !hours.HasInvalidTime && power.Count + voltages.Count > 0)
                checkedCircuits++;
            if (sampled > 0 && (power.Count + voltages.Count > 0 || details.Count > start))
                evidence.FeederDays.Add(new(fileKey, id, date, sampled, abnormalHours, details.Count - start, limits, info.RelativePath));
            if (hours.Complete && zeroHours == 24) allZero.Add(id);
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
            : new NativeFileAnalysis("normal", $"{source} 已核对 {checkedCircuits} 个高压回路，未配置的阈值不参与判定。");
    }
}
