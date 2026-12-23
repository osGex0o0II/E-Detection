using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

internal sealed record DetectionSourceInfo(
    string Path, string FileName, string RelativePath, NativeLocation Location, string ReportDate);

internal sealed record NativeConfigLoadResult(
    DetectionRuleOptions Config,
    bool IsSuccess,
    string? ErrorType = null,
    string? ErrorMessage = null)
{
    public static NativeConfigLoadResult Success(DetectionRuleOptions config) =>
        new(config, true);

    public static NativeConfigLoadResult Error(string errorType, string message) =>
        new(new DetectionRuleOptions(), false, errorType, message);
}

internal sealed record MeasurementColumn(string Name, int Index);

internal sealed record NativeLocation(
    string Building,
    string Transformer);

internal sealed record NativeRowAnalysis(
    string Time,
    IReadOnlyList<string> AnomalyTypes,
    FreezeDetectionRow Freeze,
    IReadOnlyDictionary<string, double> ReportValues);

internal sealed record NativeFileAnalysis(
    string Status,
    string Message,
    int AnomalyCount = 0,
    string AnomalyTypes = "",
    NativeSensorStatusRow? SensorStatus = null,
    IReadOnlyList<ReportDetailPreview>? DetailPreview = null,
    NativeParityTrace? ParityTrace = null,
    bool Incomplete = false)
{
    public NativeSensorStatusRow SensorStatus { get; } = SensorStatus ?? NativeSensorStatusRow.Empty;

    public IReadOnlyList<ReportDetailPreview> DetailPreview { get; } = DetailPreview ?? [];

    public static NativeFileAnalysis Normal(
        string fileName,
        IReadOnlyList<string>? sensorMissing = null,
        NativeSensorStatusRow? sensorStatus = null,
        NativeParityTrace? parityTrace = null) =>
        new(
            "normal",
            $"正常 {fileName}{BuildMissingSuffix(sensorMissing)}",
            SensorStatus: sensorStatus,
            ParityTrace: parityTrace);

    public static NativeFileAnalysis Anomaly(
        string fileName,
        int anomalyCount,
        string anomalyTypes,
        IReadOnlyList<string>? sensorMissing = null,
        NativeSensorStatusRow? sensorStatus = null,
        IReadOnlyList<ReportDetailPreview>? detailPreview = null,
        NativeParityTrace? parityTrace = null) =>
        new(
            "anomaly",
            $"异常 {fileName}: {anomalyCount} 条{BuildMissingSuffix(sensorMissing)} [{anomalyTypes}]",
            anomalyCount,
            anomalyTypes,
            sensorStatus,
            detailPreview,
            parityTrace);

    public static NativeFileAnalysis Skipped(string message) =>
        new("skipped", message);

    private static string BuildMissingSuffix(IReadOnlyList<string>? sensorMissing) =>
        sensorMissing is { Count: > 0 }
            ? $" [读数缺失或全零: {string.Join(", ", sensorMissing)}]"
            : "";
}

internal sealed record NativeSensorStatusRow(
    string SourceFile,
    string Building,
    string RelativePath,
    string Transformer,
    bool IsOffline,
    IReadOnlyList<string> SensorFaults,
    IReadOnlyList<string> SensorMissing,
    string Status,
    string Reason)
{
    public static NativeSensorStatusRow Empty { get; } = new("", "", "", "", false, [], [], "", "");

    public static NativeSensorStatusRow Skipped(
        string fileName,
        string relativePath,
        NativeLocation location,
        string reason) =>
        new(fileName, location.Building, relativePath, location.Transformer, false, [], [], "跳过", reason);
}

internal sealed record NativeSensorFault(
    string Name,
    int Count);

internal sealed class NativeSensorColumnState
{
    public bool HasObservedCell { get; set; }

    public bool HasNonZeroValidValue { get; set; }

    public int FaultCount { get; set; }
}
