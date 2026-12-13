using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class RunSetupReadinessPolicyTests
{
    private static RunSetupReadinessState State(
        bool running = false,
        bool dirty = false,
        bool hasConfig = true,
        string status = "",
        string reportPath = "",
        bool localInputReady = true,
        bool configReady = true) =>
        new(running, dirty, hasConfig, status, reportPath, localInputReady, configReady);

    [Fact]
    public void DirtySettingsMakeTheAutoSaveHintVisible()
    {
        var state = State(dirty: true);

        Assert.True(RunSetupReadinessPolicy.ShouldShow(state));
        Assert.Equal("检测设置将自动保存", RunSetupReadinessPolicy.ResolveText(state));
    }

    [Fact]
    public void CompletedRunWithoutAReportStillShowsCompleted()
    {
        // WriteReport=false leaves ReportPath empty; the completed status
        // must win over the "准备开始检测" fallback.
        var state = State(
            status: RunStatusText.Completed,
            reportPath: "");

        Assert.True(RunSetupReadinessPolicy.ShouldShow(state));
        Assert.Equal(RunStatusText.Completed, RunSetupReadinessPolicy.ResolveText(state));
    }

    [Fact]
    public void CompletedRunWithAReportAlsoShowsCompleted()
    {
        var state = State(
            status: RunStatusText.Completed,
            reportPath: @"C:\reports\result.xlsx");

        Assert.Equal(RunStatusText.Completed, RunSetupReadinessPolicy.ResolveText(state));
    }

    [Fact]
    public void ReadyStateHidesTheHint()
    {
        var state = State();

        Assert.False(RunSetupReadinessPolicy.ShouldShow(state));
        Assert.Equal("准备开始检测", RunSetupReadinessPolicy.ResolveText(state));
    }

    [Fact]
    public void MissingInputDirectoryIsVisibleAndAskedFor()
    {
        var state = State(localInputReady: false);

        Assert.True(RunSetupReadinessPolicy.ShouldShow(state));
        Assert.Equal("请选择输入目录", RunSetupReadinessPolicy.ResolveText(state));
    }

    [Fact]
    public void FailureAndBlockedStatesStayVisibleAndExplainThemselves()
    {
        var failed = State(status: RunStatusText.Failed);
        var blocked = State(status: RunStatusText.Blocked);

        Assert.True(RunSetupReadinessPolicy.ShouldShow(failed));
        Assert.Equal("检测未完成", RunSetupReadinessPolicy.ResolveText(failed));
        Assert.True(RunSetupReadinessPolicy.ShouldShow(blocked));
        Assert.Equal("需要处理后再开始", RunSetupReadinessPolicy.ResolveText(blocked));
    }
}
