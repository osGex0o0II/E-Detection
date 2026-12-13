using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class RunTelemetryServiceTests
{
    private readonly RunTelemetryService _service = new();

    [Fact]
    public void InitialSnapshotPreparesWithoutInventingWork()
    {
        var snapshot = _service.InitialSnapshot;

        Assert.Equal("0毫秒", snapshot.ElapsedText);
        Assert.Equal("—", snapshot.SpeedText);
        Assert.Equal("准备中", snapshot.ProgressDetailText);
        Assert.True(snapshot.IsIndeterminate);
        Assert.False(snapshot.ShowError);
        Assert.False(snapshot.ShowPaused);
    }

    [Fact]
    public void ResetSnapshotIsIdleAndStartsAtZero()
    {
        var snapshot = _service.ResetSnapshot;

        Assert.Equal("0毫秒", snapshot.ElapsedText);
        Assert.Equal("—", snapshot.SpeedText);
        Assert.Equal("尚未开始", snapshot.ProgressDetailText);
        Assert.False(snapshot.IsIndeterminate);
    }

    [Fact]
    public void PreparingShowsThePhaseAndKeepsTheElapsedClock()
    {
        var snapshot = Build(
            RunTelemetryPhase.Preparing,
            elapsedMilliseconds: 1000,
            processedFiles: 0,
            totalFiles: 12,
            progressPercent: 0);

        Assert.Equal("1秒", snapshot.ElapsedText);
        Assert.Equal("—", snapshot.SpeedText);
        Assert.Equal("准备中", snapshot.ProgressDetailText);
        Assert.True(snapshot.IsIndeterminate);
    }

    [Fact]
    public void RunningShowsCountsPercentAndSpeed()
    {
        var snapshot = Build(
            RunTelemetryPhase.Running,
            elapsedMilliseconds: 2000,
            processedFiles: 3,
            totalFiles: 10,
            progressPercent: 30);

        Assert.Equal("已处理 3/10 · 30%", snapshot.ProgressDetailText);
        Assert.Contains("文件/秒", snapshot.SpeedText);
        Assert.False(snapshot.IsIndeterminate);
    }

    [Fact]
    public void CompletingShowsCountsAndLeavesThePercentageToTheGauge()
    {
        var snapshot = Build(
            RunTelemetryPhase.Completing,
            elapsedMilliseconds: 1800,
            processedFiles: 10,
            totalFiles: 10,
            progressPercent: 92);

        Assert.Equal("2秒", snapshot.ElapsedText);
        Assert.Equal("已处理 10/10", snapshot.ProgressDetailText);
        Assert.DoesNotContain("100%", snapshot.ProgressDetailText);
        Assert.DoesNotContain("检测完成", snapshot.ProgressDetailText);
    }

    [Fact]
    public void CompletedKeepsTheRealElapsedTimeAndCountsWithoutRepeatingTheTopStatus()
    {
        var snapshot = Build(
            RunTelemetryPhase.Completed,
            elapsedMilliseconds: 2600,
            processedFiles: 10,
            totalFiles: 10,
            progressPercent: 100);

        Assert.Equal("3秒", snapshot.ElapsedText);
        Assert.Equal("已处理 10/10", snapshot.ProgressDetailText);
        Assert.DoesNotContain("100%", snapshot.ProgressDetailText);
        Assert.DoesNotContain("检测完成", snapshot.ProgressDetailText);
        Assert.False(snapshot.IsIndeterminate);
    }

    [Fact]
    public void EmptyNeverShowsOneHundredPercentOrASpeed()
    {
        var running = Build(
            RunTelemetryPhase.Empty,
            elapsedMilliseconds: 1200,
            processedFiles: 0,
            totalFiles: 0,
            progressPercent: 0,
            isRunning: true);
        var completed = Build(
            RunTelemetryPhase.Empty,
            elapsedMilliseconds: 1200,
            processedFiles: 0,
            totalFiles: 0,
            progressPercent: 0,
            isRunning: false);

        Assert.Equal("没有可处理的 CSV 文件", running.ProgressDetailText);
        Assert.Equal("—", running.SpeedText);
        Assert.DoesNotContain("100", running.ProgressDetailText);
        Assert.True(running.IsIndeterminate);
        Assert.False(completed.IsIndeterminate);
    }

    [Fact]
    public void FailedShowsTheErrorFlagAndRetainedProgress()
    {
        var snapshot = Build(
            RunTelemetryPhase.Failed,
            elapsedMilliseconds: 1400,
            processedFiles: 2,
            totalFiles: 10,
            progressPercent: 20);

        Assert.Equal("检测失败 · 已处理 2/10", snapshot.ProgressDetailText);
        Assert.Equal("1秒", snapshot.ElapsedText);
        Assert.True(snapshot.ShowError);
        Assert.False(snapshot.ShowPaused);
    }

    [Fact]
    public void CancelledShowsThePausedFlagAndRetainedProgress()
    {
        var snapshot = Build(
            RunTelemetryPhase.Cancelled,
            elapsedMilliseconds: 1400,
            processedFiles: 2,
            totalFiles: 10,
            progressPercent: 20);

        Assert.Equal("检测已取消 · 已处理 2/10", snapshot.ProgressDetailText);
        Assert.True(snapshot.ShowPaused);
        Assert.False(snapshot.ShowError);
    }

    [Theory]
    [InlineData(RunTelemetryPhase.Running, RunTelemetryPhase.Preparing, RunTelemetryPhase.Running)]
    [InlineData(RunTelemetryPhase.Completing, RunTelemetryPhase.Running, RunTelemetryPhase.Completing)]
    [InlineData(RunTelemetryPhase.Completed, RunTelemetryPhase.Running, RunTelemetryPhase.Completed)]
    [InlineData(RunTelemetryPhase.Completed, RunTelemetryPhase.Failed, RunTelemetryPhase.Completed)]
    [InlineData(RunTelemetryPhase.Empty, RunTelemetryPhase.Running, RunTelemetryPhase.Empty)]
    [InlineData(RunTelemetryPhase.Failed, RunTelemetryPhase.Cancelled, RunTelemetryPhase.Failed)]
    [InlineData(RunTelemetryPhase.Completing, RunTelemetryPhase.Completed, RunTelemetryPhase.Completed)]
    [InlineData(RunTelemetryPhase.Preparing, RunTelemetryPhase.Running, RunTelemetryPhase.Running)]
    public void PhasesOnlyAdvance(
        RunTelemetryPhase current,
        RunTelemetryPhase incoming,
        RunTelemetryPhase expected)
    {
        Assert.Equal(expected, RunTelemetryPhasePolicy.Advance(current, incoming));
    }

    private RunTelemetrySnapshot Build(
        RunTelemetryPhase phase,
        double elapsedMilliseconds,
        int processedFiles,
        int totalFiles,
        double progressPercent,
        bool isRunning = true) =>
        _service.Build(
            TimeSpan.FromMilliseconds(elapsedMilliseconds),
            isRunning,
            processedFiles,
            totalFiles,
            progressPercent,
            phase);
}
