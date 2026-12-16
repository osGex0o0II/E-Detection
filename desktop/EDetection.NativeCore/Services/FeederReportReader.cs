using static EDetection.NativeCore.Services.TelemetryCsv;
using EDetection.Domain;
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

    internal static void Inspect(string path, string date, string fileKey,
        IReadOnlyDictionary<string, DeviceProfile> profiles, DailyEvidence evidence, CancellationToken token)
    {
        var source = Path.GetFileName(path);
        IReadOnlyList<string> lines;
        try
        {
            lines = ReadCsvLines(path, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException)
        {
            evidence.AddNote($"{source} 高压日报读取失败，未参与核对。");
            return;
        }

        if (lines.Count < 2)
        {
            evidence.AddNote($"{source} 高压日报没有数据行，未参与核对。");
            return;
        }
        var header = SplitCsvLine(lines[0]);
        if (header.Count == 0 || FindTimeColumnIndex(header, out var matched) != 0 || !matched)
        {
            evidence.AddNote($"{source} 高压日报未识别首列时间，未参与核对。");
            return;
        }
        var rows = Records(lines, 0, true, token).ToList();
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
            var kv = profiles.GetValueOrDefault(DeviceProfiles.FeederKey(fileKey, id))?.RatedVoltageKv;
            var hours = new HourlySeries();
            var voltages = new Dictionary<int, double>();
            var power = new Dictionary<int, double>();
            var zeroHours = 0;
            var inconsistent = 0;
            foreach (var row in rows)
            {
                token.ThrowIfCancellationRequested();
                if (row.Count != header.Count || !hours.Add(row[0], out var hour))
                {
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
                var a = Read(0);
                var b = Read(1);
                var c = Read(2);
                if (a > 0 && b > 0 && c > 0)
                {
                    voltages.Add(hour, (a.Value + b.Value + c.Value) / 3);
                }
                if (a == 0 && b == 0 && c == 0)
                {
                    zeroHours++;
                    if (p == 0 && (Read(3) > 0 || Read(4) > 0 || Read(5) > 0)) inconsistent++;
                }
            }
            if (hours.Complete && zeroHours == 24) allZero.Add(id);
            evidence.ObserveFeeder(date, id, power, inconsistent);
            circuits.Add((id, kv, voltages));
        }

        if (allZero.Count > 0)
        {
            evidence.AddNote($"{source} 有 {allZero.Count} 个回路在 24 个整点三组电压均为零，未参与电压比较（{string.Join("、", allZero)}）。");
        }
        var unique = circuits.GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() == 1).Select(g => g.First()).Where(c => c.Voltages.Count > 0).ToList();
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
    }
}
