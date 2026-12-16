using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class RunEventService
{
    public RunEventAction BuildAction(
        DetectionBackendEvent evt,
        RunEventState state)
    {
        return evt.EventName switch
        {
            "run_started" => BuildRunStarted(evt),
            "file_result" => BuildFileResult(evt),
            "file_progress" => BuildFileProgress(evt),
            "report_written" => BuildReportWritten(evt),
            "report_summary" => new RunEventAction
            {
                CurrentFileText = "正在汇总报告数据",
                ApplyReportSummary = true,
                TelemetryPhase = RunTelemetryPhase.Completing,
            },
            "run_completed" => BuildRunCompleted(state),
            "error" => BuildError(evt, state),
            "stderr" => new RunEventAction
            {
                LogKind = "stderr",
                LogMessage = evt.Message ?? "",
            },
            _ => new RunEventAction
            {
                LogKind = evt.EventName,
                LogMessage = evt.Message ?? evt.SourceFile ?? "",
            },
        };
    }

    public string BuildReportSummaryLogMessage(RunEventState state) =>
        $"高风险设备 {state.HighRiskDeviceCount} 个，异常类型 {state.TopIssueTypeCount} 类。";

    /// <summary>
    /// Keeps a backend error event's specific failure text instead of replacing
    /// it with the generic non-zero exit code.
    /// </summary>
    public static string ResolveExitFailureText(string? existingFailureText, int exitCode) =>
        !string.IsNullOrWhiteSpace(existingFailureText)
        && !string.Equals(existingFailureText, "暂无失败", StringComparison.Ordinal)
            ? existingFailureText
            : $"检测功能退出码: {exitCode}";

    public string BuildRunCompletedLogMessage(RunEventState state) =>
        state.TotalFiles == 0
            ? "没有可处理的 CSV 文件，未执行检测。"
            : HasFaultResult(state)
                ? $"发现待核实记录: 异常 {state.AnomalyRecords} 条，采集及传感器提示 {BuildSensorIssueCount(state)} 项，跳过 {state.SkippedFiles} 个文件。"
                : HasIncompleteResult(state)
                    ? $"检测部分完成: 已处理 {state.ProcessedFiles}/{state.TotalFiles} 个文件，跳过 {state.SkippedFiles} 个文件。"
                    : $"检测成功: 已处理 {state.ProcessedFiles}/{state.TotalFiles} 个文件，未发现异常。";

    public DesktopNotificationRequest BuildRunCompletedNotification(
        RunEventState state,
        string? reportPath)
    {
        if (state.TotalFiles == 0)
        {
            return new DesktopNotificationRequest(
                DesktopNotificationKind.Warning,
                "没有可处理的 CSV 文件",
                "输入目录中未找到可检测的 CSV 文件。");
        }

        var normalizedReportPath = string.IsNullOrWhiteSpace(reportPath) ? null : reportPath;
        if (!HasFaultResult(state) && !HasIncompleteResult(state))
        {
            return new DesktopNotificationRequest(
                DesktopNotificationKind.Success,
                "检测成功",
                $"已完成 {state.ProcessedFiles}/{state.TotalFiles} 个文件，未发现异常或传感器故障。",
                normalizedReportPath);
        }

        var sensorIssues = BuildSensorIssueCount(state);
        var allProcessedFilesSkipped = state.ProcessedFiles > 0 && state.SkippedFiles >= state.ProcessedFiles;
        var title = allProcessedFilesSkipped
            ? "检测未完成"
            : HasFaultResult(state)
                ? "检测发现待核实记录"
                : "检测部分完成";
        var message = sensorIssues > 0
            ? $"异常 {state.AnomalyRecords} 条，异常文件 {state.AnomalyFiles} 个，采集及传感器提示 {sensorIssues} 项，跳过 {state.SkippedFiles} 个。"
            : state.SkippedFiles > 0 && !HasFaultResult(state)
                ? $"已处理 {state.ProcessedFiles}/{state.TotalFiles} 个文件，其中 {state.SkippedFiles} 个未完成处理。"
                : $"异常 {state.AnomalyRecords} 条，异常文件 {state.AnomalyFiles} 个，跳过 {state.SkippedFiles} 个。";

        return new DesktopNotificationRequest(
            allProcessedFilesSkipped ? DesktopNotificationKind.Error : DesktopNotificationKind.Warning,
            title,
            message,
            normalizedReportPath);
    }

    private static RunEventAction BuildRunStarted(DetectionBackendEvent evt)
    {
        var totalFiles = evt.TotalFiles ?? 0;
        if (totalFiles == 0)
        {
            return new RunEventAction
            {
                TotalFiles = 0,
                ProcessedFiles = 0,
                CurrentFileText = RunStatusText.NoCsvFiles,
                StatusText = RunStatusText.NoCsvFiles,
                TaskbarKind = TaskbarProgressKind.Indeterminate,
                TaskbarPercent = 0,
                TelemetryPhase = RunTelemetryPhase.Empty,
                LogKind = "开始",
                LogMessage = RunStatusText.NoCsvFiles,
            };
        }

        return new RunEventAction
        {
            TotalFiles = totalFiles,
            ProcessedFiles = 0,
            CurrentFileText = "准备中",
            StatusText = RunStatusText.Running,
            TaskbarKind = TaskbarProgressKind.Indeterminate,
            TaskbarPercent = 0,
            TelemetryPhase = RunTelemetryPhase.Preparing,
            LogKind = "开始",
            LogMessage = $"开始检测，共 {totalFiles} 个文件",
        };
    }

    private static RunEventAction BuildFileResult(DetectionBackendEvent evt)
    {
        var sourceText = evt.RelativePath ?? evt.SourceFile;
        return new RunEventAction
        {
            ProcessedFiles = evt.ProcessedFiles,
            TotalFiles = evt.TotalFiles,
            CurrentFileText = string.IsNullOrWhiteSpace(sourceText) ? null : $"已完成: {sourceText}",
            TelemetryPhase = RunTelemetryPhase.Running,
            LogKind = LocalizeFileResultKind(evt.Status),
            LogMessage = evt.Message ?? evt.SourceFile ?? "文件处理完成",
        };
    }

    // The native backend reports machine-readable status values.  Showing them
    // verbatim would put "anomaly"/"normal"/"skipped" inside an otherwise
    // Chinese log column, so known values are mapped and anything else keeps
    // its original text instead of being silently dropped.
    private static string LocalizeFileResultKind(string? status) =>
        status?.Trim().ToLowerInvariant() switch
        {
            null or "" => "文件",
            "anomaly" => "异常",
            "normal" => "正常",
            "skipped" => "跳过",
            "error" => "错误",
            _ => status!,
        };

    private static RunEventAction BuildFileProgress(DetectionBackendEvent evt)
    {
        var progressPercent = Math.Clamp((evt.Percent ?? 0) * 100, 0, 100);
        return new RunEventAction
        {
            ProcessedFiles = evt.ProcessedFiles,
            TotalFiles = evt.TotalFiles,
            ProgressPercent = progressPercent,
            CurrentFileText = evt.RelativePath ?? evt.SourceFile ?? "处理中...",
            StatusText = RunStatusText.Running,
            TaskbarKind = TaskbarProgressKind.Normal,
            TaskbarPercent = progressPercent,
            TelemetryPhase = RunTelemetryPhase.Running,
        };
    }

    private static RunEventAction BuildReportWritten(DetectionBackendEvent evt) =>
        new()
        {
            CurrentFileText = "报告已写入",
            TelemetryPhase = RunTelemetryPhase.Completing,
            LogKind = "报告",
            LogMessage = string.IsNullOrWhiteSpace(evt.ReportPath) ? "报告已生成" : evt.ReportPath,
        };

    private static RunEventAction BuildRunCompleted(RunEventState state) =>
        state.TotalFiles == 0
            ? new()
            {
                CurrentFileText = RunStatusText.NoCsvFiles,
                StatusText = RunStatusText.NoCsvFiles,
                StopTelemetry = true,
                TaskbarKind = TaskbarProgressKind.None,
                TaskbarPercent = 0,
                ApplySummary = true,
                TelemetryPhase = RunTelemetryPhase.Empty,
            }
            : new()
            {
                ProgressPercent = 100,
                CurrentFileText = "",
                StatusText = RunStatusText.Completed,
                StopTelemetry = true,
                TaskbarKind = TaskbarProgressKind.Normal,
                TaskbarPercent = 100,
                ApplySummary = true,
                TelemetryPhase = RunTelemetryPhase.Completed,
            };

    private static RunEventAction BuildError(
        DetectionBackendEvent evt,
        RunEventState state)
    {
        var failure = evt.Message ?? evt.ErrorType ?? "检测功能返回错误。";
        return new RunEventAction
        {
            StatusText = RunStatusText.Failed,
            CurrentFileText = RunStatusText.Failed,
            LastFailureText = failure,
            StopTelemetry = true,
            TaskbarKind = TaskbarProgressKind.Error,
            TaskbarPercent = Math.Max(state.ProgressPercent, 100),
            TelemetryPhase = RunTelemetryPhase.Failed,
            LogKind = "错误",
            LogMessage = failure,
            Notification = new DesktopNotificationRequest(
                DesktopNotificationKind.Error,
                RunStatusText.Failed,
                failure),
        };
    }

    private static bool HasFaultResult(RunEventState state) =>
        state.AnomalyRecords > 0
        || state.AnomalyFiles > 0
        || state.SensorOfflineDevices > 0
        || state.SensorFaultRows > 0
        || state.SensorMissingRows > 0;

    private static bool HasIncompleteResult(RunEventState state) =>
        state.SkippedFiles > 0;

    private static int BuildSensorIssueCount(RunEventState state) =>
        state.SensorOfflineDevices
        + state.SensorFaultRows
        + state.SensorMissingRows;
}
