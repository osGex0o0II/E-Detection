namespace EDetection.Tests;

public sealed class WorkbenchInformationArchitectureTests
{
    [Fact]
    public void TrayCommandsAreWiredToTheMainWindow()
    {
        var tray = ReadSource("desktop/EDetection.Desktop.Core/Services/TrayIconService.cs");
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        foreach (var label in new[] { "开始检测", "取消检测", "打开最新报告", "打开选中报告", "ResolveCurrentIconHandle" })
            Assert.Contains(label, tray);
        foreach (var action in new[] { "StartRequested", "CancelRequested", "OpenReportRequested" })
        {
            Assert.Contains(action, tray);
            Assert.Contains($"_trayIcon.{action} +=", window);
        }
        foreach (var token in new[] { "ViewModel.StartCommand", "ViewModel.CancelCommand", "ViewModel.OpenCurrentReportCommand", "running.ico", "UpdateWindowIcon", "UpdateTrayCommands" })
            Assert.Contains(token, window);
    }

    [Fact]
    public void HighRiskListAlwaysShowsTheFullReport()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        Assert.Contains("ItemsSource=\"{Binding WorkbenchHighRiskDevices}\"", xaml);
        Assert.DoesNotContain("RiskToggle", xaml);
        Assert.DoesNotContain("ToggleRiskDevicesCommand", xaml);
    }

    [Fact]
    public void CompletionAndReportCardsOnlyKeepTheTwoPrimaryActions()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        Assert.Contains("x:Name=\"CompletionButtonPanel\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"CopyCompletionSummaryButton\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"OpenCompletionReportButton\"", xaml);
        Assert.DoesNotContain("OpenCurrentReportFolderCommand", xaml);
        Assert.DoesNotContain("CopyCurrentReportPathCommand", xaml);
        Assert.DoesNotContain("OpenFirstAnomalySourceCommand", xaml);
        Assert.DoesNotContain("OpenSelectedReportFolderCommand", xaml);
        Assert.DoesNotContain("CopyRunDiagnosticsCommand", xaml);
        Assert.DoesNotContain("Text=\"所在目录\"", xaml);
        Assert.DoesNotContain("定位首个异常", xaml);
        Assert.DoesNotContain("复制报告位置", xaml);
        Assert.DoesNotContain("复制状态详情", xaml);
    }

    [Fact]
    public void DetailToolbarAndListUseOneFilterActionAndGroupedRows()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        Assert.Contains("x:Name=\"ClearDetailFiltersButton\"", xaml);
        Assert.DoesNotContain("MenuFlyout", xaml);
        Assert.DoesNotContain("OpenSelectedDetailSourceCommand", xaml);
        Assert.DoesNotContain("CopySelectedDetailCommand", xaml);
        Assert.DoesNotContain("DetailActionsFlyout_Opening", behind);
        Assert.Contains("ItemsSource=\"{Binding WorkbenchFilteredDetailGroups}\"", xaml);
        Assert.Contains("Text=\"{Binding TimeAndCountText}\"", xaml);
        Assert.DoesNotContain("ItemsSource=\"{Binding WorkbenchFilteredDetailPreview}\"", xaml);
        Assert.DoesNotContain("SelectedDetail", xaml + behind);
    }

    [Fact]
    public void SingleTopStatusOwnsEveryRunPhase()
    {
        var main = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var accessibility = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Accessibility.cs");
        var runEvent = ReadSource("desktop/EDetection.Desktop.Core/Services/RunEventService.cs");
        var policy = ReadSource("desktop/EDetection.Desktop.Core/Services/RunSetupReadinessPolicy.cs");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        // The top band is the only run status.  The old header percentage and
        // its visibility gate are gone; the telemetry gauge owns the number
        // and shows a dash while the phase has no reliable percentage.
        Assert.DoesNotContain("StatusProgressVisibility", main + workbench);
        Assert.DoesNotContain("WorkbenchProgressText", main + workbench);
        Assert.DoesNotContain("IsRunFinished", main);
        Assert.Contains("public string TelemetryProgressPercentText =>", main);
        Assert.Contains("RunTelemetry.IsIndeterminate ? \"—\" : ProgressText;", main);
        Assert.Contains("SelectedReport is null && (IsRunning || ShouldShowCompletionActions)", main);
        Assert.Contains("StatusText == RunStatusText.Completed", main);
        Assert.DoesNotContain("CompletionActionTitleText", accessibility);
        Assert.DoesNotContain("CompletionActionBodyText", accessibility);
        Assert.DoesNotContain("检测完成，发现", accessibility);
        Assert.DoesNotContain("返回 RunStatusText.Completed", policy);
        Assert.DoesNotContain("RunStatusText.Completed", policy);
        Assert.Contains("StatusText = RunStatusText.Running", runEvent);
        Assert.Contains("StatusText = RunStatusText.NoCsvFiles", runEvent);
    }

    [Fact]
    public void TopStatusBandUsesACompletionIconAndDetectionTimeWithoutHistoryBadge()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var main = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var presentation = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunPresentation.cs");
        var recentReport = ReadSource("desktop/EDetection.Desktop.Core/Models/RecentReport.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs")
            .Replace("\r\n", "\n");

        Assert.Contains("AutomationProperties.AutomationId=\"StatusBandStatusIcon\"", shell);
        Assert.Contains("Glyph=\"&#xE73E;\"", shell);
        Assert.Contains("Visibility=\"{Binding WorkbenchStatusIconVisibility}\"", shell);
        Assert.Contains("AutomationProperties.Name=\"{Binding WorkbenchStatusAccessibilityText}\"", shell);
        Assert.Contains("ToolTipService.ToolTip=\"{Binding WorkbenchStatusToolTipText}\"", shell);
        Assert.Contains("report.DetectionTimeText", main);
        Assert.Contains("历史报告快照，检测时间", main);
        Assert.DoesNotContain("? \"历史报告\"", main);
        Assert.Contains("检测完成，检测时间", main);
        Assert.Contains("CaptureRunCompletedAt()", presentation);
        Assert.Contains("DetectionTimeText", recentReport);
        Assert.DoesNotContain("ToolTipService.ToolTip=\"{Binding WorkbenchStatusText}\"", shell);
        Assert.Contains(
            "WorkbenchStatusToolTipText))]\n    [NotifyPropertyChangedFor(nameof(WorkbenchStatusText))]",
            properties);
    }

    [Fact]
    public void LocationTextNeverUsesTheNativeRootSlashFormat()
    {
        var detailModel = ReadSource("desktop/EDetection.NativeCore/Models/ReportDetailPreview.cs");
        var deviceModel = ReadSource("desktop/EDetection.NativeCore/Models/ReportDeviceSummary.cs");
        var formatter = ReadSource("desktop/EDetection.NativeCore/Services/LocationDisplayFormatter.cs");

        Assert.DoesNotContain("string.Join(\" / \", parts)", detailModel);
        Assert.Contains("FormatBusinessDevice", detailModel);
        Assert.Contains("LocationDisplayFormatter.FormatDevice(Transformer)", deviceModel);
        Assert.Contains("BusinessLocation", deviceModel);
        Assert.DoesNotContain("DevicePath}", deviceModel);
        Assert.Contains("TopLevelSuffix", formatter);
        Assert.Contains("FormatRelativeDirectory", formatter);
        Assert.Contains("FormatBusinessLocation", formatter);
    }

    [Fact]
    public void OpenReportFailureFallsBackToExplorerSelection()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.ReportHistoryCommands.cs");

        Assert.Contains("OpenReportWithFallback(WorkbenchReportPath)", commands);
        Assert.Contains("TryOpenPath(path)", commands);
        Assert.Contains("TryOpenContainingFolder(path)", commands);
        Assert.Contains("已在资源管理器中选中该文件", commands);
        Assert.Contains("private void ShowWorkbenchFeedback(string message)", commands);
    }

    [Fact]
    public void TelemetryProgressPercentTextNotifiesWhenSelectedReportChanges()
    {
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs")
            .Replace("\r\n", "\n");
        var marker = "public partial RecentReport? SelectedReport";
        var end = properties.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(end > 0);
        var start = properties.LastIndexOf("[ObservableProperty]", end, StringComparison.Ordinal);
        Assert.True(start > 0);
        var attributes = properties[start..end];
        Assert.Contains("[NotifyPropertyChangedFor(nameof(TelemetryProgressPercentText))]", attributes);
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
