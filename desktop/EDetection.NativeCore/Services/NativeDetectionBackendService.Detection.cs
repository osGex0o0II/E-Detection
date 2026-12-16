using static EDetection.NativeCore.Services.ReportComposer;
using EDetection.Domain;
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Detection;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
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

    public async Task<int> RunDetectionAsync(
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
        var configResult = LoadConfig(request.ConfigPath);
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

        var parityTraceKey = GetParityTraceKey();
        var files = DeviceProfiles.EnumerateCsvFiles(inputRoot, cancellationToken);
        var generatedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var startedAt = DateTimeOffset.UtcNow;
        var normalFiles = 0;
        var skippedFiles = 0;
        var anomalyFiles = 0;
        var sensorStatusRows = new List<NativeSensorStatusRow>();
        var skippedStatusRows = new List<NativeSensorStatusRow>();
        var detailPreview = new List<ReportDetailPreview>();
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

        for (var index = 0; index < files.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var path = files[index];
            var fileName = Path.GetFileName(path);
            var relativePath = Path.GetRelativePath(inputRoot, path);
            var location = ExtractLocation(path, inputRoot);
            var reportDate = ExtractReportDate(fileName, Path.GetDirectoryName(path) ?? inputRoot);
            var isHighVoltage = fileName.Contains("高压", StringComparison.OrdinalIgnoreCase);
            var key = DeviceProfiles.Key(relativePath);
            profiles.TryGetValue(key, out var profile);
            if (isHighVoltage)
            {
                FeederReportReader.Inspect(path, reportDate, key, profiles, evidence, cancellationToken);
            }
            var analysis = isHighVoltage
                ? NativeFileAnalysis.Skipped($"高压日报不适用变压器规则: {fileName}")
                : AnalyzeFile(
                    path,
                    fileName,
                    relativePath,
                    location,
                    reportDate,
                    config,
                    evidence,
                    profile,
                    parityTraceKey,
                    cancellationToken);
            if (parityTraceKey is not null && analysis.ParityTrace is null)
            {
                analysis = analysis with
                {
                    ParityTrace = BuildUnavailableParityTrace(parityTraceKey),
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
                    .Take(10)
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
                    () => BuildSensorRows(sensorStatusRows.Concat(skippedStatusRows).ToList(), cancellationToken),
                    () => BuildConfigRows(config, reportSummary, generatedAt), cancellationToken, statistics);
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
