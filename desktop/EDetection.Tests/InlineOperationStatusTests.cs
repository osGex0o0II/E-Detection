using EDetection.Desktop.Models;

namespace EDetection.Tests;

public sealed class InlineOperationStatusTests
{
    [Fact]
    public void Run_ExposesBusyStateAndText()
    {
        var status = new InlineOperationStatus();

        status.Run("正在检查更新…");

        Assert.Equal(InlineOperationState.Running, status.State);
        Assert.True(status.IsBusy);
        Assert.Equal("正在检查更新…", status.Text);
    }

    [Fact]
    public void Succeed_ClearsBusyStateAndKeepsResultText()
    {
        var status = new InlineOperationStatus();
        status.Run("正在检查更新…");

        status.Succeed("已是最新版本");

        Assert.Equal(InlineOperationState.Success, status.State);
        Assert.False(status.IsBusy);
        Assert.Equal("已是最新版本", status.Text);
    }

    [Fact]
    public void Fail_ThenReset_ReturnsToIdle()
    {
        var status = new InlineOperationStatus();
        status.Fail("连接测试失败");

        Assert.Equal(InlineOperationState.Failure, status.State);
        Assert.False(status.IsBusy);
        Assert.Equal("连接测试失败", status.Text);

        status.Reset();

        Assert.Equal(InlineOperationState.Idle, status.State);
        Assert.Equal("", status.Text);
    }

    [Fact]
    public void Reset_CanKeepAnIdleHintVisible()
    {
        var status = new InlineOperationStatus();

        status.Reset("尚未检测");

        Assert.Equal(InlineOperationState.Idle, status.State);
        Assert.False(status.IsBusy);
        Assert.Equal("尚未检测", status.Text);
    }

    [Fact]
    public void StateChange_RaisesPropertyChangedForAllBindings()
    {
        var status = new InlineOperationStatus();
        var changed = new List<string?>();
        status.PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        status.Run("进行中");

        Assert.Contains(nameof(InlineOperationStatus.State), changed);
        Assert.Contains(nameof(InlineOperationStatus.IsBusy), changed);
        Assert.Contains(nameof(InlineOperationStatus.Text), changed);
    }
}
