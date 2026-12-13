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
    public void WorkbenchTelemetryUsesThreeColumnsAndCollapsesElapsedBelowItsSiblings()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        Assert.DoesNotContain("TelemetryColumn3", xaml);
        Assert.DoesNotContain("TelemetryRemainingPanel", xaml);
        Assert.DoesNotContain("x:Name=\"TelemetryColumn3\"", behind);
        Assert.Contains("x:Name=\"TelemetryColumn2\"", xaml);
        Assert.Contains("x:Name=\"TelemetryElapsedPanel\"", xaml);
        Assert.Contains("SetThreeColumnGrid(RunTelemetryStatsGrid", behind);
        Assert.Contains("Place(TelemetryElapsedPanel, compact ? 1 : 0, compact ? 0 : 2, compact ? 2 : 1)", behind);
        Assert.Contains("AutomationProperties.AutomationId=\"RunTelemetryProgressBar\"", xaml);
        Assert.Contains("ShowError=\"{Binding RunTelemetry.ShowError}\"", xaml);
        Assert.Contains("ShowPaused=\"{Binding RunTelemetry.ShowPaused}\"", xaml);
    }

    [Fact]
    public void TopProgressBandUsesTheCountTextAndDoesNotRenderZeroOfZero()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");

        Assert.Contains("Text=\"{Binding WorkbenchProgressCountText}\"", shell);
        Assert.Contains("ShowError=\"{Binding RunTelemetry.ShowError}\"", shell);
        Assert.Contains("ShowPaused=\"{Binding RunTelemetry.ShowPaused}\"", shell);
        Assert.Contains("public string WorkbenchProgressCountText", viewModel);
        Assert.Contains("TotalFiles > 0", viewModel);
        Assert.Contains("ProcessedFiles > 0", viewModel);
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
    }

    [Fact]
    public void CompletionSmokeNoLongerLooksForTheRemovedRemainingColumn()
    {
        var smoke = ReadSource("desktop/scripts/Test-DesktopRunCompletionSmoke.ps1");

        Assert.DoesNotContain("remainingLabel", smoke);
        Assert.DoesNotContain("RemainingLabel", smoke);
        Assert.Contains("SawPreparingFrame", smoke);
        Assert.Contains("SawCompletingFrame", smoke);
        Assert.Contains("SawRunningFrame", smoke);
        Assert.Contains("FinalTopStatusText", smoke);
        Assert.Contains("TelemetryCollapsed", smoke);
        Assert.Contains("CompletionButtons", smoke);
        Assert.Contains("CopyCompletionSummaryButton", smoke);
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
