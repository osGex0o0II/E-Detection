using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Services;

namespace EDetection.NativeCore.Models;

/// <summary>
/// Whether one configured report measurement produced a usable value for a row.
/// Missing means the source cells were blank/absent; invalid means the cells
/// were present but could not be parsed as a finite number.
/// </summary>
public enum ReportValueState
{
    Missing,
    Invalid,
    Valid,
}

/// <summary>
/// Aggregated statistics for one report measurement (for example Uab or Ia).
/// Values come from the row analyses already produced by AnalyzeFile; the
/// aggregation never re-reads the CSV.
/// </summary>
public sealed record ReportMetricSummary(
    string Name,
    string Unit,
    double? Minimum,
    double? Average,
    double? Maximum,
    int SampleCount,
    int InvalidCount,
    int MissingCount,
    int OutOfRangeCount,
    double? LowerThreshold,
    double? UpperThreshold,
    string FirstTime,
    string LastTime,
    string Verdict,
    string SourceFile);

public enum ReportSummaryRowKind
{
    Title,
    Section,
    Field,
    Note,
    End,
}

public sealed record ReportSummaryEntry(
    string Label,
    string Value,
    ReportSummaryRowKind Kind);

public enum ReportStatusKind
{
    Normal,
    Low,
    Medium,
    High,
    Incomplete,
}

/// <summary>One row of the 异常明细 sheet.</summary>
public sealed record AnomalyDetailReportRow(
    string Severity,
    string Device,
    string Time,
    string Issue,
    string IssueValue,
    string Recommendation,
    string DeviceId,
    string Location,
    string IssueType,
    string Detail,
    string ActualValue,
    string LowerBound,
    string UpperBound,
    string Unit,
    string Basis,
    string SourceFile,
    string SourceLine);

/// <summary>One row of the 设备汇总 sheet.</summary>
public sealed record DeviceSummaryReportRow(
    string Location,
    string DeviceId,
    string Name,
    string Status,
    ReportStatusKind StatusKind,
    int DeviceDays,
    string DayCounts,
    int AnomalyRecords,
    string MainIssueTypes,
    string HighestSeverity,
    string HighestSeveritySymbol,
    string FirstLastAnomaly,
    string PriorityCounts,
    string Sources,
    string Recommendation);

/// <summary>One row of the 运行数据 long table.</summary>
public sealed record RunDataReportRow(
    string Device,
    DateTime? Date,
    string DateText,
    string Metric,
    string Unit,
    double? Minimum,
    double? Average,
    double? Maximum,
    int SampleCount,
    int InvalidCount,
    int MissingCount,
    double? LowerThreshold,
    double? UpperThreshold,
    int OutOfRangeCount,
    string Verdict,
    string SourceFile);

public sealed record ProfessionalReport
{
    public string ReportNumber { get; init; } = "";

    public string ReportFileName { get; init; } = "";

    public DateTime GeneratedAt { get; init; }

    public double DurationSeconds { get; init; }

    public string InputRootDisplay { get; init; } = "";

    public string MethodVersion { get; init; } = "";

    public string ThresholdSummary { get; init; } = "";

    public string RuleSwitches { get; init; } = "";

    public string Disclaimers { get; init; } = "";

    public int TotalFiles { get; init; }

    public int ProcessedFiles { get; init; }

    public int NormalFiles { get; init; }

    public int AnomalyFiles { get; init; }

    public int SkippedFiles { get; init; }

    public int DeviceCount { get; init; }

    public int DeviceDayCount { get; init; }

    public int AbnormalDeviceCount { get; init; }

    public int AnomalyRecords { get; init; }

    public int DetailCount { get; init; }

    public string DateRange { get; init; } = "";

    public string OverallConclusion { get; init; } = "";

    public ReportStatusKind OverallStatus { get; init; }

    public IReadOnlyList<ReportSummaryEntry> SummaryEntries { get; init; } = [];

    public IReadOnlyList<DailyReportRow> DailyRows { get; init; } = [];

    public IReadOnlyList<AnomalyDetailReportRow> DetailRows { get; init; } = [];

    public IReadOnlyList<DeviceSummaryReportRow> DeviceRows { get; init; } = [];

    public IReadOnlyList<RunDataReportRow> RunRows { get; init; } = [];

    public IReadOnlyList<ReportIssueType> IssueTypeCounts { get; init; } = [];
}

/// <summary>
/// Run-level facts needed by the report.  Counts come from the detection run,
/// not from re-reading the input directory.
/// </summary>
public sealed record ReportRunContext(
    string InputRoot,
    int TotalFiles,
    int ProcessedFiles,
    int NormalFiles,
    int AnomalyFiles,
    int SkippedFiles,
    int AnomalyRecords,
    DateTimeOffset StartedAt,
    DateTimeOffset GeneratedAt,
    string ReportNumber,
    string ReportPath,
    DetectionRuleOptions Rules,
    string MethodVersion);
