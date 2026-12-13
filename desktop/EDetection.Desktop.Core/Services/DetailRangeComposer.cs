using System.Globalization;
using System.Text.RegularExpressions;
using EDetection.Desktop.Models;
using EDetection.NativeCore.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Groups raw detail rows for the workbench list.  Rows are merged only when
/// they describe the same device, the same issue family/phase and the same
/// calendar day, and the next row starts less than two hours after the current
/// interval ends.  Rows without a parsable date or time are never merged.
/// </summary>
public sealed partial class DetailRangeComposer
{
    public const int SourceFileDisplayLimit = 3;
    private static readonly TimeSpan MergeGap = TimeSpan.FromHours(2);
    private const string UnknownTimeText = "时间未知";

    public IReadOnlyList<DetailRangeGroup> Compose(
        IEnumerable<ReportDetailPreview> details,
        string? inputDirectory = null)
    {
        ArgumentNullException.ThrowIfNull(details);

        var rows = details
            .Select(static (detail, index) => new Row(detail, index, TryParseStart(detail)))
            .ToList();

        var buckets = new Dictionary<GroupKey, List<Row>>();
        var ungrouped = new List<Row>();
        foreach (var row in rows)
        {
            if (row.Start is null)
            {
                ungrouped.Add(row);
                continue;
            }

            var key = new GroupKey(
                ResolveDeviceKey(row.Detail),
                ResolveIssueKey(row.Detail),
                row.Start.Value.Date);
            if (!buckets.TryGetValue(key, out var bucket))
            {
                bucket = [];
                buckets.Add(key, bucket);
            }

            bucket.Add(row);
        }

        var groups = new List<DetailRangeGroup>();
        foreach (var bucket in buckets.Values)
        {
            bucket.Sort(static (left, right) =>
            {
                var time = Nullable.Compare(left.Start, right.Start);
                return time != 0 ? time : left.Index.CompareTo(right.Index);
            });

            List<Row>? current = null;
            foreach (var row in bucket)
            {
                if (current is not null
                    && row.Start!.Value - current[^1].Start!.Value < MergeGap)
                {
                    current.Add(row);
                    continue;
                }

                if (current is not null)
                {
                    groups.Add(Build(current, inputDirectory));
                }

                current = [row];
            }

            if (current is not null)
            {
                groups.Add(Build(current, inputDirectory));
            }
        }

        foreach (var row in ungrouped)
        {
            groups.Add(Build([row], inputDirectory));
        }

        return groups
            .OrderBy(static group => group.FirstRowIndex)
            .ToList();
    }

    /// <summary>
    /// Applies the toolbar filters to whole groups.  Severity is the group's
    /// maximum severity, so filtering to "高" never hides a high row behind a
    /// lower-severity representative.
    /// </summary>
    public IReadOnlyList<DetailRangeGroup> Filter(
        IEnumerable<DetailRangeGroup> groups,
        ReportDetailFilterState filter,
        IReadOnlyList<string> issueTypeFilters)
    {
        var severity = filter.SeverityFilterIndex switch
        {
            1 => "高",
            2 => "中",
            3 => "低",
            _ => "",
        };
        var issueType = filter.IssueTypeFilterIndex > 0
            && filter.IssueTypeFilterIndex < issueTypeFilters.Count
                ? issueTypeFilters[filter.IssueTypeFilterIndex]
                : "";

        return groups
            .Where(group =>
                (string.IsNullOrWhiteSpace(severity)
                 || string.Equals(group.MaxSeverity, severity, StringComparison.Ordinal))
                && (string.IsNullOrWhiteSpace(issueType)
                    || group.IssueTypes.Contains(issueType, StringComparer.CurrentCultureIgnoreCase))
                && group.Matches(filter.SearchText))
            .ToList();
    }

    /// <summary>Sorts groups with the same column semantics as the detail headers.</summary>
    public IReadOnlyList<DetailRangeGroup> Sort(
        IEnumerable<DetailRangeGroup> groups,
        string? sortKey,
        bool descending)
    {
        var list = groups.ToList();
        if (string.IsNullOrWhiteSpace(sortKey))
        {
            return list
                .OrderBy(static group => group.FirstRowIndex)
                .ToList();
        }

        var timeSort = string.Equals(sortKey, "time", StringComparison.Ordinal);
        if (timeSort)
        {
            // Time defaults to newest first; the header's descending flag
            // reverses it to oldest first.  Rows without a time stay last.
            var known = list
                .Where(static group => group.HasKnownTime)
                .OrderBy(static group => group.Start)
                .ThenBy(static group => group.FirstRowIndex)
                .ToList();
            if (!descending)
            {
                known.Reverse();
            }

            return known
                .Concat(list
                    .Where(static group => !group.HasKnownTime)
                    .OrderBy(static group => group.FirstRowIndex))
                .ToList();
        }

        Func<DetailRangeGroup, object?> key = sortKey switch
        {
            "severity" => static group => SeverityRank(group.MaxSeverity),
            "device" => static group => group.Device,
            "issue" => static group => group.IssueKey,
            "value" => static group => ValueSortKey(group.ValueText),
            "recommendation" => static group => group.RecommendedAction,
            _ => static group => group.FirstRowIndex,
        };

        var ordered = list
            .OrderBy(key)
            .ThenBy(static group => group.Start.HasValue ? 0 : 1)
            .ThenBy(static group => group.FirstRowIndex)
            .ToList();

        return descending ? ordered.AsEnumerable().Reverse().ToList() : ordered;
    }

