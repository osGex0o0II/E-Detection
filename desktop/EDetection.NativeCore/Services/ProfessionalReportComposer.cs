using System.Globalization;
using System.Text.RegularExpressions;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Composes every professional report sheet from the run result.  The composer
/// is pure: it consumes the rows, details and metrics already produced by the
/// backend and never reads a CSV again.
/// </summary>
public static partial class ProfessionalReportComposer
{
    public const string MethodName = "原生检测规则管线 v1";

    public static ProfessionalReport Compose(
        ReportRunContext context,
        IReadOnlyList<NativeReportFileRow> files,
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(details);

        var dailyRows = DailyReportComposer.Compose(
            files,
            details,
            context.InputRoot,
            cancellationToken);
        return Compose(context, files, details, dailyRows, cancellationToken);
    }

    public static ProfessionalReport Compose(
        ReportRunContext context,
        IReadOnlyList<NativeReportFileRow> files,
        IReadOnlyList<ReportDetailPreview> details,
        IReadOnlyList<DailyReportRow> dailyRows,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(details);
        ArgumentNullException.ThrowIfNull(dailyRows);

        var detailRows = details
            .Select(detail =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                return BuildDetailRow(context, detail);
            })
            .ToList();
        var deviceRows = BuildDeviceRows(
            context,
            dailyRows,
            details,
            cancellationToken);
        var runRows = BuildRunRows(dailyRows);
        var issueTypeCounts = BuildIssueTypeCounts(details);
        var deviceCount = dailyRows
            .Select(static row => string.IsNullOrWhiteSpace(row.DeviceKey) ? row.DeviceId : row.DeviceKey)
            .Distinct(StringComparer.Ordinal)
            .Count();
        var abnormalDeviceCount = dailyRows
            .Where(static row => string.Equals(row.Conclusion, DailyReportComposer.FaultConclusion, StringComparison.Ordinal))
            .Select(static row => string.IsNullOrWhiteSpace(row.DeviceKey) ? row.DeviceId : row.DeviceKey)
            .Distinct(StringComparer.Ordinal)
            .Count();
        var anomalyRecords = context.AnomalyRecords > 0
            ? context.AnomalyRecords
            : Math.Max(
                files.Sum(static file => Math.Max(file.AnomalyCount, 0)),
                details.Count);
        var normalFiles = context.NormalFiles > 0
            ? context.NormalFiles
            : files.Count(static file => string.Equals(file.Status, "normal", StringComparison.OrdinalIgnoreCase));
        var anomalyFiles = context.AnomalyFiles > 0
            ? context.AnomalyFiles
            : files.Count(static file => string.Equals(file.Status, "anomaly", StringComparison.OrdinalIgnoreCase));
        var processedFiles = context.ProcessedFiles > 0
            ? context.ProcessedFiles
            : normalFiles + anomalyFiles;
        var totalFiles = context.TotalFiles > 0
            ? Math.Max(context.TotalFiles, processedFiles + context.SkippedFiles)
            : processedFiles + context.SkippedFiles;
        var dateRange = BuildDateRange(dailyRows);
        var overallStatus = ResolveOverallStatus(dailyRows, details);
        var overallConclusion = BuildOverallConclusion(
            overallStatus,
            abnormalDeviceCount,
            anomalyRecords,
            details.Count,
            dailyRows.Count);
        var methodVersion = string.IsNullOrWhiteSpace(context.MethodVersion)
            ? BuildMethodVersion()
            : context.MethodVersion;
        var report = new ProfessionalReport
        {
            ReportNumber = context.ReportNumber,
            ReportFileName = Path.GetFileName(context.ReportPath),
            GeneratedAt = context.GeneratedAt.LocalDateTime,
            DurationSeconds = Math.Max(0, (context.GeneratedAt - context.StartedAt).TotalSeconds),
            InputRootDisplay = BuildInputRootDisplay(context.InputRoot),
            MethodVersion = methodVersion,
            ThresholdSummary = BuildThresholdSummary(context.Rules),
            RuleSwitches = BuildRuleSwitches(context.Rules),
            Disclaimers = BuildDisclaimers(),
            TotalFiles = totalFiles,
            ProcessedFiles = processedFiles,
            NormalFiles = normalFiles,
            AnomalyFiles = anomalyFiles,
            SkippedFiles = context.SkippedFiles,
            DeviceCount = deviceCount,
            DeviceDayCount = dailyRows.Count,
            AbnormalDeviceCount = abnormalDeviceCount,
            AnomalyRecords = anomalyRecords,
            DetailCount = details.Count,
            DateRange = dateRange,
            OverallConclusion = overallConclusion,
            OverallStatus = overallStatus,
            DailyRows = dailyRows,
            DetailRows = detailRows,
            DeviceRows = deviceRows,
            RunRows = runRows,
            IssueTypeCounts = issueTypeCounts,
        };
        return report with { SummaryEntries = BuildSummaryEntries(report) };
    }

    public static string BuildInputRootDisplay(string? inputRoot) =>
        $"{LocationDisplayFormatter.FormatRoot(inputRoot)}（已脱敏）";

    public static string BuildThresholdSummary(DetectionRuleOptions rules) =>
        $"电压 {rules.VoltageMinThreshold.ToString("0.###", CultureInfo.InvariantCulture)}"
        + $"–{rules.VoltageMaxThreshold.ToString("0.###", CultureInfo.InvariantCulture)} V；"
        + $"电流上限 {rules.CurrentMaxThreshold.ToString("0.###", CultureInfo.InvariantCulture)} A；"
        + $"电压不平衡 > {rules.VoltageImbalanceThreshold.ToString("0.##%", CultureInfo.InvariantCulture)}；"
        + $"有功功率下限 {rules.ActivePowerMinThreshold.ToString("0.###", CultureInfo.InvariantCulture)}（源单位）；"
        + $"功率因数下限 {rules.PowerFactorMinThreshold.ToString("0.###", CultureInfo.InvariantCulture)}；"
        + $"温度 {rules.TemperatureMinThreshold.ToString("0.###", CultureInfo.InvariantCulture)}"
        + $"–{rules.TemperatureMaxThreshold.ToString("0.###", CultureInfo.InvariantCulture)} °C；"
        + $"冻结 {rules.FreezeCountThreshold} 点 / σ≤{rules.FreezeStdThreshold.ToString("0.###", CultureInfo.InvariantCulture)}";

    public static string BuildRuleSwitches(DetectionRuleOptions rules) =>
        $"电流过载：{OnOff(rules.CurrentOverloadEnabled)}；"
        + $"电流不平衡：{OnOff(rules.CurrentUnbalanceEnabled)}；"
        + $"功率因数：{OnOff(rules.PowerFactorEnabled)}；"
        + $"详细输出：{OnOff(rules.DetailOutputEnabled)}";

    private static AnomalyDetailReportRow BuildDetailRow(
        ReportRunContext context,
        ReportDetailPreview detail)
    {
        var deviceId = DailyReportComposer.BuildDeviceId(detail.Transformer, detail.RelativePath);
        var evidence = ReportMetricCatalog.BuildEvidence(detail, context.Rules);
        return new AnomalyDetailReportRow(
            SeverityLabel(detail.Severity),
            detail.LocationText,
            detail.TimeText,
            detail.IssueText,
            detail.ValueText,
            detail.RecommendedAction ?? "",
            deviceId,
            LocationDisplayFormatter.FormatLocation(
                context.InputRoot,
                detail.RelativePath,
                deviceId,
                detail.Building),
            detail.IssueType?.Trim() ?? "",
            detail.IssueDetail?.Trim() ?? "",
            evidence.ActualValue,
            evidence.LowerBound,
            evidence.UpperBound,
            evidence.Unit,
            evidence.Basis,
            (detail.RelativePath ?? detail.SourceFile ?? "").Trim(),
            detail.SourceLine > 0
                ? detail.SourceLine.ToString(CultureInfo.InvariantCulture)
                : "—");
    }

    private static List<DeviceSummaryReportRow> BuildDeviceRows(
        ReportRunContext context,
        IReadOnlyList<DailyReportRow> dailyRows,
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        var pathToKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var sourceToKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var dayKeyToDeviceKey = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in dailyRows)
        {
            foreach (var path in row.SourceFilePaths)
            {
                pathToKey[NormalizePath(path)] = row.DeviceKey;
            }

            foreach (var name in row.SourceFileNames)
            {
                sourceToKey[name] = row.DeviceKey;
            }

            dayKeyToDeviceKey[BuildDetailLookupKey(row.DeviceId, row.Date)] = row.DeviceKey;
        }

        var deviceIds = dailyRows
            .Select(static row => row.DeviceId)
            .Distinct(StringComparer.Ordinal)
            .Count();
        var detailsByDeviceKey = new Dictionary<string, List<ReportDetailPreview>>(StringComparer.Ordinal);
        foreach (var detail in details)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var deviceKey = ResolveDeviceKey(
                detail,
                pathToKey,
                sourceToKey,
                dayKeyToDeviceKey,
                dailyRows,
                deviceIds);
            if (deviceKey is null)
            {
                continue;
            }

            if (!detailsByDeviceKey.TryGetValue(deviceKey, out var list))
            {
                list = [];
                detailsByDeviceKey.Add(deviceKey, list);
            }

            list.Add(detail);
        }

        var rows = new List<DeviceSummaryReportRow>();
        foreach (var group in dailyRows.GroupBy(static row => row.DeviceKey, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var groupRows = group.ToList();
            var deviceDetails = detailsByDeviceKey.GetValueOrDefault(group.Key) ?? [];
            var abnormalDays = groupRows.Count(static row =>
                string.Equals(row.Conclusion, DailyReportComposer.FaultConclusion, StringComparison.Ordinal));
            var normalDays = groupRows.Count - abnormalDays;
            var highest = ResolveHighestSeverity(groupRows, deviceDetails);
            var status = BuildStatus(highest, abnormalDays > 0);
            var anomalyRecords = deviceDetails.Count > 0
                ? deviceDetails.Count
                : groupRows.Sum(static row => row.AnomalyCount);
            var issueTypes = BuildMainIssueTypes(deviceDetails);
            var firstLast = BuildFirstLastAnomaly(groupRows, deviceDetails);
            var priorities = BuildPriorityCounts(groupRows, deviceDetails);
            var sources = groupRows
                .SelectMany(static row => row.SourceFilePaths.DefaultIfEmpty(row.SourceFiles))
                .Where(static source => !string.IsNullOrWhiteSpace(source))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var recommendation = deviceDetails
                .Select(static detail => (detail.RecommendedAction ?? "").Trim())
                .FirstOrDefault(static action => action.Length > 0)
                ?? DefaultRecommendation(highest.Label, abnormalDays > 0);
            rows.Add(new DeviceSummaryReportRow(
                groupRows[0].Location,
                groupRows[0].DeviceId,
                groupRows[0].FriendlyDevice,
                status.Text,
                status.Kind,
                groupRows.Count,
                $"{abnormalDays}/{normalDays}",
                anomalyRecords,
                issueTypes,
                highest.Label,
                highest.Symbol,
                firstLast,
                priorities,
                string.Join("；", sources),
                recommendation));
        }

        return rows
            .OrderByDescending(static row => StatusRank(row.StatusKind))
            .ThenByDescending(static row => row.AnomalyRecords)
            .ThenBy(static row => row.DeviceId, StringComparer.Ordinal)
            .ToList();
    }

    private static List<RunDataReportRow> BuildRunRows(IReadOnlyList<DailyReportRow> dailyRows)
    {
        var rows = new List<RunDataReportRow>();
        foreach (var daily in dailyRows)
        {
            foreach (var metric in daily.Metrics)
            {
                rows.Add(new RunDataReportRow(
                    daily.Device,
                    daily.Date,
                    daily.Date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                        ?? DailyReportComposer.UnknownDate,
                    metric.Name,
                    metric.Unit,
                    metric.Minimum,
                    metric.Average,
                    metric.Maximum,
                    metric.SampleCount,
                    metric.InvalidCount,
                    metric.MissingCount,
                    metric.LowerThreshold,
                    metric.UpperThreshold,
                    metric.OutOfRangeCount,
                    metric.Verdict,
                    metric.SourceFile));
            }
        }

        return rows;
    }

    private static List<ReportIssueType> BuildIssueTypeCounts(
        IReadOnlyList<ReportDetailPreview> details)
    {
        var order = new List<string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var detail in details)
        {
            foreach (var issueType in SplitIssueTypes(detail.IssueType))
            {
                var label = CleanIssueLabel(issueType);
                if (label.Length == 0)
                {
                    continue;
                }

                if (!counts.ContainsKey(label))
                {
                    counts[label] = 0;
                    order.Add(label);
                }

                counts[label]++;
            }
        }

        return order
            .Select(name => new ReportIssueType { Name = name, Count = counts[name] })
            .OrderByDescending(static issue => issue.Count)
            .ThenBy(static issue => issue.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static List<ReportSummaryEntry> BuildSummaryEntries(ProfessionalReport report) =>
    [
        new("电气异常检测报告", "E-Detection 专业检测报告", ReportSummaryRowKind.Title),
        new("一、报告信息", "", ReportSummaryRowKind.Section),
        new("报告编号", report.ReportNumber, ReportSummaryRowKind.Field),
        new("报告文件名", report.ReportFileName, ReportSummaryRowKind.Field),
        new("生成时间", report.GeneratedAt.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("检测耗时", $"{report.DurationSeconds:0.0} 秒", ReportSummaryRowKind.Field),
        new("输入根目录", report.InputRootDisplay, ReportSummaryRowKind.Field),
        new("二、检测范围与结果", "", ReportSummaryRowKind.Section),
        new("扫描文件数", report.TotalFiles.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("有效处理文件数", report.ProcessedFiles.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("正常文件数", report.NormalFiles.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("异常文件数", report.AnomalyFiles.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("跳过文件数", report.SkippedFiles.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("设备总数", report.DeviceCount.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("设备日数", report.DeviceDayCount.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("异常设备数", report.AbnormalDeviceCount.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("异常记录数", report.AnomalyRecords.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("异常明细条数", report.DetailCount.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
        new("日期范围", report.DateRange, ReportSummaryRowKind.Field),
        new("总体结论", report.OverallConclusion, ReportSummaryRowKind.Field),
        new("三、方法与依据", "", ReportSummaryRowKind.Section),
        new("方法 / 规则版本", report.MethodVersion, ReportSummaryRowKind.Field),
        new("阈值摘要", report.ThresholdSummary, ReportSummaryRowKind.Field),
        new("规则开关", report.RuleSwitches, ReportSummaryRowKind.Field),
        new("声明与限制", report.Disclaimers, ReportSummaryRowKind.Note),
        new("四、签署", "", ReportSummaryRowKind.Section),
        new("编制", "", ReportSummaryRowKind.Field),
        new("审核", "", ReportSummaryRowKind.Field),
        new("批准", "", ReportSummaryRowKind.Field),
        new("— 报告结束 —", $"报告编号 {report.ReportNumber}；本工作簿共 6 个工作表。", ReportSummaryRowKind.End),
    ];

    private static string BuildDateRange(IReadOnlyList<DailyReportRow> rows)
    {
        var dates = rows
            .Where(static row => row.Date.HasValue)
            .Select(static row => row.Date!.Value.Date)
            .Distinct()
            .Order()
            .ToList();
        var hasUnknown = rows.Any(static row => !row.Date.HasValue);
        if (dates.Count == 0)
        {
            return hasUnknown ? DailyReportComposer.UnknownDate : "—";
        }

        var range = dates.Count == 1
            ? dates[0].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : $"{dates[0]:yyyy-MM-dd} 至 {dates[^1]:yyyy-MM-dd}";
        return hasUnknown ? $"{range}（另有日期未知）" : range;
    }

    private static ReportStatusKind ResolveOverallStatus(
        IReadOnlyList<DailyReportRow> rows,
        IReadOnlyList<ReportDetailPreview> details)
    {
        var severities = details
            .Select(static detail => detail.Severity)
            .Concat(rows.Select(static row => row.Severity))
            .ToList();
        if (severities.Contains("高", StringComparer.Ordinal))
        {
            return ReportStatusKind.High;
        }

        if (severities.Contains("中", StringComparer.Ordinal))
        {
            return ReportStatusKind.Medium;
        }

        if (severities.Contains("低", StringComparer.Ordinal))
        {
            return ReportStatusKind.Low;
        }

        return rows.Any(static row =>
            string.Equals(row.Conclusion, DailyReportComposer.FaultConclusion, StringComparison.Ordinal))
            ? ReportStatusKind.Medium
            : ReportStatusKind.Normal;
    }

    private static string BuildOverallConclusion(
        ReportStatusKind status,
        int abnormalDeviceCount,
        int anomalyRecords,
        int detailCount,
        int deviceDayCount) =>
        status switch
        {
            ReportStatusKind.Normal =>
                $"✓ 未发现异常：{deviceDayCount} 个设备日均判定正常。",
            ReportStatusKind.Low =>
                $"○ 存在低等级异常：异常设备 {abnormalDeviceCount} 台，异常记录 {anomalyRecords} 条，异常明细 {detailCount} 条。",
            ReportStatusKind.Medium =>
                $"◆ 存在异常：异常设备 {abnormalDeviceCount} 台，异常记录 {anomalyRecords} 条，异常明细 {detailCount} 条。",
            _ =>
                $"▲ 存在高风险异常：异常设备 {abnormalDeviceCount} 台，异常记录 {anomalyRecords} 条，异常明细 {detailCount} 条。",
        };

    private static string BuildMethodVersion()
    {
        var version = typeof(ProfessionalReportComposer).Assembly
            .GetName()
            .Version?
            .ToString(3);
        return string.IsNullOrWhiteSpace(version)
            ? MethodName
            : $"{MethodName}；应用版本 {version}";
    }

    private static string BuildDisclaimers() =>
        "1. 本报告由 E-Detection 根据所选目录中的 CSV 文件自动生成，结论受源数据完整性、采样质量与配置阈值影响。\n"
        + "2. “数据不完整”表示存在缺失或无法解析的测点，不代表设备正常；应结合现场复核。\n"
        + "3. 异常明细中的阈值、单位仅在可映射时填写；无法映射时以“—”或“源单位”标识，不推测源数据未提供的工程单位。\n"
        + "4. 本报告用于运维复核参考，不替代现场试验、保护定值校验或法定检测。";

    private static string? ResolveDeviceKey(
        ReportDetailPreview detail,
        IReadOnlyDictionary<string, string> pathToKey,
        IReadOnlyDictionary<string, string> sourceToKey,
        IReadOnlyDictionary<string, string> dayKeyToDeviceKey,
        IReadOnlyList<DailyReportRow> dailyRows,
        int distinctDeviceIds)
    {
        var path = NormalizePath(detail.RelativePath);
        if (path.Length > 0 && pathToKey.TryGetValue(path, out var key))
        {
            return key;
        }

        var source = (detail.SourceFile ?? "").Trim();
        if (source.Length > 0 && sourceToKey.TryGetValue(source, out key))
        {
            return key;
        }

        var deviceId = DailyReportComposer.BuildDeviceId(detail.Transformer, detail.RelativePath);
        var date = DailyReportComposer.ParseReportDate(detail.Date);
        if (dayKeyToDeviceKey.TryGetValue(BuildDetailLookupKey(deviceId, date), out key))
        {
            return key;
        }

        if (distinctDeviceIds > 0)
        {
            var matches = dailyRows
                .Where(row => string.Equals(row.DeviceId, deviceId, StringComparison.Ordinal))
                .Select(static row => row.DeviceKey)
                .Distinct(StringComparer.Ordinal)
                .ToList();
            if (matches.Count == 1)
            {
                return matches[0];
            }
        }

        return null;
    }

    private static string BuildDetailLookupKey(string? deviceId, DateTime? date) =>
        $"{deviceId ?? ""}\u001f{date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? DailyReportComposer.UnknownDate}";

    private static string NormalizePath(string? path) =>
        (path ?? "").Trim().Replace('\\', '/');

    private static string BuildMainIssueTypes(IReadOnlyList<ReportDetailPreview> details)
    {
        var labels = new List<string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var detail in details)
        {
            foreach (var issueType in SplitIssueTypes(detail.IssueType))
            {
                var label = CleanIssueLabel(issueType);
                if (label.Length == 0)
                {
                    continue;
                }

                if (!counts.ContainsKey(label))
                {
                    counts[label] = 0;
                    labels.Add(label);
                }

                counts[label]++;
            }
        }

        var top = labels
            .OrderByDescending(label => counts[label])
            .ThenBy(static label => label, StringComparer.Ordinal)
            .Take(3)
            .Select(label => $"{label}({counts[label]})")
            .ToList();
        return top.Count > 0 ? string.Join("；", top) : "—";
    }

    private static (string Label, string Symbol) ResolveHighestSeverity(
        IReadOnlyList<DailyReportRow> rows,
        IReadOnlyList<ReportDetailPreview> details)
    {
        var severities = details
            .Select(static detail => detail.Severity)
            .Concat(rows.Select(static row => row.Severity))
            .ToList();
        if (severities.Contains("高", StringComparer.Ordinal))
        {
            return ("高", "▲");
        }

        if (severities.Contains("中", StringComparer.Ordinal))
        {
            return ("中", "◆");
        }

        if (severities.Contains("低", StringComparer.Ordinal))
        {
            return ("低", "○");
        }

        return ("—", "");
    }

    private static (string Text, ReportStatusKind Kind) BuildStatus(
        (string Label, string Symbol) highest,
        bool hasAnomaly) =>
        !hasAnomaly
            ? ("✓ 正常", ReportStatusKind.Normal)
            : highest.Label switch
            {
                "高" => ("▲ 异常·高", ReportStatusKind.High),
                "中" => ("◆ 异常·中", ReportStatusKind.Medium),
                "低" => ("○ 异常·低", ReportStatusKind.Low),
                _ => ("◆ 异常·中", ReportStatusKind.Medium),
            };

    private static string BuildFirstLastAnomaly(
        IReadOnlyList<DailyReportRow> rows,
        IReadOnlyList<ReportDetailPreview> details)
    {
        var first = details
            .Select(detail => BuildDetailDateTime(detail, rows[0].Date))
            .Where(static value => value.HasValue)
            .Min();
        var last = details
            .Select(detail => BuildDetailDateTime(detail, rows[0].Date))
            .Where(static value => value.HasValue)
            .Max();
        if (!first.HasValue && !last.HasValue)
        {
            var abnormalDates = rows
                .Where(static row => string.Equals(row.Conclusion, DailyReportComposer.FaultConclusion, StringComparison.Ordinal))
                .Select(static row => row.Date)
                .Where(static date => date.HasValue)
                .Select(static date => date!.Value)
                .Order()
                .ToList();
            if (abnormalDates.Count == 0)
            {
                return "—";
            }

            return abnormalDates.Count == 1
                ? abnormalDates[0].ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
                : $"{abnormalDates[0]:yyyy-MM-dd} 至 {abnormalDates[^1]:yyyy-MM-dd}";
        }

        var firstText = first?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "—";
        var lastText = last?.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) ?? "—";
        return string.Equals(firstText, lastText, StringComparison.Ordinal)
            ? firstText
            : $"{firstText} 至 {lastText}";
    }

    private static DateTime? BuildDetailDateTime(ReportDetailPreview detail, DateTime? fallbackDate)
    {
        var date = DailyReportComposer.ParseReportDate(detail.Date) ?? fallbackDate;
        if (!date.HasValue)
        {
            return null;
        }

        var time = ReportMetricCatalog.NormalizeTime(detail.Time);
        return DateTime.TryParseExact(
            time,
            "HH:mm",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var parsed)
            ? date.Value.Add(parsed.TimeOfDay)
            : date.Value;
    }

    private static string BuildPriorityCounts(
        IReadOnlyList<DailyReportRow> rows,
        IReadOnlyList<ReportDetailPreview> details)
    {
        var high = details.Count(static detail => string.Equals(detail.Severity, "高", StringComparison.Ordinal));
        var medium = details.Count(static detail => string.Equals(detail.Severity, "中", StringComparison.Ordinal));
        var low = details.Count(static detail => string.Equals(detail.Severity, "低", StringComparison.Ordinal));
        if (details.Count == 0)
        {
            high = rows.Count(static row => string.Equals(row.Severity, "高", StringComparison.Ordinal));
            medium = rows.Count(static row => string.Equals(row.Severity, "中", StringComparison.Ordinal));
            low = rows.Count(static row => string.Equals(row.Severity, "低", StringComparison.Ordinal));
        }

        return $"P1 {high} · P2 {medium} · P3 {low}";
    }

    private static string DefaultRecommendation(string severity, bool hasAnomaly) =>
        !hasAnomaly
            ? "保持运行，按周期巡检。"
            : severity switch
            {
                "高" => "优先安排现场复核，核查通信、接线与采样回路。",
                "中" => "安排复核相关测点与运行方式，关注趋势变化。",
                _ => "结合下次巡检复核数据刷新与采集链路。",
            };

    private static string SeverityLabel(string? severity) =>
        severity?.Trim() switch
        {
            "高" or "中" or "低" => severity.Trim(),
            _ => "—",
        };

    private static string CleanIssueLabel(string issueType)
    {
        var clean = Regex.Replace(issueType, @"\([^)]*\)", "").Trim();
        var colon = clean.IndexOf(':');
        return colon >= 0 ? clean[..colon].Trim() : clean;
    }

    private static IEnumerable<string> SplitIssueTypes(string? issueType) =>
        (issueType ?? "")
            .Split([';', '；', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string OnOff(bool value) => value ? "开" : "关";

    private static int StatusRank(ReportStatusKind kind) =>
        kind switch
        {
            ReportStatusKind.High => 4,
            ReportStatusKind.Medium => 3,
            ReportStatusKind.Low => 2,
            ReportStatusKind.Incomplete => 1,
            _ => 0,
        };
}
