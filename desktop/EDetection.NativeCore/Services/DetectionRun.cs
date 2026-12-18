using System.Text.Json;
using System.Security.Cryptography;
using EDetection.Domain;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;
using static EDetection.NativeCore.Services.ReportComposer;

namespace EDetection.NativeCore.Services;

internal static class DetectionRun
{
    internal static async Task<int> RunDetectionAsync(
        DetectionRequest request,
        IProgress<DetectionBackendEvent> progress,
        CancellationToken cancellationToken)
    {
        await Task.Yield();

        if (string.IsNullOrWhiteSpace(request.InputDirectory))
        {
            progress.Report(new DetectionBackendEvent
            {
                EventName = "error",
                ErrorType = nameof(ArgumentException),
                Message = "输入目录不能为空。",
            });
            return 1;
        }

        if (!Directory.Exists(request.InputDirectory))
        {
            progress.Report(new DetectionBackendEvent
            {
                EventName = "error",
                ErrorType = nameof(DirectoryNotFoundException),
                Message = $"输入目录不存在: {request.InputDirectory}",
            });
            return 1;
        }

        var inputRoot = Path.GetFullPath(request.InputDirectory);
        var outputRoot = string.IsNullOrWhiteSpace(request.OutputDirectory)
            ? inputRoot
            : Path.GetFullPath(request.OutputDirectory);
        var configResult = DetectionSettingsReader.LoadConfig(request.ConfigPath);
        if (!configResult.IsSuccess)
        {
            progress.Report(new DetectionBackendEvent
            {
                EventName = "error",
                ErrorType = configResult.ErrorType,
                Message = configResult.ErrorMessage,
            });
            return 1;
        }

        var config = configResult.Config;
        var evidence = new DailyEvidence();
        Dictionary<string, DeviceProfile> profiles;
        try
        {
            profiles = DeviceProfiles.Load(request.DeviceProfilePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            progress.Report(new DetectionBackendEvent { EventName = "error", Message = "设备档案读取失败，请检查 devices.json。", ErrorType = ex.GetType().Name });
            return 1;
        }
        // Empty/whitespace means "use the default template"; only an explicit
        // invalid template blocks report generation.
        var reportFileNameTemplate = string.IsNullOrWhiteSpace(request.ReportFileNameTemplate)
            ? ReportFileNamePolicy.DefaultTemplate
            : request.ReportFileNameTemplate;
        if (request.WriteReport
            && !ReportFileNamePolicy.TryValidateTemplate(
                reportFileNameTemplate,
                out var reportFileNameError))
        {
            progress.Report(new DetectionBackendEvent
            {
                EventName = "error",
                ErrorType = nameof(ArgumentException),
                Message = $"报告文件名模板无效: {reportFileNameError}",
            });
            return 1;
        }

        var parityTraceKey = ParityTraceBuilder.GetParityTraceKey();
        var files = DeviceProfiles.EnumerateCsvFiles(inputRoot, cancellationToken);
        var generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var startedAt = DateTimeOffset.UtcNow;
        DetectionBackendEvent? reportSummary = null;
        ReportComposer.Statistics? statistics = null;
        string? reportPath = null;

        progress.Report(new DetectionBackendEvent
        {
            EventName = "run_started",
            InputDirectory = inputRoot,
            OutputDirectory = outputRoot,
            TotalFiles = files.Count,
            WriteReport = request.WriteReport,
            GeneratedAt = generatedAt,
        });

        var (normalFiles, skippedFiles, anomalyFiles, sensorStatusRows, skippedStatusRows, detailPreview) =
            DetectionBatch.Analyze(files, inputRoot, config, profiles, evidence, parityTraceKey, progress, cancellationToken);

        IReadOnlyList<DeviceDay> historyDays = [];
        var policy = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(config)));
        if (request.History is { } history)
        {
            try { historyDays = evidence.PrepareHistory(history, policy, cancellationToken); }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                evidence.AddNote($"设备历史读取失败（{ex.GetType().Name}），本次仅使用输入日报，不更新历史。");
            }
        }

        var anomalyRecords = detailPreview.Count;
        if (anomalyRecords > 0
            || evidence.FeederDays.Count > 0
            || sensorStatusRows.Count > 0
            || skippedFiles > 0)
        {
            var sortedDetailPreview = detailPreview
                .OrderBy(detail =>
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    return SeverityRank(detail.Severity);
                })
                .ToList();
            cancellationToken.ThrowIfCancellationRequested();
            statistics = ReportComposer.Summarize(sortedDetailPreview, cancellationToken);
            reportSummary = new DetectionBackendEvent
            {
                EventName = "report_summary",
                InputDirectory = inputRoot,
                OutputDirectory = outputRoot,
                TotalFiles = files.Count,
                ProcessedFiles = files.Count,
                NormalFiles = normalFiles,
                AnomalyFiles = anomalyFiles,
                AnomalyRecords = anomalyRecords,
                SkippedFiles = skippedFiles,
                GeneratedAt = generatedAt,
                DeviceCount = statistics.Devices.Count,
                HighRiskDevices = statistics.Devices.Select(group => group.Summary)
                    .Where(static device => device.HighestSeverity == "高")
                    .ToList(),
                TopIssueTypes = statistics.Issues.Take(8).ToList(),
                SensorOverview = new ReportSensorOverview
                {
                    TotalRows = sensorStatusRows.Count + skippedFiles,
                    OfflineDevices = sensorStatusRows.Count(static row => row.IsOffline),
                    SensorFaultRows = sensorStatusRows.Count(static row => row.SensorFaults.Count > 0),
                    SensorMissingRows = sensorStatusRows.Count(static row => row.SensorMissing.Count > 0),
                    SkippedRows = skippedFiles,
                },
                FullDetails = sortedDetailPreview,
                EvidenceNotes = evidence.Complete(),
                DetailPreviewCount = sortedDetailPreview.Count,
                DetailPreview = sortedDetailPreview.Take(100).ToList(),
            };
            progress.Report(reportSummary);
        }

        if (request.WriteReport && reportSummary is not null)
        {
            try
            {
                var document = ReportComposer.Compose(reportSummary, generatedAt,
                    () => DetectionReportRows.BuildSensorRows(sensorStatusRows.Concat(skippedStatusRows).ToList(), cancellationToken),
                    () => DetectionReportRows.BuildConfigRows(config, reportSummary, generatedAt), cancellationToken, statistics);
                if (evidence.FeederDays.Count > 0)
                    document = document with { Feeders = new(() => FeederDay.Rows(evidence.FeederDays, cancellationToken)) };
                reportPath = ExcelReportWriter.Write(outputRoot, reportFileNameTemplate,
                    DateTimeOffset.UtcNow - startedAt, document, cancellationToken);
            }
            catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or InvalidDataException
                                       or NotSupportedException
                                       or ArgumentException)
            {
                // Do not put the full output/temporary path into the
                // user-facing failure message.  Keep it action-oriented and
                // identify the output folder by its leaf only.
                var outputLeaf = LocationDisplayFormatter.FormatRoot(outputRoot);
                var reason = ex switch
                {
                    InvalidDataException => "报告工作簿校验失败",
                    UnauthorizedAccessException => "没有写入权限",
                    ArgumentException => "文件名模板或路径无效/过长",
                    IOException => "目录不可写或文件被占用",
                    _ => "无法写入报告文件",
                };
                progress.Report(new DetectionBackendEvent
                {
                    EventName = "error",
                    ErrorType = ex.GetType().Name,
                    Message =
                        $"报告写入失败（输出目录：{outputLeaf}）：{reason}。请检查报告目录写入权限、磁盘空间和文件名模板后重试。",
                });
                return 1;
            }

            progress.Report(new DetectionBackendEvent
            {
                EventName = "report_written",
                ReportPath = reportPath,
                AnomalyRecords = anomalyRecords,
            });
        }

        if (historyDays.Count > 0)
        {
            if (reportPath is null) cancellationToken.ThrowIfCancellationRequested();
            try { request.History!.Save(policy, historyDays, reportPath is null ? cancellationToken : CancellationToken.None); }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                progress.Report(new DetectionBackendEvent
                {
                    EventName = "stderr",
                    Message = $"设备历史保存失败（{ex.GetType().Name}），本次检测结果仍可使用。",
                });
            }
        }

        progress.Report(new DetectionBackendEvent
        {
            EventName = "run_completed",
            InputDirectory = inputRoot,
            OutputDirectory = outputRoot,
            TotalFiles = files.Count,
            ProcessedFiles = files.Count,
            NormalFiles = normalFiles,
            AnomalyFiles = anomalyFiles,
            AnomalyRecords = anomalyRecords,
            SkippedFiles = skippedFiles,
            ReportPath = reportPath,
            DurationSeconds = (DateTimeOffset.UtcNow - startedAt).TotalSeconds,
            GeneratedAt = generatedAt,
        });
        return 0;
    }
}
