using EDetection.NativeCore.Models;

namespace EDetection.Desktop.Models;

/// <summary>
/// One aggregated anomaly interval in the workbench detail table.  The raw
/// <see cref="ReportDetailPreview"/> rows are never changed; this object only
/// groups rows for display and export.
/// </summary>
public sealed record DetailRangeGroup
{
    public string DeviceKey { get; init; } = "";

    public string Device { get; init; } = "";

    public string LocationText { get; init; } = "";

    public string RelativeDirectory { get; init; } = "";

    public string IssueKey { get; init; } = "";

    public string IssueText { get; init; } = "";

    public IReadOnlyList<string> IssueTypes { get; init; } = [];

    public string DateText { get; init; } = "";

    public DateTime? Start { get; init; }

    public DateTime? End { get; init; }

    public string ClockRangeText { get; init; } = "";

    public string TimeRangeText { get; init; } = "";

    public string TimeAndCountText { get; init; } = "";

    public int OccurrenceCount { get; init; }

    public string MaxSeverity { get; init; } = "";

    public string ValueText { get; init; } = "-";

    public string RecommendedAction { get; init; } = "";

    public string SourceFileText { get; init; } = "";

    public IReadOnlyList<string> SourceFiles { get; init; } = [];

    public IReadOnlyList<ReportDetailPreview> Details { get; init; } = [];

    public int FirstRowIndex { get; init; }

    public bool HasKnownTime => Start.HasValue;

    public string SearchText { get; init; } = "";

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        return SearchText.Contains(query.Trim(), StringComparison.CurrentCultureIgnoreCase);
    }
}
