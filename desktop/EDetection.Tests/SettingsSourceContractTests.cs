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
            ["AboutSection"] = "关于",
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
    public void DetectionConfigPathAndLegacyActionsStayOffTheSettingsSurface()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        Assert.DoesNotContain("PendingConfigPathDisplay", xaml);
        Assert.DoesNotContain("PendingConfigPath", xaml);
        Assert.DoesNotContain("ConfigPath, Mode=TwoWay", xaml);
        Assert.DoesNotContain("Click=\"LoadDetectionConfig_Click\"", xaml);
        Assert.DoesNotContain("Click=\"SaveDetectionConfigAs_Click\"", xaml);
        Assert.DoesNotContain("x:Name=\"ThresholdConfigPathRow\"", xaml);
        Assert.DoesNotContain("x:Name=\"SaveAsDetectionConfigButton\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"报告历史上限\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"运行记录上限\"", xaml);
        Assert.Contains("x:Name=\"ImportDetectionConfigButton\"", xaml);
        Assert.Contains("x:Name=\"ExportDetectionConfigButton\"", xaml);
    }

    [Fact]
    public void SettingsVisibleCopyDropsFileFormatsAndRepeatedAutoSaveHints()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var rules = ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml");
        var push = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");

        Assert.Contains("从检测设置文件载入阈值与规则，校验后立即生效。", settings);
        Assert.Contains("将当前阈值与规则保存为文件副本，不改变生效设置。", settings);
        Assert.DoesNotContain("JSON 检测设置文件", settings);
        Assert.DoesNotContain("settings.json", settings);
        Assert.DoesNotContain("本机安全存储", settings);
        Assert.DoesNotContain("仅显示前 8 条结果", settings);
        Assert.Contains("结果较多，请继续输入以缩小范围。", settings);
        Assert.Contains("在主页面“检测输入”中设置。", settings);
        Assert.Contains("关闭窗口后继续在托盘运行。", settings);
        Assert.Contains("登录 Windows 后自动启动。", settings);
        Assert.Contains("AutomationProperties.HelpText=\"{Binding BackdropSupportText}\"", settings);
        Assert.DoesNotContain("AutomationProperties.AutomationId=\"BackdropSupportText\"", settings);

        Assert.DoesNotContain("修改后自动保存", rules);
        Assert.DoesNotContain("自动保存", rules);

        Assert.Contains("Text=\"主题\" Style=\"{StaticResource PushChannelFieldLabelStyle}\"", push);
        Assert.Contains("AutomationProperties.Name=\"ntfy 主题\"", push);
        Assert.Contains("PlaceholderText=\"主题名\"", push);
        Assert.DoesNotContain("主题（Topic）", push);
        Assert.DoesNotContain("ToolTipService.ToolTip=\"上移\"", push);

        Assert.DoesNotContain("Text=\"关闭后仅完成检测并显示摘要。\"", runSetup);
        Assert.Contains("AutomationProperties.HelpText=\"关闭后仅完成检测并显示摘要，不生成 Excel 文件。\"", runSetup);
        Assert.DoesNotContain("报告生成开关只在这里提供", runSetup);
    }

    [Fact]
    public void RunningBannerLockMessageMatchesDisabledThresholdAndRuleEditors()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var rules = ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml");

        Assert.Contains("检测运行中，阈值与规则暂不可编辑", settings);
        Assert.DoesNotContain("报告生成设置暂时锁定", settings);
        Assert.Contains(
            "SpinButtonPlacementMode=\"Inline\" ValidationMode=\"InvalidInputOverwritten\" HorizontalAlignment=\"Stretch\" IsEnabled=\"{Binding CanEditRunConfiguration}\"",
            settings);
        Assert.Contains(
            "x:Name=\"MoreThresholdsExpander\" Header=\"更多阈值\" HorizontalAlignment=\"Stretch\" HorizontalContentAlignment=\"Stretch\" Expanding=\"SettingsExpander_Expanding\" IsEnabled=\"{Binding CanEditRunConfiguration}\"",
            settings);
        Assert.Contains(
            "IsChecked=\"{Binding CurrentOverloadEnabled, Mode=TwoWay}\" IsEnabled=\"{Binding CanEditRunConfiguration}\"",
            rules);
        Assert.Contains(
            "IsChecked=\"{Binding DetailOutputEnabled, Mode=TwoWay}\" IsEnabled=\"{Binding CanEditRunConfiguration}\"",
            rules);
        Assert.DoesNotContain("ToggleSwitch", rules);
    }

    [Fact]
    public void ImportAndExportUseCommandsAndRemoveTheLegacyBrowseLoadSaveAsHandlers()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var actions = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");

        Assert.Contains("Command=\"{Binding ImportDetectionConfigCommand}\"", xaml);
        Assert.Contains("Command=\"{Binding ExportDetectionConfigCommand}\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"导入检测设置\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"导出检测设置\"", xaml);
        Assert.Contains("DataContextChanged=\"SettingsRoot_DataContextChanged\"", xaml);
        Assert.Contains("ViewModel_ImportDetectionConfigRequested", actions);
        Assert.Contains("ViewModel_ExportDetectionConfigRequested", actions);
        Assert.Contains("导入并替换", actions);
        Assert.Contains("FileOpenPicker", actions);
        Assert.Contains("FileSavePicker", actions);
        Assert.Contains("检测设置文件", actions);
        Assert.Contains("[\".json\"]", actions);

        foreach (var legacy in new[]
                 {
                     "BrowseConfigPath_Click",
                     "LoadDetectionConfig_Click",
                     "SaveDetectionConfigAs_Click",
                     "LoadPendingConfigWithConfirmationAsync",
                     "ReportPendingDetectionConfigSelected",
                 })
        {
            Assert.DoesNotContain(legacy, actions);
            Assert.DoesNotContain(legacy, xaml);
        }
    }

    [Fact]
    public void DetectionConfigStatusDescribesAutoSaveWithoutLegacyLoadedCopy()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var status = Regex.Match(
            commands,
            @"public string DetectionConfigStatusText[\s\S]*?;\s*\n",
            RegexOptions.Singleline).Value;

        Assert.NotEmpty(status);
        Assert.Contains("检测设置已自动保存", status);
        Assert.Contains("自动保存", status);
        Assert.DoesNotContain("检测设置已载入", status);
        Assert.DoesNotContain("已载入", status);
        Assert.DoesNotContain("导入尚未应用", status);
        Assert.DoesNotContain("有未保存修改", status);
        Assert.DoesNotContain("FormatPathLeaf", status);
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
            "日志与报告历史上限",
            "已保存的智能助手密钥不会被删除",
            "推送渠道及其密钥会被清除",
        })
        {
            Assert.Contains(scope, actions);
        }

        Assert.Contains("AutomationProperties.Name=\"清除已保存的密钥\"", xaml);
        Assert.Contains("ClearAllSavedSecretsCommand", actions);
        Assert.Contains("_credentials.ClearAllSavedSecrets();", commands);
        Assert.DoesNotContain("_credentials.ClearNtfyToken();", commands);
        Assert.DoesNotContain("_credentials.ClearBarkDeviceKey();", commands);
    }

    [Fact]
    public void DetectionSettingsAutoSaveReplacesTheManualApplySurface()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var background = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.DetectionAutoSave.cs");

        Assert.DoesNotContain("ApplyDetectionSettingsButton", xaml);
        Assert.DoesNotContain("SettingsApplyHint", xaml);
        Assert.DoesNotContain("DetectionApplyHintText", xaml);
        Assert.DoesNotContain("应用检测设置", xaml);
        Assert.DoesNotContain("ApplyDetectionSettingsCommand", xaml + runSetup + commands + navigation);
        Assert.DoesNotContain("CanApplyDetectionSettings", commands + navigation);
        Assert.DoesNotContain("Content=\"去保存\"", runSetup);
        Assert.DoesNotContain("DetectionSaveActionVisibility", runSetup);

        Assert.Contains("DetectionSettingsAutoSavePolicy", background);
        Assert.Contains("FlushDetectionConfig", background);
        Assert.Contains("DetectionSettingsAutoSavePolicy.DebounceMilliseconds", background);
        Assert.Contains("FlushDetectionConfig()", navigation);
        Assert.DoesNotContain("SettingsFooter", xaml);
        Assert.DoesNotContain("FooterHintMinimumWidth", responsive);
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
    public void DetailToolbarOnlyKeepsClearFilters()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");
        Assert.DoesNotContain("MenuFlyout", xaml);
        Assert.DoesNotContain("DetailActionsFlyout_Opening", xaml + behind);
        Assert.DoesNotContain("CopyDetailPathMenuItem_Click", behind);
        Assert.DoesNotContain("CopyFilteredDetailsMenuItem_Click", behind);
        Assert.DoesNotContain("ExplainSelectedDetailMenuItem_Click", behind);
        Assert.Contains("x:Name=\"ClearDetailFiltersButton\"", xaml);
        Assert.DoesNotContain("OpenSelectedDetailSourceButton", xaml);
        Assert.DoesNotContain("CopySelectedDetailButton", xaml);
    }

    [Fact]
    public void NavigationMenuOrderAndAboutFooterMatchTheSurface()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var menu = Regex.Match(
            xaml,
            @"<NavigationView.MenuItems>[\s\S]*?</NavigationView.MenuItems>").Value;

        Assert.NotEmpty(menu);
        Assert.Equal(5, Regex.Matches(menu, "<NavigationViewItem ").Count);
        var expectedOrder = new[]
        {
            "WindowSection",
            "DefaultsSection",
            "NotificationsSection",
            "ReportsSection",
            "LlmSection",
        };
        var lastIndex = -1;
        foreach (var tag in expectedOrder)
        {
            var index = menu.IndexOf($"Tag=\"{tag}\"", StringComparison.Ordinal);
            Assert.True(index > lastIndex, $"Navigation item '{tag}' is missing or out of order.");
            lastIndex = index;
        }

        var footer = Regex.Match(
            xaml,
            @"<NavigationView.FooterMenuItems>[\s\S]*?</NavigationView.FooterMenuItems>").Value;
        Assert.NotEmpty(footer);
        Assert.True(Regex.Matches(footer, "<NavigationViewItem ").Count == 1);
        Assert.Contains("Tag=\"AboutSection\" Content=\"关于\"", footer);
        Assert.Contains("AutomationProperties.AutomationId=\"SettingsNav_About\"", footer);
        Assert.Contains("Glyph=\"&#xE946;\"", footer);
        Assert.Contains("x:Name=\"AboutCategoryPanel\"", xaml);
        foreach (var title in new[] { "关于", "电脑配置", "构建信息", "项目地址" })
        {
            Assert.Contains($"new(\"{title}\", \"关于\"", search);
        }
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
        })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{id}\"", xaml);
            Assert.Contains($"\"{id}\"", smoke);
        }

        // The About navigation item is part of the pane now; the interactive
        // smoke's About coverage is updated with the About page implementation.
        Assert.Contains("AutomationProperties.AutomationId=\"SettingsNav_About\"", xaml);
        Assert.Contains("AutomationIdProperty", smoke);
        Assert.Contains("SelectionItemPattern", smoke);
    }

    [Fact]
    public void DetectionCategory_StartsWithThresholdsAndHasNoLegacyFileRow()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var codeBehind = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");

        Assert.Contains("x:Name=\"ThresholdsSection\"", settings);
        Assert.Contains("Text=\"检测设置\"", settings);
        Assert.DoesNotContain("x:Name=\"ThresholdConfigPathRow\"", settings);
        Assert.DoesNotContain("PendingConfigPathDisplay", settings);
        Assert.DoesNotContain("x:Name=\"DefaultsSection\"", settings);
        Assert.DoesNotContain("打开阈值设置", settings);
        Assert.DoesNotContain("打开检测规则", settings);
        Assert.DoesNotContain("NavigateToThresholdSettings", codeBehind);
        Assert.Contains("new(\"检测设置\", \"检测\"", search);
    }

    [Fact]
    public void AboutMergesUpdateCheckAndTheIndependentUpdatePageIsGone()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");

        Assert.DoesNotContain("x:Name=\"MaintenanceCategoryPanel\"", settings);
        Assert.DoesNotContain("x:Name=\"UpdatesSection\"", settings);
        Assert.DoesNotContain("SettingsNav_Maintenance", settings);
        Assert.DoesNotContain("UpdateChannelRow", settings);
        Assert.DoesNotContain("OpenUpdateFeedButton", settings);
        Assert.DoesNotContain("UpdateFeedRow", settings);
        Assert.DoesNotContain("UpdateDownloadStatus", about);
        Assert.Contains("AutomaticUpdateChecksEnabled", ReadSource("desktop/EDetection.Desktop.Core/Models/AppSettings.cs"));
        Assert.Contains("SelectedUpdateCheckIntervalIndex", ReadSource("desktop/EDetection.Desktop.Core/Models/AppSettings.cs"));
        Assert.Contains("UpdateCheckSchedulePolicy.GetInterval", ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs"));
        Assert.Contains("UpdateCheckSchedulePolicy.StartupDelay", ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs"));

        Assert.Contains("x:Name=\"AboutCategoryPanel\"", settings);
        Assert.Contains("x:Name=\"AboutSection\"", settings);
        Assert.Contains("x:Name=\"AboutMaintenanceSection\"", settings);
        Assert.Contains("Text=\"维护与安全\"", settings);
        Assert.Contains("x:Name=\"AboutCheckForUpdatesButton\"", about);
        Assert.Contains("Command=\"{Binding CheckForUpdatesCommand}\"", about);
        Assert.Contains("AutomationProperties.Name=\"检查更新\"", about);
        Assert.Contains("AutomationProperties.AutomationId=\"UpdateCheckStatus\"", about);
        Assert.Contains("Click=\"OpenProjectAddress_Click\"", about);
        Assert.Contains("x:Name=\"AboutRepositoryLink\"", about);
        Assert.Contains(
            "Launcher.LaunchUriAsync(uri)",
            ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml.cs"));
        Assert.Contains(
            "public const string RepositoryUrl = \"https://github.com/osGex0o0II/E-Detection\"",
            ReadSource("desktop/EDetection.Desktop/ViewModels/AboutViewModel.cs"));
        Assert.DoesNotContain("AboutIssuesLink", about);
        Assert.DoesNotContain("AboutReleasesLink", about);
        Assert.DoesNotContain("https://github.com/osGex0o0II/E-Detection/releases", about);
        Assert.DoesNotContain("x:Name=\"AboutConnectivityCheckButton\"", about);
        Assert.DoesNotContain("ShowAboutDialog", window);
        Assert.DoesNotContain("AboutRequested", window);
    }

    [Fact]
    public void ReportHistoryHasOneEntryAndMaintenanceMovedToAbout()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        Assert.Contains("x:Name=\"DataCleanupSection\"", settings);
        Assert.Contains("x:Name=\"ClearRuntimeLogCard\"", settings);
        // The report history list owns its clear action; a second settings
        // card and a second search target would duplicate that decision.
        Assert.DoesNotContain("x:Name=\"ClearReportHistoryCard\"", settings);
        Assert.DoesNotContain("ClearRecentReports_Click", settings);
        // Report history is a result surface, so it lives in the workbench's
        // third tab instead of competing with the run inputs.
        Assert.Contains("AutomationProperties.AutomationId=\"ClearRecentReportsButton\"", workbench);
        Assert.Contains("Header=\"报告历史\"", workbench);
        Assert.DoesNotContain("ReportHistory", runSetup);
        Assert.Contains("x:Name=\"ClearSavedSecretsCard\"", settings);
        Assert.Contains("x:Name=\"ResetSettingsCard\"", settings);
        Assert.Contains("x:Name=\"AboutMaintenanceSection\"", settings);
        Assert.DoesNotContain("x:Name=\"SettingsResetButton\"", settings);
        Assert.Contains("new(\"清空运行记录\", \"报告与数据\"", search);
        Assert.Contains("TargetName: \"ClearSavedSecretsCard\"", search);
        Assert.Contains("new(\"重置设置\", \"关于\"", search);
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
    public void BackdropOptionsUseOfficialNamesSupportFlagsAndMaterialPersistence()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var backdropProperties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Backdrop.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");

        var backdrop = Regex.Match(
            settings,
            @"<controls:SettingsCard x:Name=""BackdropCard""[\s\S]*?</controls:SettingsCard>").Value;

        Assert.NotEmpty(backdrop);
        Assert.Contains("<ComboBox x:Name=\"BackdropComboBox\"", backdrop);
        Assert.Contains("HorizontalAlignment=\"Right\"", backdrop);
        Assert.Contains("AutomationProperties.HelpText=\"{Binding BackdropSupportText}\"", backdrop);
        Assert.DoesNotContain("AutomationProperties.AutomationId=\"BackdropSupportText\"", backdrop);
        Assert.DoesNotContain("MaxWidth=\"560\"", backdrop);
        Assert.DoesNotContain("<RadioButton", backdrop);
        Assert.Contains("Content=\"Mica\"", backdrop);
        Assert.Contains("Content=\"Mica Alt\"", backdrop);
        Assert.Contains("Content=\"Acrylic\"", backdrop);
        Assert.Contains("SelectedIndex=\"{Binding SelectedBackdropMaterialIndex, Mode=TwoWay}\"", backdrop);
        Assert.DoesNotContain("推荐", backdrop);
        Assert.Contains("IsEnabled=\"{Binding IsMicaBackdropSupported}\"", backdrop);
        Assert.Contains("IsEnabled=\"{Binding IsAcrylicBackdropSupported}\"", backdrop);
        Assert.Contains("MicaController.IsSupported()", viewModel);
        Assert.Contains("DesktopAcrylicController.IsSupported()", viewModel);
        Assert.Contains("BackdropSupportPolicy.ResolveMode", viewModel);
        Assert.Contains("MicaKind.BaseAlt", ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs"));
        Assert.Contains("AdvancedEffectsEnabled", ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs"));
        Assert.Contains("EnergySaverStatus.On", ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs"));
        Assert.Contains("SelectedBackdropMaterial", backdropProperties);
        Assert.Contains("SelectedBackdropMaterialIndex", backdropProperties);
        Assert.Contains("BackdropSupportPolicy.TryFromSelectionIndex", backdropProperties);
        Assert.Contains("SelectedBackdropIndex = BackdropSupportPolicy.ToLegacyIndex(SelectedBackdropMaterial)", persistence);
        Assert.Contains("SelectedBackdropMaterial = SelectedBackdropMaterial", persistence);
        Assert.DoesNotContain("IsMicaBackdropSelected", settings + backdropProperties);
    }

    [Fact]
    public void RuntimeAppearanceChangesResubscribeTheBackdropFallback()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");

        Assert.Contains("_accessibilitySettings.HighContrastChanged", window);
        Assert.Contains("AdvancedEffectsEnabledChanged", window);
        Assert.Contains("PowerManager.EnergySaverStatusChanged", window);
        Assert.Contains("ApiInformation.IsEventPresent(", window);
        Assert.Contains("AppearanceFallbackPolicy.ShouldSuppressBackdrop(", window);
        Assert.Contains("SubscribeSystemAppearanceChanges();", window);
        Assert.Contains("UnsubscribeSystemAppearanceChanges();", window);
        Assert.Contains("Shell.Unloaded += Shell_Unloaded;", window);
        Assert.Contains("Shell.Unloaded -= Shell_Unloaded;", window);
        Assert.Contains("public void Dispose()", window);
        Assert.Contains("QueueAppearanceRefresh();", window);
        Assert.Contains("ApplyAppearance();", window);
    }

    [Fact]
    public void SearchOpensThePushChannelToolbarButtonAndNoLongerNeedsAboutExpanders()
    {
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");

        Assert.Contains(
            "new(\"添加推送渠道\", \"通知\", \"添加 新建 推送 渠道 ntfy bark\", \"NotificationsSection\", TargetName: \"AddPushChannelToolbarButton\")",
            search,
            StringComparison.Ordinal);
        Assert.DoesNotContain("AboutDiagnosticsExpander", search);
        Assert.DoesNotContain("AboutDiagnosticsCard", search);
        Assert.DoesNotContain("AboutHealthSummary", search);
        Assert.Contains("is Expander plainExpander", navigation);
        Assert.Contains("plainExpander.IsExpanded = true;", navigation);
        Assert.Contains("FindSearchTargetCore(\"AddPushChannelButton\")", navigation);
        Assert.Contains("ExpandSearchEntryContainers(entry);", search);
        Assert.DoesNotContain("AboutHealthSummary", navigation);
        Assert.DoesNotContain("AboutDiagnosticsCard", navigation);
        Assert.DoesNotContain("\"AboutTechnicalInfoSection\" =>", navigation);
        Assert.Contains("channel.IsExpanded = true;", navigation);
        Assert.DoesNotContain("IsAdvancedExpanded", navigation);
        Assert.DoesNotContain("new(\"高级设置\"", search);
        Assert.Contains("ExpandAllForSearch", search);
        Assert.Contains("TargetName: \"PushChannelList\", ExpandAllForSearch: true", search);
    }

    [Fact]
    public void ResetOnlyReportsSuccessWhenBothDetectionAndPreferenceWritesSucceed()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");

        Assert.Contains("var preferencesSaved = SaveSettings();", commands);
        Assert.Contains("if (thresholdsSaved && preferencesSaved)", commands);
    }

    [Fact]
    public void AboutUpdateCheckDownloadsOnlyFromOfficialMetadataAndOpensTheFolder()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");
        var check = ReadSource("desktop/EDetection.Desktop.Core/Services/UpdateCheckService.cs");
        var download = ReadSource("desktop/EDetection.Desktop.Core/Services/UpdateDownloadService.cs");

        Assert.Contains("ConfirmUpdateDownloadAsync", commands);
        Assert.Contains("attempt.Result is not { IsUpdateAvailable: true }", commands);
        Assert.Contains("UpdateTrustPolicy.CanAutoDownload(result)", commands);
        Assert.Contains("_updateSources.SelectDownloadSourcesAsync(", commands);
        Assert.Contains("cancellationToken: cancellationToken", commands);
        Assert.Contains("_updateDownload.DownloadAsync(", commands);
        Assert.Contains("OpenContainingFolder(download.FilePath)", commands);
        Assert.DoesNotContain("OpenPath(download.FilePath)", commands);
        Assert.DoesNotContain("UpdateFeedUrl, currentVersion", commands);
        Assert.DoesNotContain("OpenUpdateFeedCommand", commands);
        Assert.DoesNotContain("DownloadUpdateInstallerAsync", commands);
        Assert.DoesNotContain("UpdateDownloadStatus", commands);
        Assert.Contains("https://github.com/osGex0o0II/E-Detection/releases/latest", check);
        Assert.DoesNotContain("gh-proxy", check, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(".download", download);
        Assert.Contains("File.Move(tempPath, finalPath, overwrite: true)", download);
    }

    [Fact]
    public void LegacyUpdateMembersAreIgnoredAndDroppedWithoutChangingTheVersion()
    {
        var settingsModel = ReadSource("desktop/EDetection.Desktop.Core/Models/AppSettings.cs");
        var migration = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsLegacyMigration.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");

        Assert.DoesNotContain("EnableUpdateChecks", settingsModel);
        Assert.DoesNotContain("SelectedUpdateChannelIndex", settingsModel);
        Assert.DoesNotContain("UpdateFeedUrl", settingsModel);
        Assert.Contains("AutomaticUpdateChecksEnabled", settingsModel);
        Assert.Contains("SelectedUpdateCheckIntervalIndex", settingsModel);
        Assert.Contains("LastUpdateCheckUtc", settingsModel);
        Assert.Contains("LastNotifiedUpdateVersion", settingsModel);
        Assert.Contains("WindowPlacementVersion", settingsModel);
        Assert.Contains("HasLegacyUpdateSettings", migration);
        Assert.Contains("ApplyLegacyUpdateChecks", migration);
        Assert.Contains("SelectedUpdateChannelIndex", migration);
        Assert.Contains("UpdateFeedUrl", migration);
        Assert.Contains("EnableUpdateChecks", migration);
        Assert.DoesNotContain("saved.SelectedUpdateChannelIndex", viewModel);
        Assert.DoesNotContain("saved.UpdateFeedUrl", viewModel);
        Assert.Contains("CurrentSettingsVersion", ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsService.cs"));
    }

    [Fact]
    public void NavigationPaneKeepsSearchAndPinsAboutToTheFooter()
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
        Assert.Contains("<NavigationView.PaneHeader>", xaml);
        Assert.Contains("<NavigationView.FooterMenuItems>", xaml);
        Assert.Contains("Tag=\"AboutSection\" Content=\"关于\"", xaml);
        Assert.Contains("Glyph=\"&#xE946;\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"关于\"", xaml);
        Assert.Contains("SettingsNavigation.FooterMenuItems.OfType<NavigationViewItem>()", navigation);
        Assert.Contains("\"AboutSection\" => AboutCategoryPanel", navigation);
        Assert.DoesNotContain("SettingsNav_Maintenance", xaml);
    }

    [Fact]
    public void EverySearchTargetExistsAndNestedAboutTargetsUseTheVisualTreeFallback()
    {
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml")
            + ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml")
            + ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml")
            + ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");

        var targets = Regex.Matches(search, "TargetName:\\s*\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        Assert.NotEmpty(targets);

        var names = Regex.Matches(xaml, "x:Name=\"([^\"]+)\"")
            .Select(match => match.Groups[1].Value)
            .ToHashSet(StringComparer.Ordinal);
        foreach (Match automationId in Regex.Matches(
                     xaml,
                     "AutomationProperties\\.AutomationId=\"([^\"]+)\""))
        {
            names.Add(automationId.Groups[1].Value);
        }

        foreach (var target in targets)
        {
            Assert.True(names.Contains(target), $"Search target '{target}' is not declared in settings XAML.");
        }

        // About is a nested UserControl, so FindName cannot see its children.
        // The fallback by automation id is what keeps those search targets live.
        Assert.Contains("FindSearchTarget", navigation);
        Assert.Contains("AutomationProperties.GetAutomationId(element)", navigation);
        Assert.Contains("FindDescendants<FrameworkElement>(SettingsContentStack)", navigation);
    }

    [Fact]
    public void ShellTitleBarBackAndSettingsPoemHeaderKeepNativeTargets()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var header = Regex.Match(
            settings,
            @"<Grid x:Name=""SettingsHeaderLayout""[\s\S]*?</Grid>").Value;
        var rightHeader = Regex.Match(
            shell,
            @"<views:AppTitleBar.RightHeader>[\s\S]*?</views:AppTitleBar.RightHeader>").Value;

        Assert.NotEmpty(header);
        Assert.Equal(3, Regex.Matches(header, "<ColumnDefinition").Count);
        Assert.Contains("x:Name=\"SettingsPageTitle\"", header);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", header);
        Assert.Contains("TextWrapping=\"NoWrap\"", header);
        Assert.Contains("<localControls:PoetryStatusView x:Name=\"SettingsHeaderPoetryPanel\"", header);
        Assert.Contains("AutomationProperties.AutomationId=\"SettingsHeaderPoetry\"", header);
        Assert.DoesNotContain("SettingsHeaderPoetryText", header);
        Assert.DoesNotContain("SettingsHeaderPoetrySourceText", header);
        Assert.DoesNotContain("SettingsBackButton", header);
        Assert.DoesNotContain("ApplyDetectionSettingsButton", header);

        Assert.NotEmpty(rightHeader);
        Assert.Contains("x:Name=\"SettingsTitleBarButton\"", rightHeader);
        Assert.Contains("x:Name=\"SettingsBackButton\"", rightHeader);
        Assert.Contains("Width=\"46\"", rightHeader);
        Assert.Contains("Height=\"32\"", rightHeader);
        Assert.Contains("Click=\"BackButton_Click\"", rightHeader);
        Assert.Contains("AutomationProperties.AutomationId=\"SettingsBackButton\"", rightHeader);
        Assert.Contains("AutomationProperties.Name=\"返回工作台\"", rightHeader);
        Assert.Contains("Visibility=\"Collapsed\"", rightHeader);
        Assert.Contains("Glyph=\"&#xE72B;\"", rightHeader);
        var backButton = Regex.Match(
            rightHeader,
            @"<Button x:Name=""SettingsBackButton""[\s\S]*?</Button>").Value;
        Assert.NotEmpty(backButton);
        // The AnimatedSettingsVisualSource draws its glyph inside a 16 DIP
        // box with optical padding.  A matching 14 DIP FontIcon keeps the back
        // arrow visually equal to the gear while the 46x32 hit target stays.
        Assert.Contains("FontSize=\"14\"", backButton);
        Assert.DoesNotContain("FontSize=\"16\"", backButton);
        Assert.Contains("<AnimatedIcon x:Name=\"SettingsAnimatedIcon\"", rightHeader);
        Assert.Contains("Width=\"16\"", rightHeader);
        Assert.DoesNotContain("AnimatedBackVisualSource", settings + shell);
    }

    [Fact]
    public void WorkbenchAndSettingsHeaderShareOnePoetryControl()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var control = ReadSource("desktop/EDetection.Desktop/Controls/PoetryStatusView.xaml");
        var controlCode = ReadSource("desktop/EDetection.Desktop/Controls/PoetryStatusView.xaml.cs");

        // Both surfaces host the same control; neither keeps its own copy of
        // the poem/source text blocks.
        Assert.Contains("<controls:PoetryStatusView x:Name=\"PoetryPanel\"", shell);
        Assert.Contains("<localControls:PoetryStatusView x:Name=\"SettingsHeaderPoetryPanel\"", settings);
        Assert.DoesNotContain("PoetryStatusText", shell + settings);
        Assert.DoesNotContain("PoetryStatusSourceText", shell + settings);

        Assert.Contains("Text=\"{Binding PoetryStatusText}\"", control);
        Assert.Contains("Text=\"{Binding PoetryStatusSourceText}\"", control);
        Assert.Contains("FontWeight=\"SemiBold\"", control);
        Assert.Contains("FontSize=\"12\"", control);
        Assert.Contains("Foreground=\"{ThemeResource TextFillColorSecondaryBrush}\"", control);
        Assert.Contains("FadeOutDuration = TimeSpan.FromMilliseconds(90)", controlCode);
        Assert.Contains("FadeInDuration = TimeSpan.FromMilliseconds(90)", controlCode);
        Assert.Contains("public bool IsPresented => _isPresented;", controlCode);
        Assert.Contains("public void SetPresent(bool present, bool animationsEnabled)", controlCode);
        Assert.Contains("Visibility = present ? Visibility.Visible : Visibility.Collapsed;", controlCode);
        Assert.DoesNotContain("EntranceThemeTransition", controlCode);
        Assert.DoesNotContain("ApplyEntranceTransition", controlCode);

        // Every delayed finish checks that the surface is still loaded,
        // visible and from the same presentation generation.  A hide, page
        // switch or unload must not be overwritten by a stale timer.
        var setPresent = controlCode[
            controlCode.IndexOf("public void SetPresent", StringComparison.Ordinal)..controlCode.IndexOf("public void CrossFade", StringComparison.Ordinal)];
        Assert.Contains("IsLoaded", setPresent);
        Assert.Contains("Visibility == Visibility.Visible", setPresent);
        Assert.Contains("generation == _presentationGeneration", setPresent);
        Assert.Contains("generation != _presentationGeneration", setPresent);

        var crossFade = controlCode[
            controlCode.IndexOf("public void CrossFade", StringComparison.Ordinal)..controlCode.IndexOf("public void CancelCrossFade", StringComparison.Ordinal)];
        Assert.Contains("IsLoaded", crossFade);
        Assert.Contains("Visibility != Visibility.Visible", crossFade);
        Assert.Contains("generation != _presentationGeneration", crossFade);
        Assert.Contains("!_isPresented", crossFade);
        Assert.Contains("AutomationProperties.LiveSetting=\"Off\"", control);
        Assert.Contains("AutomationProperties.AutomationId=\"PoetryStatusText\"", control);
        Assert.Contains("AutomationProperties.AutomationId=\"PoetryStatusSourceText\"", control);
    }

    [Fact]
    public void WorkbenchAndSettingsHeadersUseTheSamePoetryGeometry()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");

        string[] statusBand =
        [
            "MinHeight=\"56\"",
            "Padding=\"24,8\"",
        ];
        foreach (var expected in statusBand)
        {
            Assert.Contains(expected, shell);
            Assert.Contains(expected, settings);
        }

        // Both surfaces center the same control at the same maximum width,
        // so the poem keeps one window-centered anchor across the two pages.
        foreach (var xaml in new[] { shell, settings })
        {
            Assert.Contains("MaxWidth=\"420\"", xaml);
            Assert.Contains("HorizontalAlignment=\"Center\"", xaml);
        }

        Assert.Contains("AutomationProperties.AutomationId=\"StatusBandPoetry\"", shell);
        Assert.Contains("AutomationProperties.AutomationId=\"SettingsHeaderPoetry\"", settings);
        Assert.Contains("Visibility=\"Collapsed\"", settings);

        // The Settings header no longer stacks the poem below the title at a
        // 720-DIP viewport breakpoint; the shell owns one shared condition.
        Assert.DoesNotContain("SettingsHeaderPoetryRow", settings);
        Assert.DoesNotContain("SettingsHeaderPoetryColumn", settings);
        Assert.DoesNotContain("ApplyHeaderPoetryLayout", responsive);
        Assert.DoesNotContain("CompactHorizontalChromeDelta", responsive);
        Assert.Contains("public void SetPoetryStatusVisibility(bool visible, bool animationsEnabled)", responsive);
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
    public void DetectionAutoSaveUsesDebounceValidationAndGeneration()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var autoSave = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.DetectionAutoSave.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");

        Assert.Contains("ValueChanged=\"DetectionNumberBox_ValueChanged\"", xaml);
        Assert.Contains("LostFocus=\"DetectionNumberBox_LostFocus\"", xaml);
        Assert.Contains("PreviewKeyDown=\"DetectionNumberBox_PreviewKeyDown\"", xaml);
        Assert.Contains("NotifyDetectionSettingEdited", behind);
        Assert.Contains("FlushDetectionConfig", behind);
        Assert.Contains("DetectionSettingsAutoSavePolicy", autoSave);
        Assert.Contains("DebounceMilliseconds = 450", ReadSource("desktop/EDetection.Desktop.Core/Services/DetectionSettingsAutoSavePolicy.cs"));
        Assert.Contains("MaxDebounceMilliseconds = 2000", ReadSource("desktop/EDetection.Desktop.Core/Services/DetectionSettingsAutoSavePolicy.cs"));
        Assert.Contains("_detectionConfig.Save(_activeDetectionConfigPath, snapshot)", autoSave);
        Assert.Contains("AcceptDetectionConfigAsSaved(snapshot)", autoSave);
        Assert.Contains("CompleteSave(generation)", autoSave);
        Assert.Contains("_detectionSaveInFlight", autoSave);
        Assert.Contains("ShowSettingsFeedback($\"检测设置保存失败：{detail}\"", autoSave);
        Assert.Contains("ClearDetectionSaveFailureFeedback", autoSave);
        Assert.Contains("检测设置保存失败", autoSave);
        Assert.DoesNotContain("HasPendingDetectionEdit", commands + persistence);
        Assert.DoesNotContain("ApplyDetectionSettingsCommand", commands + persistence);
    }

    [Fact]
    public void DetectionConfigComparerCoversAllSeventeenFieldsAndSpecialDoubles()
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

        var scopeEdited = new EDetection.Desktop.Models.DetectionConfigSettings { FreezeConstantScope = 2 };
        Assert.False(
            EDetection.Desktop.Models.DetectionConfigSettingsComparer.AreEqual(baseline, scopeEdited));
    }

    [Fact]
    public void FreezeConstantScopeIsWiredThroughTheWholeDetectionConfigChain()
    {
        var settingsModel = ReadSource("desktop/EDetection.Desktop.Core/Models/DetectionConfigSettings.cs");
        var comparer = ReadSource("desktop/EDetection.Desktop.Core/Models/DetectionConfigSettingsComparer.cs");
        var service = ReadSource("desktop/EDetection.Desktop.Core/Services/DetectionConfigService.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");
        var config = ReadSource("desktop/config.json");

        Assert.Contains("public int FreezeConstantScope { get; set; } = 1;", settingsModel);
        Assert.Contains("FreezeConstantScope", comparer);
        Assert.Contains("FREEZE_CONSTANT_SCOPE", service);
        Assert.Contains("[FreezeConstantScopeKey] = (0, 3)", service);
        Assert.Contains("数据恒定检测范围", service);
        Assert.Contains("FreezeConstantScope = config.FreezeConstantScope;", persistence);
        Assert.Contains("FreezeConstantScope = FreezeConstantScope,", persistence);
        Assert.Contains("\"FREEZE_CONSTANT_SCOPE\": 1", config);
        Assert.Contains("public partial int FreezeConstantScope { get; set; } = 1;", properties);
        Assert.Contains("public int SelectedFreezeConstantScopeIndex", properties);
        Assert.Contains("partial void OnFreezeConstantScopeChanged(int value)", properties);
    }

    [Fact]
    public void WriteReportHasASingleMainPageEntryAndNoSettingsDuplicate()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");
        var runCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.RunCommands.cs");

        Assert.DoesNotContain("Binding WriteReport", settings);
        Assert.Contains("x:Name=\"WriteReportLocationRow\"", settings);
        Assert.Contains("x:Name=\"WriteReportToggle\"", runSetup);
        Assert.Contains("IsOn=\"{Binding WriteReport, Mode=TwoWay}\"", runSetup);
        Assert.Contains("AutomationProperties.AutomationId=\"WriteReportDescription\"", runSetup);
        Assert.Contains("AutomationProperties.HelpText=\"关闭后仅完成检测并显示摘要，不生成 Excel 文件。\"", runSetup);
        Assert.DoesNotContain("Text=\"关闭后仅完成检测并显示摘要。\"", runSetup);
        Assert.Contains("WriteReport = WriteReport", persistence);
        Assert.Contains("WriteReport = WriteReport", runCommands);
        Assert.Contains("报告 excel 生成 关闭 write report", search);
        Assert.DoesNotContain("IsOn=\"{Binding WriteReport", search);
    }

    [Fact]
    public void PrimaryVersionIsShownOnlyOnAbout()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        Assert.DoesNotContain("Header=\"当前版本\"", settings);
        Assert.DoesNotContain("Header=\"更新状态\"", settings);
        Assert.DoesNotContain("UpdateStatusHint", settings);
        Assert.DoesNotContain("Text=\"{Binding UpdateStatusText}\"", settings);
        Assert.Contains("Text=\"{Binding About.ProductVersion}\"", about);
        Assert.Contains("AutomationProperties.AutomationId=\"AboutVersionText\"", about);
        Assert.DoesNotContain("当前版本", settings);
    }

    [Fact]
    public void ConnectionAndNotificationTestsOnlyUseInlineStatus()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");

        Assert.DoesNotContain("ShowSettingsFeedback($\"LLM 连接测试", commands);
        Assert.DoesNotContain("ShowSettingsFeedback(\"已发送桌面通知测试", commands);
        Assert.DoesNotContain("ShowSettingsFeedback(\"测试推送已发送", commands);
        Assert.DoesNotContain("ShowSettingsFeedback($\"测试推送失败", commands);
        Assert.DoesNotContain("ShowSettingsFeedback(\"已打开 Windows 通知设置。\"", commands);
        Assert.DoesNotContain("ReopenSettingsFeedback", navigation);
        Assert.DoesNotContain("ReopenSettingsFeedback", properties);
        Assert.Contains("DesktopNotificationTestStatus.Succeed(", commands);
        Assert.Contains("LlmConnectionStatus.Fail(", commands);
        Assert.Contains("AutomationProperties.AutomationId=\"DesktopNotificationTestStatus\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"LlmConnectionStatus\"", xaml);
    }

    [Fact]
    public void FailureCardOnlyKeepsTheStatusCheckAction()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        Assert.DoesNotContain("private void CopyRunDiagnostics()", commands);
        Assert.DoesNotContain("Command=\"{Binding CopyRunDiagnosticsCommand}\"", workbench);
        Assert.DoesNotContain("Command=\"{Binding CopyRunDiagnosticsCommand}\"", runSetup);
        Assert.DoesNotContain("Command=\"{Binding CopyAboutDiagnosticsCommand}\"", about);
        Assert.Contains("Command=\"{Binding RefreshDiagnosticsCommand}\"", workbench);
        Assert.DoesNotContain("复制状态详情", workbench);
    }

    [Fact]
    public void DesktopPackageHealthRemainsIndependentOfTheRemovedAboutHealthSurface()
    {
        var packageHealth = ReadSource("desktop/EDetection.Desktop.Core/Services/DesktopPackageHealth.cs");

        Assert.Contains("开发版运行（未检查发布附加文件）", packageHealth);
        Assert.Contains("应用文件不完整，请重新安装", packageHealth);
        Assert.Contains("EDetection.runtimeconfig.dev.json", packageHealth);
    }

    [Fact]
    public void DesktopDiagnosticsExplainsDisabledReportGenerationOutsideSettings()
    {
        var diagnostics = ReadSource("desktop/EDetection.Desktop.Core/Services/DesktopDiagnosticsService.cs");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");

        Assert.Contains("未使用（已关闭报告生成）", diagnostics);
        Assert.Contains("!request.WriteReport", diagnostics);
        Assert.Contains("将写入输入目录", diagnostics);
        Assert.DoesNotContain("Binding WriteReport", settings);
    }

    [Fact]
    public void SearchIndexCoversEveryToggleAndNamedAction()
    {
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var pushChannels = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");

        foreach (var title in new[]
                 {
                     "关闭窗口时隐藏到托盘",
                     "启动时隐藏到托盘",
                     "登录后自动启动",
                     "自动检查更新",
                     "检查频率",
                     "桌面通知",
                     "启用智能助手",
                     "消息推送",
                     "添加推送渠道",
                     "推送策略",
                     "检查更新",
                     "生成 Excel 报告",
                     "重置设置",
                     "清除已保存的密钥",
                     "诗词来源",
                     "诗词语言",
                     "智能助手模型",
                     "ntfy 推送",
                     "Bark 推送",
                 })
        {
            Assert.Contains($"new(\"{title}\"", search);
        }

        foreach (var header in new[]
                 {
                     "关闭窗口时隐藏到托盘",
                     "启动时隐藏到托盘",
                     "桌面通知",
                     "启用智能助手",
                 })
        {
            Assert.Contains($"Header=\"{header}\"", xaml);
        }

        Assert.Contains("Header=\"推送策略\"", pushChannels);
        Assert.Contains("Header=\"生成 Excel 报告\"", runSetup);
        Assert.Contains("Header=\"生成 Excel 报告\"", xaml);
        Assert.DoesNotContain("IsOn=\"{Binding WriteReport", xaml);
    }

    [Fact]
    public void RuleCheckBoxesAutoSaveAndDetailOutputStillDrivesThePreview()
    {
        var rules = ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var comparer = ReadSource("desktop/EDetection.Desktop.Core/Models/DetectionConfigSettingsComparer.cs");

        Assert.Equal(4, Regex.Matches(rules, "<CheckBox ").Count);
        Assert.DoesNotContain("ToggleSwitch", rules);
        Assert.DoesNotContain("应用", rules);
        foreach (var binding in new[]
                 {
                     "CurrentOverloadEnabled",
                     "CurrentUnbalanceEnabled",
                     "PowerFactorEnabled",
                     "DetailOutputEnabled",
                 })
        {
            Assert.Contains($"IsChecked=\"{{Binding {binding}, Mode=TwoWay}}\"", rules);
            Assert.Contains($"partial void On{binding}Changed(bool value) => NotifyDetectionSettingEdited();", properties);
            Assert.Contains(binding, comparer);
        }

        Assert.Contains("DetailValueColumnVisibility", properties);
        Assert.Contains("DetailOutputEnabled", properties);
    }

    [Fact]
    public void ReportFileNameTemplateCardUsesExistingSettingsControlsAndSearch()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");

        Assert.Contains("x:Name=\"ReportFileNameTemplateCard\"", settings);
        Assert.Contains("Header=\"报告文件名\"", settings);
        Assert.Contains("x:Name=\"ReportFileNameTemplateTextBox\"", settings);
        Assert.Contains("MaxLength=\"120\"", settings);
        Assert.Contains(
            "Text=\"{Binding ReportFileNameTemplate, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"",
            settings);
        Assert.Contains("AutomationProperties.Name=\"报告文件名模板\"", settings);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportFileNameTemplateTextBox\"", settings);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportFileNamePreview\"", settings);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportFileNameError\"", settings);
        Assert.Contains("RestoreDefaultReportFileNameTemplateCommand", settings);
        Assert.Contains("MaxWidth=\"420\"", settings);
        Assert.DoesNotContain(" Width=\"420\"", settings);
        Assert.Contains("new(\"报告文件名\"", search);
        Assert.Contains("TargetName: \"ReportFileNameTemplateCard\"", search);
    }

    [Fact]
    public void FreezeConstantScopeSelectorUsesTheLockedRuleEditorAndSearchIndex()
    {
        var rules = ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");

        Assert.Contains("x:Name=\"FreezeConstantScopeCard\"", rules);
        Assert.Contains("Header=\"数据恒定检测范围\"", rules);
        Assert.Contains(
            "SelectedIndex=\"{Binding SelectedFreezeConstantScopeIndex, Mode=TwoWay}\"",
            rules);
        Assert.Contains("IsEnabled=\"{Binding CanEditRunConfiguration}\"", rules);
        Assert.Contains("AutomationProperties.Name=\"数据恒定检测范围\"", rules);
        Assert.Contains(
            "AutomationProperties.AutomationId=\"FreezeConstantScopeComboBox\"",
            rules);
        foreach (var option in new[] { "关闭", "仅线电压", "仅无功与功率因数", "全部" })
        {
            Assert.Contains($"<ComboBoxItem Content=\"{option}\" />", rules);
        }

        Assert.Contains("new(\"数据恒定检测范围\", \"检测\"", search);
        Assert.Contains("TargetName: \"FreezeConstantScopeCard\"", search);
    }

    [Fact]
    public void LoginAutoStartUsesOneToggleAndFeedbackOnFailure()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var startupCard = Regex.Match(
            settings,
            @"<controls:SettingsCard x:Name=""StartupIntegrationCard""[\s\S]*?</controls:SettingsCard>").Value;

        Assert.NotEmpty(startupCard);
        Assert.Contains("AutomationProperties.AutomationId=\"AutoStartOnSignInToggle\"", startupCard);
        Assert.DoesNotContain("OpenSystemStartupSettings", startupCard);
        Assert.DoesNotContain("StartupIntegrationStatus", startupCard);
        Assert.DoesNotContain("StartupActionGrid", startupCard);
        Assert.Contains("ShowSettingsFeedback(message, InfoBarSeverity.Warning)", properties);
        Assert.Contains("AddLog(\"窗口\", message)", properties);
        Assert.DoesNotContain("Windows 启动应用设置", search);
    }

    [Fact]
    public void SettingsRestoresTheLastCategoryAndDefaultsToGeneral()
    {
        var codeBehind = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");

        Assert.Contains("_lastCategorySectionName = \"WindowSection\"", codeBehind);
        Assert.Contains("_lastCategorySectionName", navigation);
        Assert.Contains("SelectCategoryBySection(GetCategorySectionName(targetSection));", codeBehind);
        Assert.Contains("SettingsNavigation.FooterMenuItems.OfType<NavigationViewItem>()", navigation);
    }

    [Fact]
    public void AboutSearchDropsTheReleaseEntryAndTargetsTheProjectActions()
    {
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");

        Assert.DoesNotContain("new(\"发布版本\"", search);
        Assert.DoesNotContain("AboutReleasesLink", search);
        Assert.Contains("new(\"项目地址\", \"关于\"", search);
        Assert.Contains("TargetName: \"AboutRepositoryLink\"", search);
        Assert.DoesNotContain("new(\"连接检测\", \"关于\"", search);
        Assert.DoesNotContain("AboutDiagnosticsExpander", search);
        Assert.DoesNotContain("AboutDiagnosticsCard", search);
        Assert.Contains(
            "new(\"技术信息\", \"关于\", \"技术 构建 版本 运行时 架构 提交 commit\", \"AboutSection\", TargetName: \"AboutTechnicalInfoSection\")",
            search,
            StringComparison.Ordinal);
    }

    [Fact]
    public void AboutSurfacesOnlyApplicationHardwareAndMaintenanceSections()
    {
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");

        Assert.DoesNotContain("AboutDiagnosticsExpander", about);
        Assert.DoesNotContain("AboutTechnicalInfoExpander", about);
        Assert.DoesNotContain("状态与诊断", about);
        Assert.DoesNotContain("AboutDiagnosticsCard", about);
        Assert.DoesNotContain("AboutHealthGrid", about);

        // Technical information stays in the right column of 应用信息.
        var applicationInfo = Regex.Match(
            about,
            @"<TextBlock Text=""应用信息""[\s\S]*?<TextBlock Text=""系统与硬件""").Value;
        Assert.Contains("x:Name=\"AboutTechnicalInfoSection\"", applicationInfo);
        foreach (var technical in new[]
                 {
                     "About.CommitText",
                     "About.BuildDateText",
                     "About.RuntimeText",
                 })
        {
            Assert.Contains($"{{Binding {technical}}}", applicationInfo);
        }

        Assert.Contains("x:Name=\"AboutRuntimeCell\"", applicationInfo);
        Assert.Contains("Grid.ColumnSpan=\"2\"", applicationInfo);

        // The remaining order is 应用信息 -> 系统与硬件 -> 维护与安全.
        var appIndex = settings.IndexOf("x:Name=\"AboutSection\"", StringComparison.Ordinal);
        var maintenanceIndex = settings.IndexOf("x:Name=\"AboutMaintenanceSection\"", StringComparison.Ordinal);
        Assert.True(appIndex >= 0 && maintenanceIndex > appIndex);
        Assert.Contains("Text=\"系统与硬件\"", about);
        Assert.Contains("Text=\"维护与安全\"", settings);
    }

    [Fact]
    public void RunSetupNoLongerHostsTheDiagnosticsExpander()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var codeBehind = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml.cs");

        Assert.DoesNotContain("查看排障选项", xaml);
        Assert.DoesNotContain("RefreshDiagnosticsButton", xaml);
        Assert.DoesNotContain("CopyDiagnosticsButton", xaml);
        Assert.DoesNotContain("状态详情", xaml);
        Assert.DoesNotContain("InputDiagnosticText", xaml);
        Assert.DoesNotContain("ConfigDiagnosticText", xaml);
        Assert.DoesNotContain("BackendDiagnosticText", xaml);
        Assert.DoesNotContain("OutputDiagnosticText", xaml);
        Assert.DoesNotContain("ApplyDiagnosticsActionLayout", codeBehind);
        Assert.Contains(
            "public void SetCompactLayout(bool compact) => ApplyRunCommandLayout(compact);",
            codeBehind);
    }

    [Fact]
    public void AutomaticUpdateChecksAreDefaultOnAndCanBeDisabledWithoutChangingVersion()
    {
        var settingsModel = ReadSource("desktop/EDetection.Desktop.Core/Models/AppSettings.cs");
        var updates = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Updates.cs");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var schedule = ReadSource("desktop/EDetection.Desktop.Core/Services/UpdateCheckSchedulePolicy.cs");

        Assert.Contains("AutomaticUpdateChecksEnabled { get; set; } = true;", settingsModel);
        Assert.Contains("UpdateCheckSchedulePolicy.StartupDelay", ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs"));
        Assert.Contains("ReplanAutomaticUpdateChecks()", updates);
        Assert.Contains("UpdateCheckSchedulePolicy.GetInterval(", updates);
        Assert.Contains("UpdateCheckSchedulePolicy.ResolveAfterManualCheck(", updates);
        Assert.Contains("UpdateCheckScheduleRequested?.Invoke(null);", updates);
        Assert.Contains("DailyInterval = TimeSpan.FromHours(24)", schedule);
        Assert.Contains("x:Name=\"AutomaticUpdateCheckCard\"", settings);
        Assert.Contains("x:Name=\"UpdateCheckIntervalCard\"", settings);
        Assert.Contains("IsOn=\"{Binding AutomaticUpdateChecksEnabled, Mode=TwoWay}\"", settings);
        Assert.Contains("SelectedIndex=\"{Binding SelectedUpdateCheckIntervalIndex, Mode=TwoWay}\"", settings);
        Assert.Contains("Description=\"{Binding UpdateCheckLastCheckText}\"", settings);
        Assert.Contains("SettingsVersion = CurrentSettingsVersion", ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsService.cs"));
        Assert.Equal(10, EDetection.Desktop.Models.SettingsServiceVersion.Current);
    }

    [Fact]
    public void RedundantRunSetupAndDetailHintsStayHiddenUntilTheyCarryState()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var main = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs");
        var accessibility = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Accessibility.cs");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");

        Assert.DoesNotContain("选择 CSV 根目录和报告输出，运行前检查会自动完成", runSetup);
        Assert.Contains("Visibility=\"{Binding RunSetupReadinessVisibility}\"", runSetup);
        Assert.Contains("x:Name=\"WriteReportToggle\"", runSetup);
        Assert.Contains("AutomationProperties.HelpText=\"关闭后仅完成检测并显示摘要，不生成 Excel 文件。\"", runSetup);
        Assert.Contains("RunSetupReadinessVisibility =>", main);
        Assert.Contains("RunSetupReadinessPolicy.ShouldShow(RunSetupReadiness)", main);
        Assert.Contains("RunSetupReadinessPolicy.ResolveText(RunSetupReadiness)", main);
        Assert.DoesNotContain(
            "RunStatusText.Completed",
            ReadSource("desktop/EDetection.Desktop.Core/Services/RunSetupReadinessPolicy.cs"));
        Assert.Contains("请选择输入目录", ReadSource("desktop/EDetection.Desktop.Core/Services/RunSetupReadinessPolicy.cs"));
        // Visibility now depends on the dirty flag, so the flag must notify it.
        Assert.Contains(
            "[NotifyPropertyChangedFor(nameof(RunSetupReadinessVisibility))]\n    [NotifyCanExecuteChangedFor(nameof(StartCommand))]\n    public partial bool IsDetectionConfigDirty",
            properties);

        Assert.Contains("WorkbenchDetailPreviewStatusVisibility =>", main);
        Assert.Contains("Visibility=\"{Binding WorkbenchDetailPreviewStatusVisibility}\"", workbench);
        Assert.Contains("DetailSortStatusVisibility =>", accessibility);
        Assert.Contains("Visibility=\"{Binding DetailSortStatusVisibility}\"", workbench);
        Assert.Contains("AutomationProperties.HelpText=\"按设备、问题和时间区间合并显示；选择列标题可排序。\"", workbench);
        Assert.Contains("NotifyPropertyChangedFor(nameof(DetailSortStatusVisibility))", properties);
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
