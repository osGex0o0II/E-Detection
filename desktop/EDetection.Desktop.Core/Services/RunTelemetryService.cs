using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class RunTelemetryService
{
    public RunTelemetrySnapshot Build(
        TimeSpan elapsed,
        bool isRunning,
        int processedFiles,
        int totalFiles,
        double progressPercent,
        RunTelemetryPhase phase)
    {
        var elapsedText = RunDurationFormatter.Format(elapsed);
        var speedText = BuildSpeedText(elapsed, processedFiles, phase);
        var progressDetailText = BuildProgressDetailText(
            phase,
            processedFiles,
            totalFiles,
            progressPercent);

        return new RunTelemetrySnapshot(
            elapsedText,
            speedText,
            progressDetailText,
            IsIndeterminate: phase == RunTelemetryPhase.Preparing
                || (phase == RunTelemetryPhase.Empty && isRunning),
            ShowError: phase == RunTelemetryPhase.Failed,
            ShowPaused: phase == RunTelemetryPhase.Cancelled);
    }

    public RunTelemetrySnapshot InitialSnapshot { get; } = new(
        RunDurationFormatter.Zero,
        "—",
        "准备中",
        IsIndeterminate: true,
        ShowError: false,
        ShowPaused: false);

    public RunTelemetrySnapshot ResetSnapshot { get; } = new(
        RunDurationFormatter.Zero,
        "—",
        "尚未开始",
        IsIndeterminate: false,
        ShowError: false,
        ShowPaused: false);

    private static string BuildSpeedText(
        TimeSpan elapsed,
        int processedFiles,
        RunTelemetryPhase phase)
    {
        if (phase is RunTelemetryPhase.Preparing or RunTelemetryPhase.Empty)
        {
            return "—";
        }

        if (processedFiles <= 0)
        {
            return "—";
        }

        var seconds = Math.Max(elapsed.TotalSeconds, 0.001);
        var speed = processedFiles / seconds;
        return $"{speed:0.0} 文件/秒";
    }

    private static string BuildProgressDetailText(
        RunTelemetryPhase phase,
        int processedFiles,
        int totalFiles,
        double progressPercent) => phase switch
        {
            RunTelemetryPhase.Idle => "尚未开始",
            RunTelemetryPhase.Preparing => "准备中",
            RunTelemetryPhase.Running => BuildRunningDetailText(
                processedFiles,
                totalFiles,
                progressPercent),
            RunTelemetryPhase.Completing => totalFiles > 0
                ? $"正在完成 · 已处理 {processedFiles}/{totalFiles} · 100%"
                : "正在完成",
            RunTelemetryPhase.Completed => totalFiles > 0
                ? $"检测完成 · 已处理 {processedFiles}/{totalFiles} · 100%"
                : "检测完成",
            RunTelemetryPhase.Empty => "没有可处理的 CSV 文件",
            RunTelemetryPhase.Failed => totalFiles > 0
                ? $"检测失败 · 已处理 {processedFiles}/{totalFiles}"
                : "检测失败",
            RunTelemetryPhase.Cancelled => totalFiles > 0
                ? $"检测已取消 · 已处理 {processedFiles}/{totalFiles}"
                : "检测已取消",
            _ => "尚未开始",
        };

    private static string BuildRunningDetailText(
        int processedFiles,
        int totalFiles,
        double progressPercent)
    {
        if (totalFiles > 0)
        {
            var percent = Math.Clamp(progressPercent, 0, 100);
            return $"已处理 {processedFiles}/{totalFiles} · {percent:0}%";
        }

        return processedFiles > 0
            ? $"已处理 {processedFiles} 个文件"
            : "处理中";
    }
}
