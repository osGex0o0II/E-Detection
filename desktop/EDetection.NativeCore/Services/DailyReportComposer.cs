using System.Globalization;
using System.Text.RegularExpressions;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

/// <summary>
/// One row of the daily device report: one device and one calendar day.
/// The first five properties keep the original A-D contract while the E-L
/// properties add identity, quality and metric context for the professional
/// workbook.  The explicit constructor preserves the old five-argument shape.
/// </summary>
public sealed record DailyReportRow
{
    public DailyReportRow(
        string device,
        DateTime? date,
        string conclusion,
        string summary,
        string severity)
    {
        Device = device;
        Date = date;
        Conclusion = conclusion;
        Summary = summary;
        Severity = severity;
    }

    public string Device { get; init; }

    public DateTime? Date { get; init; }

    public string Conclusion { get; init; }

    public string Summary { get; init; }

    public string Severity { get; init; }

    public string DeviceId { get; init; } = "";

    public string Location { get; init; } = "";

    public int AnomalyCount { get; init; }

    public string AnomalyTimeRange { get; init; } = "—";

    public string DataQuality { get; init; } = DailyReportComposer.DataQualityNormal;

    public string KeyMetrics { get; init; } = "—";

    public string SourceFiles { get; init; } = "";

    public string FriendlyDevice { get; init; } = "";

    public string DeviceKey { get; init; } = "";

    public IReadOnlyList<ReportMetricSummary> Metrics { get; init; } = [];

    public IReadOnlyList<string> SourceFilePaths { get; init; } = [];

    public IReadOnlyList<string> SourceFileNames { get; init; } = [];

    public DateTime? FirstAnomalyAt { get; init; }

    public DateTime? LastAnomalyAt { get; init; }
}

/// <summary>
/// Pure aggregator for the daily device report.  It never invents device-days:
/// only dates that actually occur in the processed CSV files produce a row.
/// </summary>
public static partial class DailyReportComposer
{
    public const string UnknownDate = "日期未知";
    public const string NormalConclusion = "正常";
    public const string FaultConclusion = "故障";
    public const string NormalSummary = "—";
    public const string FaultSummaryFallback = "电气异常";
    public const string DataQualityNormal = "正常";
    public const string DataQualityAnomaly = "异常";
    public const string DataQualityIncomplete = "数据不完整";

    private const string RootBuilding = "根目录";
    private const string UnnamedDevice = "未命名设备";

    public static IReadOnlyList<DailyReportRow> Compose(
        IEnumerable<NativeReportFileRow> files,
        IEnumerable<ReportDetailPreview> details,
        CancellationToken cancellationToken = default) =>
        Compose(files, details, inputRoot: null, cancellationToken);

    public static IReadOnlyList<DailyReportRow> Compose(
        IEnumerable<NativeReportFileRow> files,
        IEnumerable<ReportDetailPreview> details,
        string? inputRoot,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(details);

        var days = new Dictionary<string, DayAccumulator>(StringComparer.Ordinal);
        var keysByPath = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var keysBySource = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(file.Status, "skipped", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var deviceId = string.IsNullOrWhiteSpace(file.DeviceId)
                ? BuildDeviceId(file.Transformer, file.RelativePath)
                : file.DeviceId;
            var device = BuildDeviceDisplayName(
                file.Building,
                file.Transformer,
                file.RelativePath);
            var deviceKey = BuildDeviceAggregationKey(
                file.Building,
                file.Transformer,
                file.RelativePath);
            var date = ParseReportDate(file.Date);
            // The display name is intentionally user friendly and can collapse
            // 1TM1/1TM2 into "1号变压器" or every unrecognised file into
            // "未命名设备".  The aggregation key therefore uses the stable
            // source identity instead of the display name.
            var key = BuildDayKey(deviceKey, date);
            if (!days.TryGetValue(key, out var day))
            {
                day = new DayAccumulator(
                    key,
                    deviceKey,
                    device,
                    deviceId,
                    BuildFriendlyDeviceName(file.Building, file.Transformer),
                    date,
                    inputRoot);
                days.Add(key, day);
            }

            day.AddFile(file);

            var path = NormalizePath(file.RelativePath);
            if (path.Length > 0)
            {
                keysByPath[path] = key;
            }

            var source = (file.SourceFile ?? "").Trim();
            if (source.Length > 0)
            {
                if (!keysBySource.TryGetValue(source, out var keys))
                {
                    keys = [];
                    keysBySource.Add(source, keys);
                }

                if (!keys.Contains(key, StringComparer.Ordinal))
                {
                    keys.Add(key);
                }
            }
        }

        foreach (var detail in details)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!TryResolveDayKey(detail, days, keysByPath, keysBySource, out var key)
                || !days.TryGetValue(key, out var day))
            {
                continue;
            }

