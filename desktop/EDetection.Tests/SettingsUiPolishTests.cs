namespace EDetection.Tests;

/// <summary>
/// Source contracts for the remaining small UI-state fixes that do not have a
/// pure policy type of their own.  Keeping them here makes the intended copy,
/// focusability and event wiring explicit without launching WinUI.
/// </summary>
public sealed class SettingsUiPolishTests
{
    [Fact]
    public void InlineOperationRowsStartWithAConcreteIdleMessage()
    {
        var main = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var push = ReadSource("desktop/EDetection.Desktop/ViewModels/PushChannelItemViewModel.cs");

        Assert.Contains("LlmConnectionStatus.Reset(\"尚未测试连接\");", main);
        Assert.Contains("UpdateCheckStatus.Reset(\"尚未检查更新\");", main);
        Assert.Contains("TestStatus.Reset(\"尚未测试推送\");", push);
    }

    [Fact]
    public void KeylessPresetHidesTheContradictorySavedKeyStatus()
    {
        var assistant = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Assistant.cs");
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");

        Assert.Contains("LlmApiKeyStatusVisibility =>", assistant);
        Assert.Contains("IsCurrentLlmPresetKeyless ? Visibility.Collapsed : Visibility.Visible", assistant);
        Assert.Contains("Visibility=\"{Binding LlmApiKeyStatusVisibility}\"", xaml);
        Assert.Contains("Visibility=\"{Binding LlmApiKeyHintVisibility}\"", xaml);
        Assert.Contains("Text=\"此服务不需要密钥\"", xaml);
    }

    [Fact]
    public void SettingsExpandersRefreshLayoutAfterOpening()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");

