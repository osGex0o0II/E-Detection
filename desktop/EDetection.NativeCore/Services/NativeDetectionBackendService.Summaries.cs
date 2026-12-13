using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private const string UnknownDate = "日期未知";
    private const string RootLocation = "根目录";

    private static ReportDetailPreview BuildDetailPreview(
        string fileName,
        string relativePath,
        NativeLocation location,
        string issueType,
        string issueDetail,
        string severity,
        string issueValue,
        string? time = null,
        IReadOnlyDictionary<string, double>? reportValues = null,
        string? date = null) =>
        new()
        {
            Building = location.Building,
            Transformer = location.Transformer,
            RelativePath = relativePath,
            SourceFile = fileName,
            Date = date ?? ExtractDateFromFileName(fileName),
            Time = time,
            Severity = severity,
            IssueType = issueType,
            IssueDetail = issueDetail,
            IssueValue = issueValue,
            RecommendedAction = RecommendedActionForIssueType(issueType),
            ReportValues = reportValues is null
                ? []
                : reportValues.ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal),
        };

    private static string SeverityForIssueType(string issueType)
    {
        if (issueType.Contains("设备离线", StringComparison.Ordinal)
            || issueType.Contains("PT接线异常", StringComparison.Ordinal)
            || issueType.Contains("CT", StringComparison.Ordinal)
            || issueType.Contains("CT极性异常", StringComparison.Ordinal))
        {
            return "高";
        }

        return IsFreezeOnlyType(issueType) ? "低" : "中";
    }

    private static string RecommendedActionForIssueType(string issueType)
    {
        if (issueType.Contains("PT接线异常", StringComparison.Ordinal))
        {
            return "优先检查 PT 二次接线、端子松动和采样通道配置。";
        }

        if (issueType.Contains("CT极性异常", StringComparison.Ordinal))
        {
            return "检查 CT 二次侧极性、功率方向和接线相序。";
        }

        if (issueType.Contains("设备离线", StringComparison.Ordinal))
        {
            return "核查设备通信、电源状态和采集网关在线状态。";
        }

        if (issueType.Contains("电压", StringComparison.Ordinal))
        {
            return "复核电压采样、负载状态和对应回路运行方式。";
        }

        if (issueType.Contains("电流", StringComparison.Ordinal))
        {
            return "检查负载分配、三相平衡和额定容量匹配情况。";
        }

        if (issueType.Contains("功率因数", StringComparison.Ordinal))
        {
            return "检查无功补偿、负载性质和功率因数采样配置。";
        }

        if (issueType.Contains("温度", StringComparison.Ordinal))
        {
            return "检查柜内散热、负载水平和温度传感器安装状态。";
        }

        if (issueType.Contains("数据冻结", StringComparison.Ordinal)
            || issueType.Contains("数据恒定", StringComparison.Ordinal))
        {
            return "优先排查采集链路、网关缓存和测点刷新周期。";
        }

        if (issueType.Contains("传感器", StringComparison.Ordinal))
        {
            return "核查传感器配置、接线和量程映射。";
        }

        return "结合现场运行方式复核该时段数据。";
    }

    private static string BuildSensorStatusReason(
        bool isOffline,
        IReadOnlyList<NativeSensorFault> sensorFaults,
        IReadOnlyList<string> sensorMissing)
    {
        var reasons = new List<string>();
        if (isOffline)
        {
            reasons.Add("关键电气参数离线值超过50%");
        }

        if (sensorFaults.Count > 0)
        {
            reasons.Add($"传感器故障: {string.Join("；", sensorFaults.Select(static fault => $"{fault.Name}({fault.Count})"))}");
        }

        if (sensorMissing.Count > 0)
        {
            reasons.Add($"传感器未配置: {string.Join("；", sensorMissing)}");
        }

        return string.Join("；", reasons);
    }

    private static string BuildSensorFaultSummaryType(NativeSensorFault fault) =>
        $"传感器故障({fault.Name})";

    private static string BuildSensorFaultIssueType(NativeSensorFault fault) =>
        $"传感器故障({fault.Name}:2867.2°C,共{fault.Count}点)";

    private static string ExtractDateFromFileName(string fileName) =>
        TryExtractLastDate(fileName) ?? UnknownDate;

    // The report prefers the last valid date in the file name, then the date
    // carried by the input root directory, and only then "日期未知".
    // A file may contain several date-like fragments; the last one wins.
    private static string ExtractReportDate(string fileName, string inputRoot) =>
        TryExtractLastDate(fileName)
        ?? TryExtractLastDate(inputRoot)
        ?? UnknownDate;

    private static string? TryExtractLastDate(string text)
    {
        var matches = DatePattern().Matches(text);
        for (var index = matches.Count - 1; index >= 0; index--)
        {
            var candidate = matches[index].Value;
            foreach (var format in DateFormats)
            {
                if (DateTime.TryParseExact(
                        candidate,
                        format,
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out var parsed))
                {
                    return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
            }
        }

        return null;
    }

    private static readonly string[] DateFormats = ["yyyyMMdd", "yyyy-MM-dd", "yyyy_MM_dd"];

    private static NativeLocation ExtractLocation(string path, string inputRoot)
    {
        var relativePath = Path.GetRelativePath(inputRoot, path);
        var parts = relativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        var building = parts.Length > 1 ? parts[0] : "根目录";
        var fileStem = Path.GetFileNameWithoutExtension(path);
        var match = TransformerRegex().Match(Path.GetFileName(path));
        var transformer = match.Success ? match.Value : fileStem;
        return new NativeLocation(building, transformer);
    }

    [GeneratedRegex("(\\d+TM[a-zA-Z]*\\d*|充电桩)", RegexOptions.CultureInvariant)]
    private static partial Regex TransformerRegex();

    [GeneratedRegex("(?<!\\d)(\\d{4}[_\\-]?\\d{2}[_\\-]?\\d{2}|\\d{8})(?!\\d)", RegexOptions.CultureInvariant)]
    private static partial Regex DatePattern();

    private static IReadOnlyList<ReportDeviceSummary> BuildDeviceSummaries(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken) =>
        BuildDeviceGroups(details, cancellationToken)
            .Select(static group => group.Summary)
            .ToList();

    // One device identity is the business location plus the raw device id.
    // The workbench device list and the report's 设备汇总 both read this
    // grouping, so the device count, the summary rows and the first/last
    // anomaly times can never drift apart.
    private static IReadOnlyList<NativeDeviceGroup> BuildDeviceGroups(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        return details
            .GroupBy(
                static detail => new
                {
                    BusinessLocation = DetailBusinessLocation(detail),
                    Transformer = string.IsNullOrWhiteSpace(detail.Transformer) ? "未知" : detail.Transformer,
                })
            .Select(group =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var severities = group.Select(static detail => detail.Severity ?? "").ToList();
                var issueTypes = group
                    .SelectMany(static detail => SplitIssueTypes(detail.IssueType))
                    .GroupBy(static issueType => issueType, StringComparer.Ordinal)
                    .Select(static issueGroup => new { Name = issueGroup.Key, Count = issueGroup.Count() })
                    .OrderByDescending(static issue => issue.Count)
                    .Take(5)
                    .Select(static issue => $"{issue.Name}({issue.Count})")
                    .ToList();
                var highestSeverity = severities.Contains("高", StringComparer.Ordinal)
                    ? "高"
                    : severities.Contains("中", StringComparer.Ordinal)
                        ? "中"
                        : "低";
                var groupDetails = group.ToList();
                return new NativeDeviceGroup(
                    new ReportDeviceSummary
                    {
                        Building = group.Key.BusinessLocation,
                        DevicePath = DetailDevicePath(groupDetails[0]),
                        BusinessLocation = group.Key.BusinessLocation,
                        Transformer = group.Key.Transformer,
                        AnomalyRecords = groupDetails.Count,
                        MainIssueTypes = string.Join("；", issueTypes),
                        HighestSeverity = highestSeverity,
                        Priority = PriorityForSeverity(highestSeverity),
                    },
                    groupDetails);
            })
            .OrderBy(static group => PriorityRank(group.Summary.Priority))
            .ThenByDescending(static group => group.Summary.AnomalyRecords)
            .ThenBy(static group => group.Summary.Building, StringComparer.Ordinal)
            .ThenBy(static group => group.Summary.Transformer, StringComparer.Ordinal)
            .ToList();
    }

    private static string DetailBusinessLocation(ReportDetailPreview detail)
    {
        var location = LocationDisplayFormatter.FormatBusinessLocation(
            detail.SourceFile,
            detail.RelativePath,
            detail.Building,
            detail.Transformer);
        return string.IsNullOrWhiteSpace(location) ? RootLocation : location;
    }

    private static string DetailDevicePath(ReportDetailPreview detail)
    {
        var path = LocationDisplayFormatter.FormatRelativeDirectory(
            detail.RelativePath,
            detail.Building);
        return string.IsNullOrWhiteSpace(path) ? RootLocation : path;
    }

    private static string FirstDetailTime(IReadOnlyList<ReportDetailPreview> details) =>
        ChronologicalDetailTime(details, earliest: true);

    private static string LastDetailTime(IReadOnlyList<ReportDetailPreview> details) =>
        ChronologicalDetailTime(details, earliest: false);

    private static string ChronologicalDetailTime(
        IReadOnlyList<ReportDetailPreview> details,
        bool earliest)
    {
        var parsed = new List<(ReportDetailPreview Detail, DateTime Timestamp, int Index)>();
        for (var index = 0; index < details.Count; index++)
        {
            if (TryParseDetailTimestamp(details[index], out var timestamp))
            {
                parsed.Add((details[index], timestamp, index));
            }
        }

        if (parsed.Count == 0)
        {
            // "日期未知" (or an unreadable clock) is not a timestamp.  The
            // report leaves the cell empty instead of inventing a date or
            // presenting a bare hour as a full first/last anomaly time.
            return "";
        }

        var selected = earliest
            ? parsed.MinBy(static item => (item.Timestamp, item.Index))
            : parsed.MaxBy(static item => (item.Timestamp, -item.Index));
        return selected.Detail.TimeText;
    }

    private static bool TryParseDetailTimestamp(
        ReportDetailPreview detail,
        out DateTime timestamp)
    {
        timestamp = default;
        if (!DateTime.TryParseExact(
                detail.Date?.Trim(),
                ["yyyy-MM-dd", "yyyyMMdd", "yyyy_MM_dd"],
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var date)
            || !TimeDisplayFormatter.TryParse(detail.Time, out var time))
        {
            return false;
        }

        timestamp = date.Date + time;
        return true;
    }

    private static List<ReportIssueType> BuildTopIssueTypes(IReadOnlyList<ReportDetailPreview> details)
    {
        return BuildIssueTypeStatistics(details)
            .Take(8)
            .ToList();
    }

    private static List<ReportIssueType> BuildIssueTypeStatistics(IReadOnlyList<ReportDetailPreview> details)
    {
        var order = new List<string>();
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var issueType in details.SelectMany(static detail => SplitIssueTypes(detail.IssueType)))
        {
            if (!counts.ContainsKey(issueType))
            {
                counts[issueType] = 0;
                order.Add(issueType);
            }

            counts[issueType]++;
        }

        return order
            .Select(name => new ReportIssueType { Name = name, Count = counts[name] })
            .OrderByDescending(static issue => issue.Count)
            .ToList();
    }

    private static IEnumerable<string> SplitIssueTypes(string? issueTypes) =>
        (issueTypes ?? "")
            .Split([';', '；', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    private static string PriorityForSeverity(string severity) =>
        severity switch
        {
            "高" => "P1",
            "中" => "P2",
            _ => "P3",
        };

    private static int PriorityRank(string priority) =>
        priority switch
        {
            "P1" => 0,
            "P2" => 1,
            "P3" => 2,
            _ => 3,
        };

    private static int SeverityRank(string? severity) =>
        severity switch
        {
            "高" => 0,
            "中" => 1,
            "低" => 2,
            _ => 3,
        };

    private sealed record NativeDeviceGroup(
        ReportDeviceSummary Summary,
        IReadOnlyList<ReportDetailPreview> Details);
}
