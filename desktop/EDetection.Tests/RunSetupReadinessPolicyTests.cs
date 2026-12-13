using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class RunSetupReadinessPolicyTests
{
    private static RunSetupReadinessState State(
        bool dirty = false,
        bool hasConfig = true,
        bool localInputReady = true,
        bool configReady = true) =>
        new(dirty, hasConfig, localInputReady, configReady);

    [Fact]
    public void DirtySettingsMakeTheAutoSaveHintVisible()
    {
        var state = State(dirty: true);

        Assert.True(RunSetupReadinessPolicy.ShouldShow(state));
        Assert.Equal("检测设置将自动保存", RunSetupReadinessPolicy.ResolveText(state));
    }

    [Fact]
    public void CompletedAndRunningStatesDoNotRepeatTheTopStatusBand()
    {
        // Run states live in the top band.  The left pane must stay hidden
        // after a successful run, with or without a report.
        var ready = State();

        Assert.False(RunSetupReadinessPolicy.ShouldShow(ready));
    }

    [Fact]
    public void MissingInputDirectoryIsVisibleAndAskedFor()
    {
        var state = State(localInputReady: false);

        Assert.True(RunSetupReadinessPolicy.ShouldShow(state));
        Assert.Equal("请选择输入目录", RunSetupReadinessPolicy.ResolveText(state));
    }

    [Fact]
    public void MissingOrInvalidConfigIsVisibleAndExplained()
    {
        var missing = State(hasConfig: false);
        var invalid = State(configReady: false);

        Assert.True(RunSetupReadinessPolicy.ShouldShow(missing));
        Assert.Equal("需要确认检测设置", RunSetupReadinessPolicy.ResolveText(missing));
        Assert.True(RunSetupReadinessPolicy.ShouldShow(invalid));
        Assert.Equal("确认检测设置", RunSetupReadinessPolicy.ResolveText(invalid));
    }
}
