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
        Assert.Contains("Text=\"另存为…\"", xaml);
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
        Assert.Contains("Text=\"检测设置需手动应用\"", xaml);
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

    [Fact]
    public void NavigationPaneKeepsSearchAndAboutWithoutAContentSearchHost()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");

        Assert.Contains("PaneDisplayMode=\"Left\"", xaml);
        Assert.Contains("OpenPaneLength=\"216\"", xaml);
        Assert.Contains("IsPaneOpen=\"True\"", xaml);
        Assert.Contains("IsPaneToggleButtonVisible=\"False\"", xaml);
        Assert.Contains("IsSettingsVisible=\"False\"", xaml);
        Assert.DoesNotContain("CompactModeThresholdWidth", xaml);
        Assert.DoesNotContain("ExpandedModeThresholdWidth", xaml);
        Assert.DoesNotContain("SettingsCompactSearchHost", xaml);
        Assert.DoesNotContain("SyncSettingsSearchHost", navigation);
        Assert.DoesNotContain("PlaySearchHostFadeIn", navigation);
        Assert.Contains("<NavigationView.PaneHeader>", xaml);
        Assert.Contains("<NavigationView.PaneFooter>", xaml);
        Assert.DoesNotContain("<NavigationView.FooterMenuItems>", xaml);
        Assert.Contains("x:Name=\"SettingsAboutButton\"", xaml);
        Assert.Contains("Glyph=\"&#xE946;\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"关于\"", xaml);
        Assert.Contains("检测设置修改后点击“应用”保存并生效", xaml);
        Assert.Contains("MinWidth=\"0\"", xaml);
        Assert.Contains("HorizontalAlignment=\"Stretch\"", xaml);
    }

    [Fact]
    public void FooterKeepsBackAndApplyInATwoColumnGrid()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var footer = Regex.Match(
            xaml,
            @"<Grid x:Name=""SettingsFooterButtonGrid""[\s\S]*?</Grid>").Value;

        Assert.NotEmpty(footer);
        Assert.Equal(2, Regex.Matches(footer, "<ColumnDefinition").Count);
        Assert.Contains("x:Name=\"SettingsBackButton\"", footer);
        Assert.Contains("Click=\"BackButton_Click\"", footer);
        Assert.Contains("x:Name=\"ApplyDetectionSettingsButton\"", footer);
        Assert.Contains("AutomationProperties.Name=\"应用检测设置\"", footer);
        Assert.Contains("Style=\"{StaticResource AccentButtonStyle}\"", footer);
        Assert.Contains("MinWidth=\"120\"", footer);
        Assert.DoesNotContain("x:Name=\"SaveDetectionSettingsButton\"", xaml);
        Assert.DoesNotContain("x:Name=\"SettingsFooterActions\"", xaml);
    }

    [Fact]
    public void DetectionContentWidthComesFromTheScrollViewportAndDisablesHorizontalScrolling()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");

        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", xaml);
        Assert.Contains("HorizontalScrollMode=\"Disabled\"", xaml);
        Assert.Contains("x:Name=\"SettingsContentStack\" MinWidth=\"0\"", xaml);
        Assert.DoesNotContain("MaxWidth=\"900\"", xaml);
        Assert.Contains("SettingsScroll.ViewportWidth", responsive);
        Assert.Contains("Math.Min(contentWidth, SettingsContentMaxWidth)", responsive);
        Assert.Contains("SettingsContentStack.MinWidth = 0;", responsive);
    }

    [Fact]
    public void ApplyCommandTracksDetectionDirtyStateAndPendingEditorText()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");

        Assert.Contains("PreviewKeyDown=\"DetectionNumberBox_PreviewKeyDown\"", xaml);
        Assert.Contains("ValueChanged=\"DetectionNumberBox_ValueChanged\"", xaml);
        Assert.Contains("LostFocus=\"DetectionNumberBox_LostFocus\"", xaml);
        Assert.Contains("DetectionNumberBox_PreviewKeyDown", behind);
        Assert.Contains("CanEditRunConfiguration", commands);
        Assert.Contains("_activeDetectionConfigPath", commands);
        Assert.Contains("IsDetectionConfigDirty || HasPendingDetectionEdit", commands);
        Assert.Contains("DetectionConfigSettingsComparer.AreEqual", persistence);
        Assert.DoesNotContain("JsonSerializer.Serialize(CaptureDetectionConfig())", persistence);
        Assert.Contains("HasPendingDetectionEdit = false;", persistence);
        Assert.Contains("检测设置已保存并应用。", commands);
        Assert.Contains("AddLog(\"设置\", \"检测设置已保存并应用。\")", commands);
        Assert.Contains("NotifyCanExecuteChangedFor(nameof(ApplyDetectionSettingsCommand))", properties);
        Assert.Contains("NotifyPropertyChangedFor(nameof(CanApplyDetectionSettings))", properties);
    }

    [Fact]
    public void DetectionConfigComparerCoversAllSixteenFieldsAndSpecialDoubles()
    {
        var baseline = new EDetection.Desktop.Models.DetectionConfigSettings();
        var same = new EDetection.Desktop.Models.DetectionConfigSettings();
        Assert.True(EDetection.Desktop.Models.DetectionConfigSettingsComparer.AreEqual(baseline, same));

        foreach (var propertyName in new[]
        {
            "VoltageMinThreshold",
            "VoltageMaxThreshold",
            "CurrentMaxThreshold",
            "CurrentUnbalanceMaxThreshold",
            "ActivePowerMinThreshold",
            "PowerFactorMinThreshold",
            "TemperatureMinThreshold",
            "TemperatureMaxThreshold",
            "CurrentActiveMinThreshold",
            "FreezeCountThreshold",
            "FreezeStdThreshold",
            "VoltageImbalanceThreshold",
        })
        {
            var edited = new EDetection.Desktop.Models.DetectionConfigSettings();
            var property = typeof(EDetection.Desktop.Models.DetectionConfigSettings).GetProperty(propertyName);
            Assert.NotNull(property);
            property!.SetValue(edited, (double)property.GetValue(baseline)! + 1);
            Assert.False(
                EDetection.Desktop.Models.DetectionConfigSettingsComparer.AreEqual(baseline, edited),
                propertyName);
        }

        foreach (var propertyName in new[]
        {
            "CurrentOverloadEnabled",
            "CurrentUnbalanceEnabled",
            "PowerFactorEnabled",
            "DetailOutputEnabled",
        })
        {
            var edited = new EDetection.Desktop.Models.DetectionConfigSettings();
            var property = typeof(EDetection.Desktop.Models.DetectionConfigSettings).GetProperty(propertyName);
            Assert.NotNull(property);
            property!.SetValue(edited, !(bool)property.GetValue(baseline)!);
            Assert.False(
                EDetection.Desktop.Models.DetectionConfigSettingsComparer.AreEqual(baseline, edited),
                propertyName);
        }

        var nanLeft = new EDetection.Desktop.Models.DetectionConfigSettings { FreezeStdThreshold = double.NaN };
        var nanRight = new EDetection.Desktop.Models.DetectionConfigSettings { FreezeStdThreshold = double.NaN };
        Assert.True(EDetection.Desktop.Models.DetectionConfigSettingsComparer.AreEqual(nanLeft, nanRight));

        var signedZeroLeft = new EDetection.Desktop.Models.DetectionConfigSettings { ActivePowerMinThreshold = -0.0 };
        var signedZeroRight = new EDetection.Desktop.Models.DetectionConfigSettings { ActivePowerMinThreshold = 0.0 };
        Assert.True(EDetection.Desktop.Models.DetectionConfigSettingsComparer.AreEqual(signedZeroLeft, signedZeroRight));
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