    private static DetailRangeGroup Build(IReadOnlyList<Row> rows, string? inputDirectory)
    {
        var representative = rows
            .OrderBy(static row => SeverityRank(row.Detail.Severity))
            .ThenBy(static row => row.Start ?? DateTime.MaxValue)
            .ThenBy(static row => row.Index)
            .First();
        var detail = representative.Detail;
        var start = rows.Min(static row => row.Start);
        var end = rows.Max(static row => row.Start);
        var dateText = start?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            ?? NormalizeDateText(detail.Date);
        var clockRange = BuildClockRange(start, end);
        var timeRange = string.IsNullOrWhiteSpace(dateText)
            ? clockRange
            : string.IsNullOrWhiteSpace(clockRange)
                ? dateText
                : $"{dateText} · {clockRange}";
        var sourceFiles = rows
            .Select(static row => LocationDisplayFormatter.FormatFileName(
                row.Detail.RelativePath,
                row.Detail.SourceFile))
            .Where(static name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var relativeDirectory = LocationDisplayFormatter.FormatRelativeDirectory(
            detail.RelativePath,
            detail.Building);
        var issueTypes = rows
            .Select(static row => row.Detail.IssueType?.Trim() ?? "")
            .Where(static issue => !string.IsNullOrWhiteSpace(issue))
            .Distinct(StringComparer.CurrentCultureIgnoreCase)
            .ToList();
        var valueText = IsUsableValue(representative.Detail.ValueText)
            ? representative.Detail.ValueText
            : rows
                .Select(static row => row.Detail.ValueText)
                .FirstOrDefault(IsUsableValue)
                ?? "-";
        var recommendedAction = rows
            .Select(static row => row.Detail.RecommendedAction?.Trim() ?? "")
            .FirstOrDefault(static action => !string.IsNullOrWhiteSpace(action))
            ?? "";

        var group = new DetailRangeGroup
        {
            DeviceKey = ResolveDeviceKey(detail),
            Device = LocationDisplayFormatter.FormatDevice(detail.Transformer),
            LocationText = LocationDisplayFormatter.FormatLocation(
                inputDirectory,
                detail.RelativePath,
                detail.Transformer,
                detail.Building),
            RelativeDirectory = relativeDirectory,
            IssueKey = ResolveIssueKey(detail),
            IssueText = detail.IssueText,
            IssueTypes = issueTypes,
            DateText = dateText,
            Start = start,
            End = end,
            ClockRangeText = clockRange,
            TimeRangeText = timeRange,
            TimeAndCountText = string.IsNullOrWhiteSpace(timeRange)
                ? $"{UnknownTimeText} · {rows.Count} 次"
                : $"{timeRange} · {rows.Count} 次",
            OccurrenceCount = rows.Count,
            MaxSeverity = rows.MinBy(static row => SeverityRank(row.Detail.Severity))!.Detail.Severity ?? "",
            ValueText = valueText,
            RecommendedAction = recommendedAction,
            SourceFileText = BuildSourceFileText(sourceFiles, rows.Count),
            SourceFiles = sourceFiles,
            Details = rows.Select(static row => row.Detail).ToList(),
            FirstRowIndex = rows.Min(static row => row.Index),
        };

        return group with
        {
            SearchText = BuildSearchText(group),
        };
    }

    private static string BuildSourceFileText(IReadOnlyList<string> files, int rowCount)
    {
        if (files.Count == 0)
        {
            return "";
        }

        var shown = string.Join("、", files.Take(SourceFileDisplayLimit));
        return files.Count > SourceFileDisplayLimit
            ? $"{shown} 等 {files.Count} 个文件"
            : files.Count > 1
                ? $"{shown}（{files.Count} 个文件）"
                : $"{shown}（{rowCount} 条）";
    }

    private static string BuildClockRange(DateTime? start, DateTime? end)
    {
        if (start is null)
        {
            return UnknownTimeText;
        }

        var startText = start.Value.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (end is null || end.Value == start.Value)
        {
            return startText;
        }

        return $"{startText}–{end.Value:HH:mm}";
    }

    private static string BuildSearchText(DetailRangeGroup group) =>
        string.Join(
            "\n",
            group.Device,
            group.LocationText,
            group.RelativeDirectory,
            group.IssueKey,
            group.IssueText,
            string.Join("；", group.IssueTypes),
            group.DateText,
            group.TimeRangeText,
            group.MaxSeverity,
            group.ValueText,
            group.RecommendedAction,
            group.SourceFileText,
            string.Join("；", group.SourceFiles),
            string.Join("；", group.Details.Select(static detail => detail.IssueText)),
            string.Join("；", group.Details.Select(static detail => detail.IssueDetail)));

    private static string ResolveDeviceKey(ReportDetailPreview detail)
    {
        var directory = LocationDisplayFormatter.FormatRelativeDirectory(
            detail.RelativePath,
            detail.Building,
            maxSegments: int.MaxValue);
        directory = NormalizeIdentityToken(directory);
        var raw = (detail.Transformer ?? "").Trim();
        if (raw.Length == 0)
        {
            raw = Path.GetFileNameWithoutExtension(detail.RelativePath ?? detail.SourceFile ?? "");
        }

        var device = NormalizeIdentityToken(raw);
        return device.Length == 0 ? directory : $"{directory}\u001e{device}";
    }

    private static bool IsUsableValue(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value != "-";

    private static string ResolveIssueKey(ReportDetailPreview detail)
    {
        var type = (detail.IssueType ?? "").Trim();
        if (type.Length > 0)
        {
            return type;
        }

        var text = (detail.IssueDetail ?? "").Trim();
        return Regex.Replace(text, @"-?\d+(?:\.\d+)?", "", RegexOptions.CultureInvariant).Trim();
    }

    private static string NormalizeIdentityToken(string? value)
    {
        var text = (value ?? "").Trim();
        return string.IsNullOrWhiteSpace(text)
            ? ""
            : text.ToUpperInvariant();
    }

    private static string NormalizeDateText(string? value)
    {
        var text = (value ?? "").Trim();
        return text is "" or "日期未知" or "-" ? "" : text;
    }

    private static DateTime? TryParseStart(ReportDetailPreview detail)
    {
        var date = TryParseDate(detail.Date);
        if (date is null)
        {
            return null;
        }

        var time = TryParseTime(detail.Time);
        if (time is null)
        {
            return null;
        }

        return date.Value.Date + time.Value;
    }

    private static DateTime? TryParseDate(string? value)
    {
        var text = (value ?? "").Trim();
        if (text is "" or "日期未知" or "-")
        {
            return null;
        }

        string[] formats =
        [
            "yyyy-MM-dd",
            "yyyyMMdd",
            "yyyy_MM_dd",
            "yyyy/M/d",
            "yyyy.MM.dd",
            "yyyy年M月d日",
        ];
        return DateTime.TryParseExact(
                text,
                formats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed)
            || DateTime.TryParse(text, CultureInfo.CurrentCulture, DateTimeStyles.None, out parsed)
                ? parsed.Date
                : null;
    }

    private static TimeSpan? TryParseTime(string? value)
    {
        var text = (value ?? "").Trim();
        if (text is "" or "-")
        {
            return null;
        }

        if (text.All(char.IsAsciiDigit)
            && text.Length <= 2
            && int.TryParse(text, out var hour)
            && hour is >= 0 and <= 23)
        {
            return TimeSpan.FromHours(hour);
        }

        var match = HourMinutePattern().Match(text);
        if (match.Success
            && int.TryParse(match.Groups["hour"].Value, out var parsedHour)
            && int.TryParse(match.Groups["minute"].Value, out var minute)
            && parsedHour is >= 0 and <= 23
            && minute is >= 0 and <= 59)
        {
            return new TimeSpan(parsedHour, minute, 0);
        }

        return null;
    }

    private static int SeverityRank(string? severity) => severity switch
    {
        "高" => 0,
        "中" => 1,
        "低" => 2,
        _ => 3,
    };

    private static double ValueSortKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return double.PositiveInfinity;
        }

        var match = NumericPattern().Match(value);
        return match.Success
            && double.TryParse(
                match.Value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var parsed)
            ? parsed
            : double.PositiveInfinity;
    }

    [GeneratedRegex(@"^(?<hour>\d{1,2}):(?<minute>\d{2})(?::\d{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex HourMinutePattern();

    [GeneratedRegex(@"-?\d+(?:\.\d+)?", RegexOptions.CultureInvariant)]
    private static partial Regex NumericPattern();

    private readonly record struct GroupKey(string DeviceKey, string IssueKey, DateTime Date);

    private sealed record Row(ReportDetailPreview Detail, int Index, DateTime? Start);
}
