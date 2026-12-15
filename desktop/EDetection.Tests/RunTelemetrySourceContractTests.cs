using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class RunTelemetrySourceContractTests
{
    [Fact]
    public void TelemetrySourcesNoLongerPromiseARemainingTimeOrAPlaceholderSpeed()
    {
        var sources = new[]
        {
            "desktop/EDetection.Desktop.Core/Models/RunTelemetrySnapshot.cs",
            "desktop/EDetection.Desktop.Core/Services/RunTelemetryService.cs",
            "desktop/EDetection.Desktop/ViewModels/RunTelemetryViewModel.cs",
            "desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml",
            "desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs",
        };

        foreach (var source in sources)
        {
            var text = ReadSource(source);
            Assert.DoesNotContain("RemainingText", text);
            Assert.DoesNotContain("剩余", text);
            Assert.DoesNotContain("等待检测进度", text);
            Assert.DoesNotContain("等待文件事件", text);
            Assert.DoesNotContain("计算中", text);
        }
    }

    [Fact]
    public void WorkbenchTelemetryUsesAStableTwoByTwoGrid()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        // Progress, speed and elapsed used to share a row that collapsed the
        // third value into a second row on narrow panes.  The final
        // performance card now keeps one stable 2x2 frame and never reflows.
        Assert.DoesNotContain("TelemetryColumn2", xaml);
        Assert.DoesNotContain("RunTelemetryStatsGrid", xaml);
        Assert.DoesNotContain("RunTelemetryCurrentFileText", xaml);
        Assert.DoesNotContain("SetThreeColumnGrid", behind);
        Assert.DoesNotContain("ApplyTelemetryLayout", behind);
        Assert.Contains("x:Name=\"RunTelemetryPanel\"", xaml);
        Assert.Contains("RowSpacing=\"14\"", xaml);
        Assert.Contains("ColumnSpacing=\"8\"", xaml);
        Assert.Contains("x:Name=\"TelemetryColumn0\" Width=\"*\"", xaml);
        Assert.Contains("x:Name=\"TelemetryColumn1\" Width=\"*\"", xaml);
        Assert.Contains("x:Name=\"TelemetryProgressPanel\"", xaml);
        Assert.Contains("x:Name=\"TelemetrySpeedPanel\"", xaml);
        Assert.Contains("x:Name=\"TelemetryElapsedPanel\"", xaml);
        Assert.Contains("x:Name=\"TelemetryProgressGaugePanel\"", xaml);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"RunTelemetryProgressPercentText\"", xaml);
        Assert.Contains("Text=\"{Binding TelemetryProgressPercentText}\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"RunTelemetryProgressBar\"", xaml);
        Assert.DoesNotContain("MinHeight=\"20\"", xaml);
        Assert.Contains("HorizontalAlignment=\"Stretch\"", xaml);
        Assert.DoesNotContain(" Width=\"160\"", xaml);
        Assert.DoesNotContain("StatusProgressVisibility", xaml);
        // Failed/cancelled runs collapse the telemetry card, so the old
        // ProgressBar error/paused bindings were dead and were removed.
        Assert.DoesNotContain("RunTelemetry.ShowError", xaml);
        Assert.DoesNotContain("RunTelemetry.ShowPaused", xaml);

        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        Assert.Contains("public string TelemetryProgressPercentText =>", viewModel);
        Assert.Contains("RunTelemetry.IsIndeterminate ? \"—\" : ProgressText;", viewModel);
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var selectedReportStart = properties.IndexOf(
            "public partial RecentReport? SelectedReport",
            StringComparison.Ordinal);
        Assert.True(selectedReportStart > 0);
        var attributeStart = properties.LastIndexOf(
            "[ObservableProperty]",
            selectedReportStart,
            StringComparison.Ordinal);
        Assert.True(attributeStart > 0);
        var selectedReportAttributes = properties[attributeStart..selectedReportStart];
        Assert.Contains(
            "[NotifyPropertyChangedFor(nameof(TelemetryProgressPercentText))]",
            selectedReportAttributes);
        Assert.Contains("历史报告快照，检测时间未知", viewModel);
    }

    [Fact]
    public void TopStatusBandNoLongerDuplicatesProgressOrTheRunContextLine()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var shellCode = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var runCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunCommands.cs");

        Assert.DoesNotContain("StatusBandProgressBar", shell);
        Assert.DoesNotContain("StatusBandProgressText", shell);
        Assert.DoesNotContain("WorkbenchProgressCountText", shell + viewModel + properties);
        Assert.DoesNotContain("WorkbenchContextText", shell + viewModel + properties + runCommands);
        Assert.DoesNotContain("ActiveRunSummaryText", viewModel + properties + runCommands);
        Assert.DoesNotContain("BuildActiveRunSummaryText", runCommands);
        Assert.DoesNotContain("StatusProgressVisibility", shell + viewModel + properties + runCommands);
        Assert.DoesNotContain("WorkbenchProgressText", shell + viewModel + properties + runCommands);
        Assert.DoesNotContain("IsRunFinished", viewModel);
        Assert.DoesNotContain("x:Name=\"ProgressPanel\"", shell);
        Assert.DoesNotContain("Grid.SetColumn(ProgressPanel", shellCode);
        Assert.DoesNotContain("stackProgress", shellCode);
        Assert.DoesNotContain("StatusLayout.RowDefinitions", shellCode);
        Assert.Contains("x:Name=\"StatusBalanceColumn\"", shell);
        Assert.Contains("x:Name=\"StatusBalanceColumn\" Width=\"0\"", shell);
        Assert.Contains("StatusBalanceColumn.Width = new GridLength(0);", shellCode);
        Assert.Contains("StatusBalanceColumn.Width = showPoetry", shellCode);
        Assert.Contains("StatusPoetryColumn.Width = new GridLength(0);", shellCode);
        Assert.Contains("Grid.SetColumn(PoetryPanel, 1);", shellCode);
        Assert.Contains("StatusTextPanel.Visibility = showPoetry && ViewModel?.IsRunning == true", shellCode);
        Assert.Contains("ViewModel?.RotatePoetryForPageChange();", shellCode);
        Assert.DoesNotContain("\"汇总中\"", viewModel);
    }

    [Fact]
    public void RunTelemetryHasATimerBatchingAndADisplayHold()
    {
        var telemetry = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunTelemetry.cs");
        var runCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunCommands.cs");
        var lifecycle = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.ShellLifecycle.cs");

        Assert.Contains("RunTelemetryTimerMilliseconds = 250", telemetry);
        Assert.Contains("RunEventFlushMilliseconds = 90", telemetry);
        Assert.Contains("QueueFileEvent", telemetry);
        Assert.Contains("RunDisplayTimingPolicy.RemainingHold", telemetry);
        Assert.Contains("QueueRunStartSettingsSave", runCommands);
        var runStartBlock = Regex.Match(
            runCommands,
            @"_runCts = new CancellationTokenSource\(\);[\s\S]{0,120}").Value;
        Assert.DoesNotContain("SaveSettings();", runStartBlock);
        Assert.Contains("DisposeRunTelemetryTimers();", lifecycle);
        Assert.Contains("CompleteRunAsync", runCommands);
        Assert.Contains("RunDisplayTimingPolicy.ShouldHoldCompletion", telemetry);
        Assert.Contains("captureCompletedAt: false", telemetry);
        Assert.Contains("ResolveExitFailureText", runCommands);
        Assert.Contains("SetTaskbarProgress(TaskbarProgressKind.None, 0);", runCommands);
        var templateCheckStart = runCommands.IndexOf(
            "TryValidateReportFileNameTemplateForRun",
            StringComparison.Ordinal);
        var requestStart = runCommands.IndexOf(
            "var configPath = EnsureEffectiveConfigPath();",
            templateCheckStart,
            StringComparison.Ordinal);
        Assert.True(templateCheckStart >= 0 && requestStart > templateCheckStart);
        var templateFailure = runCommands[templateCheckStart..requestStart];
        Assert.Contains("ResetRunState();", templateFailure);
        Assert.Contains("SetTaskbarProgress(TaskbarProgressKind.None, 0);", templateFailure);
        Assert.Contains("StatusText = RunStatusText.Blocked;", templateFailure);
    }

    [Fact]
    public void CompletionSmokeNoLongerLooksForTheRemovedRemainingColumn()
    {
        var smoke = ReadSource("desktop/scripts/Test-DesktopRunCompletionSmoke.ps1");

        Assert.DoesNotContain("remainingLabel", smoke);
        Assert.DoesNotContain("RemainingLabel", smoke);
        Assert.DoesNotContain("RunTelemetryCurrentFileText", smoke);
        Assert.Contains("SawPreparingFrame", smoke);
        Assert.Contains("SawCompletingFrame", smoke);
        Assert.Contains("SawRunningFrame", smoke);
        Assert.Contains("FinalTopStatusText", smoke);
        Assert.Contains("TelemetryCollapsed", smoke);
        Assert.Contains("CompletionButtons", smoke);
        Assert.Contains("CopyCompletionSummaryButton", smoke);

        // The completed frame must keep the 2x2 telemetry readable and must
        // prove the top band no longer duplicates progress or the run context.
        Assert.Contains("RunTelemetryProgressPercentText", smoke);
        Assert.Contains("FinalProgressPercentText", smoke);
        Assert.Contains("\"100%\"", smoke);
        Assert.Contains("StatusBandProgressBar", smoke);
        Assert.Contains("StatusBandProgressText", smoke);
        Assert.Contains("最新运行结果 · 未生成报告", smoke);
        Assert.Contains("Telemetry 2x2", smoke);
        Assert.Contains("TopBandConvergenceChecked", smoke);
        Assert.Contains("RunningProgressVisible", smoke);
        Assert.Contains("RunningStatusTextWidthDip", smoke);
        Assert.Contains("the folded poem column still consumes space", smoke);
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
