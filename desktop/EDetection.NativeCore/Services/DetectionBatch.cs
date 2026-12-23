using EDetection.Domain;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

internal static class DetectionBatch
{
    internal sealed record Result(
        int NormalFiles, int SkippedFiles, int AnomalyFiles,
        List<NativeSensorStatusRow> SensorStatusRows, List<NativeSensorStatusRow> SkippedStatusRows,
        List<ReportDetailPreview> Details, List<FileVerdict> Verdicts);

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

        var verdicts = new List<FileVerdict>(files.Count);
        var index = 0;
        foreach (var (source, result) in AnalyzeInOrder(files, inputRoot, config, profiles, evidence, parityTraceKey, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (_, fileName, relativePath, location, _) = source;
            var analysis = result;
            if (parityTraceKey is not null && analysis.ParityTrace is null)
            {
                analysis = analysis with
                {
                    ParityTrace = ParityTraceBuilder.BuildUnavailableParityTrace(parityTraceKey),
                };
            }

            verdicts.Add(FileVerdict.From(relativePath, analysis));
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
            index++;
        }

        return new(normalFiles, skippedFiles, anomalyFiles, sensorStatusRows, skippedStatusRows, detailPreview, verdicts);
    }

    // Only independent transformer work runs concurrently. Commit history, feeder comparisons
    // and progress in source order, retaining at most one small window of row data.
    private static IEnumerable<(DetectionSourceInfo Source, NativeFileAnalysis Analysis)> AnalyzeInOrder(
        IReadOnlyList<string> files, string inputRoot, DetectionRuleOptions config,
        IReadOnlyDictionary<string, DeviceProfile> profiles, DailyEvidence evidence, string? traceKey,
        CancellationToken token)
    {
        var width = files.Count >= 8 && traceKey is null ? Math.Min(4, Environment.ProcessorCount) : 1;
        var options = new ParallelOptions { MaxDegreeOfParallelism = width, CancellationToken = token };
        var pending = new (DetectionSourceInfo Source, string Key, NativeFileAnalysis? Result, Action<DailyEvidence>? Observe)[width];
        for (var start = 0; start < files.Count; start += width)
        {
            token.ThrowIfCancellationRequested();
            var count = Math.Min(width, files.Count - start);
            void Analyze(int slot)
            {
                var path = files[start + slot];
                var file = Path.GetFileName(path);
                var relative = Path.GetRelativePath(inputRoot, path);
                var key = DeviceProfiles.Key(relative);
                var source = new DetectionSourceInfo(path, file, relative, DetectionSource.ExtractLocation(path, inputRoot),
                    DetectionSource.ExtractReportDate(file, Path.GetDirectoryName(path) ?? inputRoot));
                Action<DailyEvidence>? observe = null;
                var analysis = FeederReportReader.IsFeeder(path) ? null :
                    TransformerFileAnalyzer.AnalyzeFile(source, config, out observe, profiles.GetValueOrDefault(key), traceKey, token);
                pending[slot] = (source, key, analysis, observe);
            }
            if (count == 1) Analyze(0);
            else Parallel.For(0, count, options, Analyze);
            for (var slot = 0; slot < count; slot++)
            {
                token.ThrowIfCancellationRequested();
                var (source, key, result, observe) = pending[slot];
                pending[slot] = default;
                observe?.Invoke(evidence);
                yield return (source, result ?? FeederReportReader.Inspect(source, key, profiles, evidence, token));
            }
        }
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
