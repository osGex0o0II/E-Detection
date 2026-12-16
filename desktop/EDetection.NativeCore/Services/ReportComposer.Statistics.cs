using System.Globalization;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

internal static partial class ReportComposer
{
    private const string RootLocation = "根目录";

    internal sealed record Statistics(
        IReadOnlyList<NativeDeviceGroup> Devices, IReadOnlyList<ReportIssueType> Issues);

    internal static Statistics Summarize(IReadOnlyList<ReportDetailPreview> details, CancellationToken token) =>
        new(BuildDeviceGroups(details, token), BuildIssueTypeStatistics(details));

    // One device identity is the stable DeviceIdentity key, not the display
    // text.  The workbench device list and the report's 设备汇总 both read this
    // grouping, so the device count, the summary rows and the first/last
    // anomaly times can never drift apart.
    private static IReadOnlyList<NativeDeviceGroup> BuildDeviceGroups(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        return details
            .GroupBy(static detail => DeviceIdentity.Resolve(
                detail.SourceFile,
                detail.RelativePath,
                detail.Building,
                detail.Transformer))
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
                var representative = groupDetails[0];
                var businessLocation = DetailBusinessLocation(representative);
                return new NativeDeviceGroup(
                    new ReportDeviceSummary
                    {
                        Building = businessLocation,
                        DevicePath = DetailDevicePath(representative),
                        BusinessLocation = businessLocation,
                        Transformer = string.IsNullOrWhiteSpace(representative.Transformer)
                            ? "未知"
                            : representative.Transformer,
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
        // Normalize the selected instant instead of echoing the source date
        // spelling.  "2026/7/12" and "2026-07-12" describe the same day, and a
        // report cell should not mix separators.
        return selected.Timestamp.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
    }

    private static bool TryParseDetailTimestamp(
        ReportDetailPreview detail,
        out DateTime timestamp)
    {
        timestamp = default;
        if (!ReportDateText.TryParse(detail.Date, out var date)
            || !TimeDisplayFormatter.TryParse(detail.Time, out var time))
        {
            return false;
        }

        timestamp = date.Date + time;
        return true;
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

    internal static IEnumerable<string> SplitIssueTypes(string? issueTypes) =>
        (issueTypes ?? "")
            .Split([';', '；', '|'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Where(static issueType => !IsAggregateIssueToken(issueType));

    internal static bool IsAggregateIssueToken(string? issueType)
    {
        var token = (issueType ?? "").Trim();
        if (token.Length < 3 || token[0] != '+' || !token.EndsWith("类", StringComparison.Ordinal))
        {
            return false;
        }

        return token.AsSpan(1, token.Length - 2).Trim().ToString().All(char.IsAsciiDigit);
    }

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

    internal static int SeverityRank(string? severity) =>
        severity switch
        {
            "高" => 0,
            "中" => 1,
            "低" => 2,
            _ => 3,
        };

    internal sealed record NativeDeviceGroup(
        ReportDeviceSummary Summary,
        IReadOnlyList<ReportDetailPreview> Details);
}
