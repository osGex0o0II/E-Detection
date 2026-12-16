using EDetection.Domain;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

internal static class DetectionBatch
{
    internal sealed record Result(
        int NormalFiles, int SkippedFiles, int AnomalyFiles,
        List<NativeSensorStatusRow> SensorStatusRows, List<NativeSensorStatusRow> SkippedStatusRows,
        List<ReportDetailPreview> Details);

    internal static Result Analyze(
        IReadOnlyList<string> files, string inputRoot, DetectionRuleOptions config,
        Dictionary<string, DeviceProfile> profiles, DailyEvidence evidence, string? parityTraceKey,
        IProgress<DetectionBackendEvent> progress, CancellationToken cancellationToken)
    {
        var normalFiles = 0;
        var skippedFiles = 0;
        var anomalyFiles = 0;
        var sensorStatusRows = new List<NativeSensorStatusRow>();
        var skippedStatusRows = new List<NativeSensorStatusRow>();
        var detailPreview = new List<ReportDetailPreview>();

        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var path = files[index];
            var fileName = Path.GetFileName(path);
            var relativePath = Path.GetRelativePath(inputRoot, path);
            var location = DetectionSource.ExtractLocation(path, inputRoot);
            var reportDate = DetectionSource.ExtractReportDate(fileName, Path.GetDirectoryName(path) ?? inputRoot);
            var isHighVoltage = fileName.Contains("高压", StringComparison.OrdinalIgnoreCase);
            var key = DeviceProfiles.Key(relativePath);
            profiles.TryGetValue(key, out var profile);
            if (isHighVoltage)
            {
                FeederReportReader.Inspect(path, reportDate, key, profiles, evidence, cancellationToken);
            }
            var analysis = isHighVoltage
                ? NativeFileAnalysis.Skipped($"高压日报不适用变压器规则: {fileName}")
                : TransformerFileAnalyzer.AnalyzeFile(
                    new DetectionSourceInfo(path, fileName, relativePath, location, reportDate),
                    config,
                    evidence,
                    profile,
                    parityTraceKey,
                    cancellationToken);
            if (parityTraceKey is not null && analysis.ParityTrace is null)
            {
                analysis = analysis with
                {
                    ParityTrace = ParityTraceBuilder.BuildUnavailableParityTrace(parityTraceKey),
                };
            }

            if (analysis.Status == "skipped")
            {
                skippedFiles++;
                skippedStatusRows.Add(NativeSensorStatusRow.Skipped(fileName, relativePath, location, analysis.Message));
            }
            else
            {
                if (analysis.AnomalyCount > 0)
                {
                    anomalyFiles++;
                }
                else
                {
                    normalFiles++;
                }
                AddSensorStatusRow(sensorStatusRows, analysis.SensorStatus);
                AddDetailPreview(detailPreview, analysis.DetailPreview, relativePath);
            }

            progress.Report(new DetectionBackendEvent
            {
                EventName = "file_result",
                SourceFile = fileName,
                RelativePath = relativePath,
                Building = location.Building,
                Transformer = location.Transformer,
                Status = analysis.Status,
                Message = analysis.Message,
                ProcessedFiles = index + 1,
                TotalFiles = files.Count,
                AnomalyCount = analysis.AnomalyCount,
                AnomalyTypes = analysis.AnomalyTypes,
                NativeParityTrace = analysis.ParityTrace,
            });
            progress.Report(new DetectionBackendEvent
            {
                EventName = "file_progress",
                SourceFile = fileName,
                ProcessedFiles = index + 1,
                TotalFiles = files.Count,
                Percent = files.Count == 0 ? 1.0 : (double)(index + 1) / files.Count,
            });
        }

        return new(normalFiles, skippedFiles, anomalyFiles, sensorStatusRows, skippedStatusRows, detailPreview);
    }

    private static void AddSensorStatusRow(
        List<NativeSensorStatusRow> target,
        NativeSensorStatusRow row)
    {
        // Early normal files (for example a temperature-only export) have no
        // sensor columns at all.  Adding their Empty placeholder produced an
        // all-blank "sensor status" row in the old report; keep it out of the
        // summary as well.
        if (!string.IsNullOrWhiteSpace(row.SourceFile))
        {
            target.Add(row);
        }
    }

    private static void AddDetailPreview(
        List<ReportDetailPreview> target,
        IReadOnlyList<ReportDetailPreview> details,
        string relativePath)
    {
        foreach (var detail in details)
        {
            detail.RelativePath ??= relativePath;
            target.Add(detail);
        }
    }
}
