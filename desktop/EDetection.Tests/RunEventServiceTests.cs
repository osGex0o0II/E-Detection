using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.NativeCore.Models;

namespace EDetection.Tests;

public sealed class RunEventServiceTests
{
    private readonly RunEventService _service = new();

    [Fact]
    public void RunStartedWithNoFilesStaysIndeterminateInsteadOfOneHundredPercent()
    {
        var action = Build("run_started", new DetectionBackendEvent
        {
            EventName = "run_started",
            TotalFiles = 0,
        });

        Assert.Equal(RunTelemetryPhase.Empty, action.TelemetryPhase);
        Assert.Null(action.ProgressPercent);
        Assert.Equal(TaskbarProgressKind.Indeterminate, action.TaskbarKind);
        Assert.Equal("没有可处理的 CSV 文件", action.CurrentFileText);
        Assert.DoesNotContain("100", action.LogMessage);
    }

    [Fact]
    public void RunStartedWithFilesPreparesWithoutAFakePercentage()
    {
        var action = Build("run_started", new DetectionBackendEvent
        {
            EventName = "run_started",
            TotalFiles = 5,
        });

        Assert.Equal(RunTelemetryPhase.Preparing, action.TelemetryPhase);
        Assert.Equal(5, action.TotalFiles);
        Assert.Null(action.ProgressPercent);
        Assert.Equal(TaskbarProgressKind.Indeterminate, action.TaskbarKind);
    }

    [Fact]
    public void FileEventsMoveToRunning()
    {
        var progress = Build("file_progress", new DetectionBackendEvent
        {
            EventName = "file_progress",
            ProcessedFiles = 1,
            TotalFiles = 5,
            Percent = 0.2,
        });
        var result = Build("file_result", new DetectionBackendEvent
        {
            EventName = "file_result",
            ProcessedFiles = 1,
            TotalFiles = 5,
            Status = "normal",
        });

        Assert.Equal(RunTelemetryPhase.Running, progress.TelemetryPhase);
        Assert.Equal(RunTelemetryPhase.Running, result.TelemetryPhase);
    }

    [Fact]
    public void ReportEventsMoveToCompletingWithoutStoppingTheClock()
    {
        var summary = Build("report_summary", new DetectionBackendEvent
        {
            EventName = "report_summary",
        });
        var written = Build("report_written", new DetectionBackendEvent
        {
            EventName = "report_written",
            ReportPath = "report.xlsx",
        });

        Assert.Equal(RunTelemetryPhase.Completing, summary.TelemetryPhase);
        Assert.Equal(RunTelemetryPhase.Completing, written.TelemetryPhase);
        Assert.False(written.StopTelemetry);
    }

    [Fact]
    public void RunCompletedStopsTelemetryAtOneHundredPercent()
    {
        var action = Build("run_completed", new DetectionBackendEvent
        {
            EventName = "run_completed",
        }, totalFiles: 5, processedFiles: 5);

        Assert.Equal(RunTelemetryPhase.Completed, action.TelemetryPhase);
        Assert.True(action.StopTelemetry);
        Assert.Equal(100, action.ProgressPercent);
        Assert.Equal(100, action.TaskbarPercent);
        Assert.Equal("", action.CurrentFileText);
    }

    [Fact]
    public void RunCompletedWithNoFilesIsEmptyAndNotAPass()
    {
        var action = Build("run_completed", new DetectionBackendEvent
        {
            EventName = "run_completed",
        }, totalFiles: 0, processedFiles: 0, progressPercent: 100);

        Assert.Equal(RunTelemetryPhase.Empty, action.TelemetryPhase);
        Assert.Null(action.ProgressPercent);
        Assert.Equal("没有可处理的 CSV 文件", action.CurrentFileText);
        Assert.DoesNotContain("检测成功", _service.BuildRunCompletedLogMessage(BuildState(0, 0)));
        Assert.Equal(
            "没有可处理的 CSV 文件",
            _service.BuildRunCompletedNotification(BuildState(0, 0), null).Title);
    }

    [Fact]
    public void SpecificBackendErrorSurvivesNonZeroExitCodeFallback()
    {
        Assert.Equal(
            "报告写入失败（输出目录：reports）：目录不可写或文件被占用。",
            RunEventService.ResolveExitFailureText(
                "报告写入失败（输出目录：reports）：目录不可写或文件被占用。",
                exitCode: 1));
        Assert.Equal("检测功能退出码: 2", RunEventService.ResolveExitFailureText(null, 2));
        Assert.Equal("检测功能退出码: 1", RunEventService.ResolveExitFailureText("暂无失败", 1));
    }

    [Fact]
    public void ErrorStopsTelemetryAsFailed()
    {
        var action = Build("error", new DetectionBackendEvent
        {
            EventName = "error",
            Message = "boom",
        }, totalFiles: 5, processedFiles: 2);

        Assert.Equal(RunTelemetryPhase.Failed, action.TelemetryPhase);
        Assert.True(action.StopTelemetry);
        Assert.Equal(RunStatusText.Failed, action.StatusText);
        Assert.Equal(RunStatusText.Failed, action.CurrentFileText);
    }

    private RunEventAction Build(
        string eventName,
        DetectionBackendEvent evt,
        int totalFiles = 0,
        int processedFiles = 0,
        double progressPercent = 0) =>
        _service.BuildAction(
            evt,
            BuildState(totalFiles, processedFiles, progressPercent));

    private static RunEventState BuildState(
        int totalFiles,
        int processedFiles,
        double progressPercent = 0) =>
        new(
            totalFiles,
            processedFiles,
            0,
            0,
            0,
            progressPercent,
            0,
            0,
            0,
            0,
            0,
            0);
}