            day.AddDetail(detail);
        }

        return days.Values
            .Select(day => day.ToRow())
            .OrderBy(static row => row.Date.HasValue ? 0 : 1)
            .ThenBy(static row => row.Date ?? DateTime.MaxValue)
            .ThenBy(static row => row.Conclusion == FaultConclusion ? 0 : 1)
            .ThenByDescending(static row => SeverityRank(row.Severity))
            .ThenBy(static row => row.DeviceId, StringComparer.Ordinal)
            .ThenBy(static row => row.Device, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>
    /// Raw device id first.  The friendly alias is only appended when the
    /// caller supplies one explicitly (for example "4号变压器（1TM4）").
    /// </summary>
    public static string BuildDeviceDisplayName(
        string? building,
        string? transformer,
        string? relativePath = null,
        string? alias = null) =>
        LocationDisplayFormatter.FormatDevice(
            BuildDeviceId(transformer, relativePath),
            alias);

    public static string BuildDeviceId(string? transformer, string? relativePath)
    {
        var rawTransformer = (transformer ?? "").Trim();
        if (TransformerPattern().IsMatch(rawTransformer))
        {
            return rawTransformer;
        }

        var stem = GetFileStem(relativePath);
        var withoutDates = DateFragmentPattern()
            .Replace(stem, "")
            .Trim(' ', '_', '-');
        if (withoutDates.Length > 0)
        {
            return withoutDates;
        }

        return rawTransformer.Length > 0 ? rawTransformer : UnnamedDevice;
    }

    public static string BuildFriendlyDeviceName(string? building, string? transformer)
    {
        var rawTransformer = (transformer ?? "").Trim();
        var transformerMatch = TransformerPattern().Match(rawTransformer);
        var device = transformerMatch.Success
            ? $"{transformerMatch.Groups["number"].Value}号变压器"
            : rawTransformer.Contains("充电桩", StringComparison.Ordinal)
                ? rawTransformer
                : UnnamedDevice;
        var rawBuilding = (building ?? "").Trim();
        return rawBuilding.Length == 0
               || string.Equals(rawBuilding, RootBuilding, StringComparison.Ordinal)
            ? device
            : $"{rawBuilding}·{device}";
    }

    /// <summary>
    /// Stable aggregation identity for one device.  Numbered transformers keep
    /// their raw token (1TM1 and 1TM2 are different devices even though both
    /// display as 1号变压器); every other input falls back to the date-free
    /// file stem, which separates two charging piles or two unknown files
    /// sharing a day.  Files that represent the same device keep the same
    /// token, so multiple CSVs still merge into one device-day.
    /// </summary>
    public static string BuildDeviceAggregationKey(
        string? building,
        string? transformer,
        string? relativePath)
    {
        var normalizedBuilding = NormalizeIdentityToken(building, RootBuilding);
        var rawTransformer = (transformer ?? "").Trim();
        string deviceIdentity;
        if (TransformerPattern().IsMatch(rawTransformer))
        {
            deviceIdentity = NormalizeIdentityToken(rawTransformer);
        }
        else
        {
            var directory = GetRelativeDirectory(relativePath);
            var stem = GetFileStem(relativePath);
            var withoutDates = DateFragmentPattern().Replace(stem, "");
            var sourceIdentity = NormalizeIdentityToken(withoutDates);
            if (sourceIdentity.Length == 0)
            {
                sourceIdentity = NormalizeIdentityToken(rawTransformer);
            }

            // Non-numbered devices (charging piles, unrecognised files) have
            // no unique token in Transformer.  The date-free stem separates
            // 充电桩A/B and the directory separates two same-named piles that
            // live in different subfolders of one building.
            deviceIdentity =
                $"{NormalizeIdentityToken(directory)}\u001e{sourceIdentity}";
        }

        return $"{normalizedBuilding}\u001e{deviceIdentity}";
    }

    public static DateTime? ParseReportDate(string? value)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0 || string.Equals(text, UnknownDate, StringComparison.Ordinal))
        {
            return null;
        }

        return DateTime.TryParseExact(
            text,
            ["yyyy-MM-dd", "yyyyMMdd", "yyyy_MM_dd"],
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? parsed.Date
            : null;
    }

    private static bool TryResolveDayKey(
        ReportDetailPreview detail,
        IReadOnlyDictionary<string, DayAccumulator> days,
        IReadOnlyDictionary<string, string> keysByPath,
        IReadOnlyDictionary<string, List<string>> keysBySource,
        out string key)
    {
        var path = NormalizePath(detail.RelativePath);
        if (path.Length > 0 && keysByPath.TryGetValue(path, out key!))
        {
            return true;
        }

        var source = (detail.SourceFile ?? "").Trim();
        if (source.Length > 0
            && keysBySource.TryGetValue(source, out var sourceKeys)
            && sourceKeys.Count == 1)
        {
            key = sourceKeys[0];
            return true;
        }

        var deviceId = BuildDeviceId(detail.Transformer, detail.RelativePath);
        var date = ParseReportDate(detail.Date);
        DayAccumulator? uniqueCandidate = null;
        var candidateCount = 0;
        foreach (var candidate in days.Values)
        {
            if (candidate.Date == date
                && string.Equals(candidate.DeviceId, deviceId, StringComparison.Ordinal))
            {
                candidateCount++;
                uniqueCandidate = candidate;
            }
        }

        if (candidateCount == 1 && uniqueCandidate is not null)
        {
            key = uniqueCandidate.Key;
            return true;
        }

        key = "";
        return false;
    }

    private static string BuildDayKey(string deviceIdentity, DateTime? date) =>
        $"{deviceIdentity}\u001f{date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? UnknownDate}";

    private static string NormalizeIdentityToken(string? value, string? rootValue = null)
    {
        var text = (value ?? "").Trim();
        if (rootValue is not null
            && string.Equals(text, rootValue, StringComparison.Ordinal))
        {
            text = "";
        }

        // Separators and casing are presentation details of a file name, not
        // device identity; fold them so "A_1TM" and "a-1tm" merge.
        var token = Regex.Replace(text, @"[\s_\-]+", "");
        return token.ToUpperInvariant();
    }

    private static string GetFileStem(string? relativePath)
    {
        var path = NormalizePath(relativePath);
        var slash = path.LastIndexOf('/');
        var fileName = slash >= 0 ? path[(slash + 1)..] : path;
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }

    private static string GetRelativeDirectory(string? relativePath)
    {
        var path = NormalizePath(relativePath);
        var slash = path.LastIndexOf('/');
        return slash > 0 ? path[..slash] : "";
    }

    private static string NormalizePath(string? relativePath) =>
        (relativePath ?? "").Trim().Replace('\\', '/');

    private static IEnumerable<string> SplitIssueTypes(string? issueType) =>
        (issueType ?? "")
            .Split([';', '；', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static SummaryEntry NormalizeIssue(string? issueType)
    {
        var text = issueType ?? "";
        var phasePoint = ExtractPhasePoint(text);

        if (text.Contains("设备离线", StringComparison.Ordinal))
        {
            var hasVoltage = text.Contains("Uab", StringComparison.OrdinalIgnoreCase)
                             || text.Contains("Ubc", StringComparison.OrdinalIgnoreCase)
                             || text.Contains("Uca", StringComparison.OrdinalIgnoreCase)
                             || text.Contains("电压", StringComparison.Ordinal);
            var hasCurrent = text.Contains("Ia", StringComparison.Ordinal)
                             || text.Contains("Ib", StringComparison.Ordinal)
                             || text.Contains("Ic", StringComparison.Ordinal)
                             || text.Contains("电流", StringComparison.Ordinal);
            return new SummaryEntry(
                0,
                "设备离线",
                hasVoltage && hasCurrent ? "电压电流" : hasVoltage ? "电压" : hasCurrent ? "电流" : "电气量");
        }

        if (text.Contains("PT接线", StringComparison.OrdinalIgnoreCase)
            || text.Contains("接线异常", StringComparison.Ordinal))
        {
            return new SummaryEntry(1, "电压接线异常", PointOrThreePhase(phasePoint, "电压"));
        }

        if (text.Contains("电压", StringComparison.Ordinal))
        {
            if (text.Contains("不平衡", StringComparison.Ordinal))
            {
                return new SummaryEntry(2, "电压不平衡", PointOrThreePhase(phasePoint, "电压"));
            }

            if (text.Contains("过低", StringComparison.Ordinal))
            {
                return new SummaryEntry(2, "电压过低", PointOrThreePhase(phasePoint, "电压"));
            }

            if (text.Contains("过高", StringComparison.Ordinal))
            {
                return new SummaryEntry(2, "电压过高", PointOrThreePhase(phasePoint, "电压"));
            }

            return new SummaryEntry(2, "电压异常", phasePoint.Length > 0 ? phasePoint + "电压" : "电压");
        }

        if (text.Contains("电流", StringComparison.Ordinal))
        {
            if (text.Contains("不平衡", StringComparison.Ordinal))
            {
                return new SummaryEntry(3, "电流不平衡", PointOrThreePhase(phasePoint, "电流"));
            }

            return new SummaryEntry(
                3,
                text.Contains("过大", StringComparison.Ordinal) ? "电流过大" : "电流异常",
                PointOrThreePhase(phasePoint, "电流"));
        }

        if (text.Contains("CT", StringComparison.OrdinalIgnoreCase)
            || text.Contains("极性", StringComparison.Ordinal))
        {
            return new SummaryEntry(4, "功率极性异常", "有功功率");
        }

        if (text.Contains("有功", StringComparison.Ordinal))
        {
            return new SummaryEntry(5, "有功功率异常", "有功功率");
        }

        if (text.Contains("功率因数", StringComparison.Ordinal))
        {
            return new SummaryEntry(6, "功率因数异常", "功率因数");
        }

        if (text.Contains("传感器", StringComparison.Ordinal))
        {
            return new SummaryEntry(8, "传感器异常", PointOrThreePhase(phasePoint, "温度") + "传感器");
        }

        if (text.Contains("温度", StringComparison.Ordinal))
        {
            if (text.Contains("过高", StringComparison.Ordinal))
            {
                return new SummaryEntry(7, "温度过高", PointOrThreePhase(phasePoint, "温度"));
            }

            if (text.Contains("过低", StringComparison.Ordinal))
            {
                return new SummaryEntry(7, "温度过低", PointOrThreePhase(phasePoint, "温度"));
            }

            return new SummaryEntry(7, "温度异常", PointOrThreePhase(phasePoint, "温度"));
        }

        if (text.Contains("冻结", StringComparison.Ordinal))
        {
            return new SummaryEntry(9, "数据冻结", "核心测点");
        }

        if (text.Contains("恒定", StringComparison.Ordinal))
        {
            return new SummaryEntry(9, "数据恒定", "无功功率功率因数");
        }

        return new SummaryEntry(10, "电气异常", "电气量");
    }

    private static string PointOrThreePhase(string phasePoint, string measurement) =>
        phasePoint.Length > 0 ? phasePoint + measurement : $"三相{measurement}";

    private static string ExtractPhasePoint(string text)
    {
        var match = PhasePattern().Match(text);
        if (!match.Success)
        {
            return "";
        }

        var phases = match.Groups["phases"].Value;
        return string.Equals(phases, "A/B/C", StringComparison.Ordinal) ? "" : $"{phases}相";
    }

    private static int SeverityRank(string? severity) =>
        severity switch
        {
            "高" => 3,
            "中" => 2,
            "低" => 1,
            _ => 0,
        };

    private static string SeverityLabel(int rank) =>
        rank >= 3 ? "高" : rank == 2 ? "中" : "低";

    private static string BuildKeyMetrics(IReadOnlyList<ReportMetricSummary> metrics)
    {
        var parts = metrics
            .Where(static metric => metric.SampleCount > 0)
            .Take(5)
            .Select(static metric =>
            {
                var unit = metric.Unit is ReportMetricCatalog.UnknownValue or ReportMetricCatalog.SourceUnit
                    ? metric.Unit == ReportMetricCatalog.SourceUnit
                        ? "（源单位）"
                        : ""
                    : $" {metric.Unit}";
                return $"{metric.Name} {ReportMetricCatalog.FormatNumber(metric.Minimum)}/"
                       + $"{ReportMetricCatalog.FormatNumber(metric.Average)}/"
                       + $"{ReportMetricCatalog.FormatNumber(metric.Maximum)}{unit}";
            })
            .ToList();
        return parts.Count > 0 ? string.Join("；", parts) : "—";
    }

    private static string BuildTimeRange(IReadOnlyList<string> times)
    {
        var normalized = times
            .Select(ReportMetricCatalog.NormalizeTime)
            .Where(static time => time.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        return normalized.Count switch
        {
            0 => "—",
            1 => normalized[0],
            _ => $"{normalized[0]}–{normalized[^1]}",
        };
    }

    private static DateTime? BuildDetailDateTime(ReportDetailPreview detail, DateTime? fallbackDate)
    {
        var date = ParseReportDate(detail.Date) ?? fallbackDate;
        if (!date.HasValue)
        {
            return null;
        }

        var time = ReportMetricCatalog.NormalizeTime(detail.Time);
        if (time.Length == 0)
        {
            return date.Value;
        }

        return DateTime.TryParseExact(
            time,
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? date.Value.Add(parsed.TimeOfDay)
            : date.Value;
    }

    [GeneratedRegex(
        @"^(?<number>\d+)\s*TM[a-zA-Z]*\d*$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TransformerPattern();

    // Mirrors the backend's report-date parser.  Source stems are the stable
    // fallback identity for unnamed devices and charging piles; the date is
    // already part of the day key, so it must not leak into the device token.
    [GeneratedRegex(
        @"(?<!\d)(\d{4}[_\-]?\d{2}[_\-]?\d{2}|\d{8})(?!\d)",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateFragmentPattern();

    [GeneratedRegex(@"(?<phases>[ABC](?:/[ABC])*)相", RegexOptions.CultureInvariant)]
    private static partial Regex PhasePattern();

    private sealed record SummaryEntry(
        int Category,
        string Type,
        string Point,
        int SeverityRankValue = 0);

    private sealed class DayAccumulator
    {
        private readonly List<NativeReportFileRow> _files = [];
        private readonly List<ReportDetailPreview> _details = [];
        private bool _hasAnomalyFile;

        public DayAccumulator(
            string key,
            string deviceKey,
            string device,
            string deviceId,
            string friendlyDevice,
            DateTime? date,
            string? inputRoot)
        {
            Key = key;
            DeviceKey = deviceKey;
            Device = device;
            DeviceId = deviceId;
            FriendlyDevice = friendlyDevice;
            Date = date;
            InputRoot = inputRoot;
        }

        public string Key { get; }

        public string DeviceKey { get; }

        public string Device { get; }

        public string DeviceId { get; }

        public string FriendlyDevice { get; }

        public DateTime? Date { get; }

        public string? InputRoot { get; }

        public void AddFile(NativeReportFileRow file)
        {
            _files.Add(file);
            if (string.Equals(file.Status, "anomaly", StringComparison.OrdinalIgnoreCase))
            {
                _hasAnomalyFile = true;
            }
        }

        public void AddDetail(ReportDetailPreview detail) => _details.Add(detail);

        public DailyReportRow ToRow()
        {
            var isFault = _hasAnomalyFile || _details.Count > 0;
            var metrics = AggregateMetrics();
            var sourcePaths = _files
                .Select(static file => NormalizePath(file.RelativePath))
                .Where(static path => path.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var sourceNames = _files
                .Select(static file => (file.SourceFile ?? "").Trim())
                .Where(static name => name.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var location = _files
                .Select(static file => (file.Location ?? "").Trim())
                .FirstOrDefault(static value => value.Length > 0);
            if (string.IsNullOrWhiteSpace(location))
            {
                var first = _files.FirstOrDefault();
                location = LocationDisplayFormatter.FormatLocation(
                    InputRoot,
                    sourcePaths.FirstOrDefault(),
                    DeviceId,
                    first?.Building);
            }

            var sourceFiles = sourcePaths.Count > 0
                ? string.Join("；", sourcePaths)
                : string.Join("；", sourceNames);
            var timeRange = BuildTimeRange(
                _details.Select(static detail => detail.Time ?? "").ToList());
            var firstAnomaly = _details
                .Select(detail => BuildDetailDateTime(detail, Date))
                .Where(static value => value.HasValue)
                .Min();
            var lastAnomaly = _details
                .Select(detail => BuildDetailDateTime(detail, Date))
                .Where(static value => value.HasValue)
                .Max();
            var dataQuality = isFault
                ? DataQualityAnomaly
                : metrics.Count == 0
                    || metrics.Any(static metric => metric.InvalidCount > 0 || metric.MissingCount > 0)
                    ? DataQualityIncomplete
                    : DataQualityNormal;
            var anomalyCount = _details.Count > 0
                ? _details.Count
                : _files.Sum(static file => Math.Max(file.AnomalyCount, 0));
            if (isFault && anomalyCount == 0)
            {
                anomalyCount = 1;
            }

            if (!isFault)
            {
                return new DailyReportRow(Device, Date, NormalConclusion, NormalSummary, "")
                {
                    DeviceId = DeviceId,
                    Location = location,
                    AnomalyCount = 0,
                    AnomalyTimeRange = "—",
                    DataQuality = dataQuality,
                    KeyMetrics = BuildKeyMetrics(metrics),
                    SourceFiles = sourceFiles,
                    FriendlyDevice = FriendlyDevice,
                    DeviceKey = DeviceKey,
                    Metrics = metrics,
                    SourceFilePaths = sourcePaths,
                    SourceFileNames = sourceNames,
                    FirstAnomalyAt = null,
                    LastAnomalyAt = null,
                };
            }

            var entries = MergeEntries();
            var severityRank = entries.Count == 0
                ? 2
                : entries.Max(static entry => entry.SeverityRankValue);
            var summary = entries.Count == 0
                ? FaultSummaryFallback
                : string.Join(
                    "；",
                    entries.Select(static entry =>
                        $"{SeverityLabel(entry.SeverityRankValue)}｜{entry.Type}（{entry.Point}）"));
            return new DailyReportRow(
                Device,
                Date,
                FaultConclusion,
                summary,
                SeverityLabel(severityRank))
            {
                DeviceId = DeviceId,
                Location = location,
                AnomalyCount = anomalyCount,
                AnomalyTimeRange = timeRange,
                DataQuality = dataQuality,
                KeyMetrics = BuildKeyMetrics(metrics),
                SourceFiles = sourceFiles,
                FriendlyDevice = FriendlyDevice,
                DeviceKey = DeviceKey,
                Metrics = metrics,
                SourceFilePaths = sourcePaths,
                SourceFileNames = sourceNames,
                FirstAnomalyAt = firstAnomaly,
                LastAnomalyAt = lastAnomaly,
            };
        }

        private List<ReportMetricSummary> AggregateMetrics()
        {
            var metrics = new List<ReportMetricSummary>();
            foreach (var group in _files
                         .SelectMany(static file => file.Metrics ?? [])
                         .GroupBy(static metric => metric.Name, StringComparer.Ordinal))
            {
                var sourceFiles = string.Join(
                    "；",
                    group
                        .Select(static metric => metric.SourceFile)
                        .Where(static file => !string.IsNullOrWhiteSpace(file))
                        .Distinct(StringComparer.Ordinal));
                var aggregate = ReportMetricCatalog.Aggregate(group, "");
                if (aggregate is not null)
                {
                    metrics.Add(aggregate with { SourceFile = sourceFiles });
                }
            }

            var order = ReportMetricCatalog.OrderedMetricNames(
                metrics.Select(static metric => metric.Name));
            return order
                .Select(name => metrics.First(metric => string.Equals(metric.Name, name, StringComparison.Ordinal)))
                .ToList();
        }

        private List<SummaryEntry> MergeEntries()
        {
            var merged = new Dictionary<(string Type, string Point), SummaryEntry>();
            foreach (var detail in _details)
            {
                var rank = SeverityRank(detail.Severity);
                if (rank == 0)
                {
                    rank = 2;
                }

                // With detail_output disabled the backend stores a compact
                // multi-issue label in one field ("电压过低; 电流过大"), so the
                // summary must split it before normalizing and deduplicating.
                foreach (var issueType in SplitIssueTypes(detail.IssueType).DefaultIfEmpty(""))
                {
                    var normalized = NormalizeIssue(issueType);
                    var key = (normalized.Type, normalized.Point);
                    if (!merged.TryGetValue(key, out var existing)
                        || rank > existing.SeverityRankValue)
                    {
                        merged[key] = normalized with { SeverityRankValue = rank };
                    }
                }
            }

            return merged.Values
                .OrderBy(static entry => entry.Category)
                .ThenBy(static entry => PhaseRank(entry.Point))
                .ThenBy(static entry => entry.Type, StringComparer.Ordinal)
                .ThenBy(static entry => entry.Point, StringComparer.Ordinal)
                .ToList();
        }

        private static int PhaseRank(string point) =>
            point.StartsWith("A相", StringComparison.Ordinal) ? 0
            : point.StartsWith("B相", StringComparison.Ordinal) ? 1
            : point.StartsWith("C相", StringComparison.Ordinal) ? 2
            : 3;
    }
}