        Assert.True(
            CountOccurrences(xaml, "Expanded=\"SettingsExpander_Expanded\"") >= 2,
            "Poetry and assistant SettingsExpanders must refresh card padding after opening.");
        Assert.Contains("private void SettingsExpander_Expanded(object? sender, EventArgs args)", navigation);
        Assert.Contains("QueueResponsiveLayoutRefresh(element);", navigation);
        Assert.Contains("SettingsExpander_Expanding", navigation);
    }

    [Fact]
    public void AboutSearchTargetsAreKeyboardFocusable()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");

        foreach (var id in new[]
                 {
                     "AboutOsText",
                     "AboutCpuText",
                     "AboutMemoryText",
                     "AboutInstallModeText",
                 })
        {
            var block = ExtractAutomationElement(xaml, id);
            Assert.Contains("IsTabStop=\"True\"", block);
            Assert.Contains("TabIndex=\"-1\"", block);
            Assert.Contains("AutomationProperties.Name=", block);
        }

        var technical = ExtractElement(xaml, "AboutTechnicalInfoSection");
        Assert.Contains("IsTabStop=\"True\"", technical);
        Assert.Contains("TabIndex=\"-1\"", technical);
        Assert.Contains("AutomationProperties.Name=\"技术信息\"", technical);
        Assert.Contains("private static bool TryFocus(UIElement element)", navigation);
        Assert.Contains("root is UIElement rootElement", navigation);
        Assert.Contains(
            "new(\"技术信息\", \"关于\", \"技术 构建 版本 运行时 架构 提交 commit\", \"AboutSection\", TargetName: \"AboutTechnicalInfoSection\")",
            search,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PushChannelsFocusTheNewRowAndExplainTheLimit()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");
        var code = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.PushChannels.cs");

        Assert.Contains("ToolTipService.ToolTip=\"{Binding AddPushChannelToolTip}\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"PushChannelLimitHint\"", xaml);
        Assert.Contains("Text=\"{Binding PushChannelLimitText}\"", xaml);
        Assert.Contains("StartBringIntoView();", code);
        Assert.Contains("nameBox?.Focus(FocusState.Programmatic);", code);
        Assert.Contains("PushChannelLimitVisibility =>", viewModel);
        Assert.Contains("AddPushChannelToolTip =>", viewModel);
    }

    [Fact]
    public void AboutLoadingRingHonoursReducedMotion()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var code = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml.cs");

        Assert.Contains("x:Name=\"AboutLoadingRing\"", xaml);
        Assert.Contains("正在读取系统信息…", xaml);
        Assert.Contains("MotionSettings", code);
        Assert.Contains("AboutLoadingRing.IsActive = _motionSettings.AnimationsEnabled;", code);
    }

    [Fact]
    public void WorkbenchTerminalStatesDoNotClaimTheyAreStillWaiting()
    {
        var main = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var runCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunCommands.cs");
        var accessibility = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Accessibility.cs");

        // The status band is a single line now; the removed context line was
        // the only place that said "等待检测任务" after a terminal state.
        Assert.DoesNotContain("WorkbenchContextText", main);
        Assert.DoesNotContain("等待检测任务", main);
        Assert.Contains("string.IsNullOrWhiteSpace(CurrentFileText)", main);
        Assert.Contains("? \"准备中\"", main);
        Assert.Contains("StatusText == RunStatusText.Completed", main);
        Assert.Contains("RunStatusText.Cancelled", runCommands);
        Assert.Contains("RunStatusText.Completed", accessibility);
        Assert.DoesNotContain("\"待开始\"", main);
    }

    [Fact]
    public void PickerFailureRestartsTheSettingsFeedbackTimer()
    {
        var picker = ReadSource("desktop/EDetection.Desktop/Views/PickerFailureFeedback.cs");

        Assert.Contains("viewModel.SettingsFeedbackVersion++;", picker);
        Assert.Contains("viewModel.IsSettingsFeedbackOpen = true;", picker);
    }

    [Fact]
    public void TrayAndWorkbenchToastNavigateToTheWorkbench()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");

        Assert.Contains("ShowFromTray();", window);
        Assert.True(
            CountOccurrences(window, "Shell.ShowWorkbench();") >= 2,
            "Both the tray restore and the workbench toast action must land on the workbench.");
        Assert.Contains("DesktopNotificationActivation.OpenWorkbenchAction", window);
    }

    [Fact]
    public void RuntimeLogsAndDetailPreviewExplainEmptyAndLimitedStates()
    {
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var logs = ReadSource("desktop/EDetection.Desktop/ViewModels/RuntimeLogViewModel.cs");
        var accessibility = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Accessibility.cs");

        Assert.Contains("AutomationProperties.AutomationId=\"RuntimeLogEmptyState\"", workbench);
        Assert.Contains("Text=\"暂无运行记录\"", workbench);
        Assert.Contains("Text=\"完成检测后显示日志\"", workbench);
        Assert.Contains("public Visibility EmptyVisibility =>", logs);
        Assert.Contains("筛选后 {groupCount} 组 · 共 {totalCount} 条", accessibility);
        Assert.Contains("明细预览上限 {DetailPreviewTransferLimit}", accessibility);
    }

    private static string ExtractAutomationElement(string xaml, string automationId)
    {
        var marker = $"AutomationProperties.AutomationId=\"{automationId}\"";
        var idIndex = xaml.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(idIndex >= 0, $"Could not find {automationId}.");
        var start = xaml.LastIndexOf("<TextBlock", idIndex, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Could not find the TextBlock for {automationId}.");
        var end = xaml.IndexOf("/>", idIndex, StringComparison.Ordinal);
        Assert.True(end > idIndex, $"Could not find the end of {automationId}.");
        return xaml[start..(end + 2)];
    }

    private static string ExtractElement(string xaml, string name)
    {
        var start = xaml.IndexOf($"x:Name=\"{name}\"", StringComparison.Ordinal);
        Assert.True(start >= 0, $"Could not find {name}.");
        var end = xaml.IndexOf("/>", start, StringComparison.Ordinal);
        Assert.True(end > start, $"Could not find the end of {name}.");
        return xaml[start..(end + 2)];
    }

    private static int CountOccurrences(string haystack, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = haystack.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(
                    directory.FullName,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
