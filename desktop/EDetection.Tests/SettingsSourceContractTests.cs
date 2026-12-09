using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class SettingsSourceContractTests
{
    [Fact]
    public void SearchEntries_MatchNavigationCategories()
    {
        var source = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["DefaultsSection"] = "检测",
            ["ThresholdsSection"] = "检测",
            ["DetectionRulesSection"] = "检测",
            ["ReportsSection"] = "报告与数据",
            ["LogsSection"] = "报告与数据",
            ["DataCleanupSection"] = "报告与数据",
            ["WindowSection"] = "常规",
            ["AppearanceSection"] = "常规",
            ["NotificationsSection"] = "通知",
            ["LlmSection"] = "智能助手",
            ["UpdatesSection"] = "应用更新",
        };
        var entries = Regex.Matches(source,
            "new\\(\"([^\"\\r\\n]+)\",\\s*\"([^\"\\r\\n]+)\",\\s*\"[^\"\\r\\n]*\",\\s*\"([^\"\\r\\n]+)\"");

        Assert.True(entries.Count >= 30, "Expected a complete settings search index.");
        foreach (Match entry in entries)
        {
            var title = entry.Groups[1].Value;
            var label = entry.Groups[2].Value;
            var section = entry.Groups[3].Value;
            Assert.True(expected.TryGetValue(section, out var category), $"Unknown category for {title}: {section}");
            Assert.Equal(category, label);
        }
    }

    [Fact]
    public void SettingsBindings_DoNotEditActivePathOrKeepStaleAccessibilityNames()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        Assert.Contains("Text=\"{Binding PendingConfigPathDisplay, Mode=TwoWay", xaml);
        Assert.Contains("ToolTipService.ToolTip=\"{Binding PendingConfigPath}\"", xaml);
        Assert.DoesNotContain("Text=\"{Binding ConfigPath, Mode=TwoWay", xaml);
        Assert.Contains("AutomationProperties.Name=\"报告历史上限\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"运行记录上限\"", xaml);
        Assert.Contains("Click=\"LoadDetectionConfig_Click\"", xaml);
        Assert.Contains("Click=\"SaveDetectionConfigAs_Click\"", xaml);
    }

    [Fact]
    public void RunningBannerLockMessageMatchesDisabledThresholdAndRuleEditors()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var rules = ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml");

        Assert.Contains("检测正在运行：检测阈值、检测规则与报告生成设置暂时锁定", settings);
        Assert.Contains(
            "SpinButtonPlacementMode=\"Inline\" ValidationMode=\"InvalidInputOverwritten\" HorizontalAlignment=\"Stretch\" IsEnabled=\"{Binding CanEditRunConfiguration}\"",
            settings);
        Assert.Contains(
            "x:Name=\"MoreThresholdsExpander\" Header=\"更多阈值\" HorizontalAlignment=\"Stretch\" HorizontalContentAlignment=\"Stretch\" Expanding=\"SettingsExpander_Expanding\" IsEnabled=\"{Binding CanEditRunConfiguration}\"",
            settings);
        Assert.Contains(
            "IsOn=\"{Binding CurrentOverloadEnabled, Mode=TwoWay}\" IsEnabled=\"{Binding CanEditRunConfiguration}\"",
            rules);
    }

    [Fact]
    public void BrowsingDetectionConfigOnlyFillsThePendingPath()
    {
        var source = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");
        var browseMethod = Regex.Match(
            source,
            @"private async void BrowseConfigPath_Click.*?\n    }\n",
            RegexOptions.Singleline);

        Assert.True(browseMethod.Success, "BrowseConfigPath_Click was not found.");
        Assert.Contains("ViewModel.PendingConfigPath = file.Path;", browseMethod.Value);
        Assert.DoesNotContain("LoadPendingConfigWithConfirmationAsync", browseMethod.Value);
        Assert.Contains("ReportPendingDetectionConfigSelected", browseMethod.Value);
    }

    [Fact]
    public void SaveAsCopyAndAutomationNamesDescribeTheRealAction()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");

        Assert.Contains("AutomationProperties.Name=\"另存为检测设置\"", xaml);
        Assert.Contains("<TextBlock Text=\"另存为…\" />", xaml);
        Assert.DoesNotContain("导出检测设置", xaml);
        Assert.Contains("检测设置已另存为指定文件。", commands);
    }

    [Fact]
    public void ResetConfirmationNamesTheRealScopeAndSecretsHaveTheirOwnCleanupEntry()
    {
        var actions = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");

        foreach (var scope in new[]
        {
            "检测阈值",
            "检测设置文件路径",
            "主题与背景",
            "诗词",
            "更新检查方式",
            "日志与报告历史上限",
            "已保存的 LLM、ntfy 与 Bark 密钥",
        })
        {
            Assert.Contains(scope, actions);
        }

        Assert.Contains("AutomationProperties.Name=\"清除已保存的密钥\"", xaml);
        Assert.Contains("ClearAllSavedSecretsCommand", actions);
        Assert.Contains("_credentials.ClearLlmApiKey();", commands);
        Assert.Contains("_credentials.ClearNtfyToken();", commands);
        Assert.Contains("_credentials.ClearBarkDeviceKey();", commands);
    }

    [Fact]
    public void CompactLayoutKeepsAShortManualSaveHint()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");

        Assert.Contains("x:Name=\"SettingsCompactFooterHint\"", xaml);
        Assert.Contains("Text=\"检测设置需手动保存\"", xaml);
        Assert.Contains("SettingsCompactFooterHint.Visibility = showFullFooterHint", responsive);
    }

    [Fact]
    public void DesktopToastSwitchDoesNotGateRemoteForwarding()
    {
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var requestMethod = Regex.Match(
            persistence,
            @"private void RequestDesktopNotification.*?\n    }\n",
            RegexOptions.Singleline);

        Assert.True(requestMethod.Success, "RequestDesktopNotification was not found.");
        Assert.DoesNotContain("if (!EnableDesktopNotifications)", requestMethod.Value);
        Assert.Contains("NotificationDeliveryPolicy.Resolve", window);
    }

    [Fact]
    public void BackgroundStartupArgumentDoesNotOverrideTheTrayPreference()
    {
        var app = ReadSource("desktop/EDetection.Desktop/App.xaml.cs");

        Assert.Contains("StartupLaunchPolicy.ShouldStartHidden(", app);
        Assert.Contains("commandLineStartupMinimized,", app);
        Assert.DoesNotContain("commandLineBackgroundStartup\n                ||", app);
    }

    [Fact]
    public void DetailFlyout_UsesViewCommandHandlersRatherThanUnboundFlyoutDataContext()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");
        Assert.Contains("DetailActionsFlyout_Opening", xaml);
        Assert.Contains("CopyDetailPathMenuItem_Click", behind);
        Assert.Contains("CopyFilteredDetailsMenuItem_Click", behind);
        Assert.Contains("ExplainSelectedDetailMenuItem_Click", behind);
        Assert.DoesNotContain("Command=\"{Binding CopyFilteredDetailsCommand}\"", xaml);
    }

    [Fact]
    public void SettingsNavigation_ExposesStableUiAutomationIdentifiers()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var smoke = ReadSource("desktop/scripts/Test-DesktopSettingsSmoke.ps1");

        foreach (var id in new[]
        {
            "SettingsNav_Detection",
            "SettingsNav_Reports",
            "SettingsNav_General",
            "SettingsNav_Notifications",
            "SettingsNav_Integrations",
            "SettingsNav_Maintenance",
        })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{id}\"", xaml);
            Assert.Contains($"\"{id}\"", smoke);
        }

        Assert.Contains("AutomationIdProperty", smoke);
        Assert.Contains("SelectionItemPattern", smoke);
    }

    [Fact]
    public void DetectionCategory_StartsWithTheConfigFileAndHasNoJumpCard()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var codeBehind = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");

        Assert.Contains("x:Name=\"ThresholdsSection\"", settings);
        Assert.Contains("Text=\"检测设置\"", settings);
        Assert.DoesNotContain("x:Name=\"DefaultsSection\"", settings);
        Assert.DoesNotContain("打开阈值设置", settings);
        Assert.DoesNotContain("打开检测规则", settings);
        Assert.DoesNotContain("NavigateToThresholdSettings", codeBehind);
        Assert.Contains("new(\"检测设置\", \"检测\"", search);
    }

    [Fact]
    public void MaintenanceCategoryOnlyKeepsUpdatesAndDiagnosticsLiveInAbout()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");

        Assert.DoesNotContain("x:Name=\"AdvancedSection\"", settings);
        Assert.Contains("x:Name=\"UpdatesSection\"", settings);
        Assert.Contains("Content=\"应用更新\"", settings);
        Assert.Contains("Content=\"智能助手\"", settings);
        Assert.Contains("Header = \"诊断\"", window);
        Assert.Contains("AboutDiagnosticsExpander", window);
        Assert.Contains("DesktopHealth.SummaryText", window);
    }

    [Fact]
    public void DestructiveActionsLiveUnderDataCleanupAndKeepExplicitCards()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");

        Assert.Contains("x:Name=\"DataCleanupSection\"", settings);
        Assert.Contains("x:Name=\"ClearReportHistoryCard\"", settings);
        Assert.Contains("x:Name=\"ClearRuntimeLogCard\"", settings);
        Assert.Contains("x:Name=\"ClearSavedSecretsCard\"", settings);
        Assert.Contains("Click=\"ResetSettings_Click\"", settings);
        Assert.DoesNotContain("x:Name=\"SettingsResetButton\"", settings);
        Assert.Contains("new(\"数据与清理\", \"报告与数据\"", search);
        Assert.Contains("TargetName: \"ClearSavedSecretsCard\"", search);
    }

    [Fact]
    public void SearchTargetsPointAtTheSpecificLimitRows()
    {
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");

        Assert.Contains("x:Name=\"ReportHistoryLimitRow\"", settings);
        Assert.Contains("x:Name=\"RuntimeLogLimitRow\"", settings);
        Assert.Contains("TargetName: \"ReportHistoryLimitRow\"", search);
        Assert.Contains("TargetName: \"RuntimeLogLimitRow\"", search);
    }

    [Fact]
    public void BackdropOptionsFollowPlatformSupport()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");

        Assert.Contains("Content=\"{Binding MicaBackdropOptionText}\"", settings);
        Assert.Contains("IsEnabled=\"{Binding IsMicaBackdropSupported}\"", settings);
        Assert.Contains("MicaController.IsSupported()", viewModel);
        Assert.Contains("DesktopAcrylicController.IsSupported()", viewModel);
        Assert.Contains("NormalizeBackdropIndex", viewModel);
        Assert.Contains("SelectedBackdropIndex = NormalizeBackdropIndex(defaults.SelectedBackdropIndex)", persistence);
    }

    [Fact]
    public void UpdateOperationsUseInlineStatusWithoutDuplicateStatusTextAndInfoBar()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.DetailCommands.cs");

        Assert.DoesNotContain("UpdateStatusText =", commands);
        Assert.DoesNotContain("ShowSettingsFeedback(\"更新已下载", commands);
        Assert.Contains("UpdateDownloadStatus.Succeed(\"更新程序已下载，请核对后运行\")", commands);
    }

    [Fact]
    public void LegacyEnableUpdateChecksStaysReadOnlyDuringMigration()
    {
        var settingsModel = ReadSource("desktop/EDetection.Desktop.Core/Models/AppSettings.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");

        Assert.Contains("[JsonIgnore]", settingsModel);
        Assert.Contains("public bool EnableUpdateChecks", settingsModel);
        Assert.DoesNotContain("saved.EnableUpdateChecks", viewModel);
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
