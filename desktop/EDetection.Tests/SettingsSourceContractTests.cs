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
    public void RunningBannerLockMessageMatchesDisabledThresholdAndRuleEditors()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var rules = ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml");

        Assert.Contains("检测正在运行：检测阈值与检测规则暂时锁定", settings);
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
    public void DetectionConfigStatusOnlyUsesTheFourPathFreeStates()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var status = Regex.Match(
            commands,
            @"public string DetectionConfigStatusText[\s\S]*?;\s*\n",
            RegexOptions.Singleline).Value;

        Assert.NotEmpty(status);
        Assert.Contains("检测设置尚未载入", status);
        Assert.Contains("导入尚未应用", status);
        Assert.Contains("有未保存修改", status);
        Assert.Contains("检测设置已载入", status);
        Assert.DoesNotContain("FormatPathLeaf", status);
        Assert.DoesNotContain("当前文件", status);
        Assert.DoesNotContain("待选择", status);
        Assert.DoesNotContain("另存为", status);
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
    public void ApplyOnlyAppearsOnTheDetectionCategoryAndTheHintOpensItsContent()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var navigation = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Navigation.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var header = Regex.Match(
            xaml,
            @"<Grid x:Name=""SettingsHeaderLayout""[\s\S]*?</Grid>").Value;

        Assert.NotEmpty(header);
        Assert.Contains("x:Name=\"SettingsBackButton\"", header);
        Assert.Contains("x:Name=\"ApplyDetectionSettingsButton\"", header);
        Assert.Contains("x:Name=\"SettingsPageTitle\"", header);

        // The persistent footer is gone; only the transient feedback InfoBar
        // remains below the navigation content.
        Assert.DoesNotContain("x:Name=\"SettingsFooter\"", xaml);
        Assert.DoesNotContain("x:Name=\"SettingsFooterButtonGrid\"", xaml);
        Assert.DoesNotContain("x:Name=\"SettingsFooterHint\"", xaml);
        Assert.DoesNotContain("SettingsFooterHint", responsive);
        Assert.DoesNotContain("SettingsCompactFooterHint", xaml);
        Assert.DoesNotContain("FooterHintMinimumWidth", responsive);

        // The manual-save hint opens the Detection content instead of owning
        // a footer row, and it is not duplicated in another category.
        var hintIndex = xaml.IndexOf("x:Name=\"SettingsApplyHint\"", StringComparison.Ordinal);
        var thresholdsIndex = xaml.IndexOf("x:Name=\"ThresholdsSection\"", StringComparison.Ordinal);
        Assert.True(hintIndex > 0, "The Detection apply hint is missing.");
        Assert.True(hintIndex < thresholdsIndex, "The apply hint must open the Detection content.");
        Assert.Contains("Text=\"{Binding DetectionApplyHintText}\"", xaml);
        Assert.Contains("TextWrapping=\"Wrap\"", xaml);

        Assert.Contains("ApplyDetectionSettingsButton.Visibility = _isDetectionCategory", navigation);
        Assert.Contains("_isDetectionCategory = string.Equals(", navigation);
        Assert.Contains("检测设置修改后点击“应用”；其他设置自动保存", commands);
        Assert.Contains("检测运行中：运行结束后可应用；其他设置自动保存", commands);
        Assert.DoesNotContain("需手动应用", xaml);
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
    public void AboutIsTheSeventhSelectableNavigationItemWithSearchEntries()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var menu = Regex.Match(
            xaml,
            @"<NavigationView.MenuItems>[\s\S]*?</NavigationView.MenuItems>").Value;

        Assert.NotEmpty(menu);
        Assert.Equal(7, Regex.Matches(menu, "<NavigationViewItem ").Count);
        var expectedOrder = new[]
        {
            "DefaultsSection",
            "ReportsSection",
            "WindowSection",
            "NotificationsSection",
            "LlmSection",
            "UpdatesSection",
            "AboutSection",
        };
        var lastIndex = -1;
        foreach (var tag in expectedOrder)
        {
            var index = menu.IndexOf($"Tag=\"{tag}\"", StringComparison.Ordinal);
            Assert.True(index > lastIndex, $"Navigation item '{tag}' is missing or out of order.");
            lastIndex = index;
        }

        Assert.Contains("AutomationProperties.AutomationId=\"SettingsNav_About\"", menu);
        Assert.Contains("Glyph=\"&#xE946;\"", menu);
        Assert.Contains("x:Name=\"AboutCategoryPanel\"", xaml);
        foreach (var title in new[] { "关于", "电脑配置", "构建信息", "仓库地址" })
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
            "SettingsNav_Maintenance",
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
    public void MaintenanceCategoryOnlyKeepsUpdatesAndAboutHasItsOwnSection()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        Assert.DoesNotContain("x:Name=\"AdvancedSection\"", settings);
        Assert.Contains("x:Name=\"UpdatesSection\"", settings);
        Assert.Contains("Content=\"应用更新\"", settings);
        Assert.Contains("Content=\"智能助手\"", settings);
        Assert.Contains("x:Name=\"AboutCategoryPanel\"", settings);
        Assert.Contains("x:Name=\"AboutSection\"", settings);
        Assert.Contains("x:Name=\"AboutMaintenanceSection\"", settings);
        Assert.Contains("Text=\"维护与安全\"", settings);
        Assert.DoesNotContain("AboutSectionTitle", about);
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
    public void NavigationPaneKeepsSearchAndMovesAboutIntoTheMenuItems()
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
        Assert.DoesNotContain("<NavigationView.PaneFooter>", xaml);
        Assert.DoesNotContain("<NavigationView.FooterMenuItems>", xaml);
        Assert.DoesNotContain("x:Name=\"SettingsAboutButton\"", xaml);
        Assert.Contains("Tag=\"AboutSection\" Content=\"关于\"", xaml);
        Assert.Contains("Glyph=\"&#xE946;\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"关于\"", xaml);
        Assert.Contains("DetectionApplyHintText", xaml);
        Assert.Contains("MinWidth=\"0\"", xaml);
        Assert.Contains("HorizontalAlignment=\"Stretch\"", xaml);
        Assert.Contains("\"AboutSection\" => AboutCategoryPanel", navigation);
    }

    [Fact]
    public void HeaderActionsUseNativePlacementMinimumSizesAndEllipsis()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var header = Regex.Match(
            xaml,
            @"<Grid x:Name=""SettingsHeaderLayout""[\s\S]*?</Grid>").Value;

        Assert.NotEmpty(header);
        Assert.Equal(3, Regex.Matches(header, "<ColumnDefinition").Count);
        Assert.Contains("x:Name=\"SettingsBackButton\"", header);
        Assert.Contains("Click=\"BackButton_Click\"", header);
        Assert.Contains("x:Name=\"ApplyDetectionSettingsButton\"", header);
        Assert.Contains("AutomationProperties.Name=\"应用检测设置\"", header);
        Assert.Contains("Style=\"{StaticResource AccentButtonStyle}\"", header);
        Assert.Contains("TextTrimming=\"CharacterEllipsis\"", header);
        Assert.Contains("TextWrapping=\"NoWrap\"", header);

        var backButton = Regex.Match(
            header,
            "<Button x:Name=\"SettingsBackButton\"[\\s\\S]*?>").Value;
        var applyButton = Regex.Match(
            header,
            "<Button x:Name=\"ApplyDetectionSettingsButton\"[\\s\\S]*?>").Value;
        Assert.NotEmpty(backButton);
        Assert.NotEmpty(applyButton);

        // Back is a persistent 32x32 icon action; Apply keeps its text,
        // minimum target and accent style while remaining detection-only.
        Assert.Contains("Width=\"32\"", backButton);
        Assert.Contains("Height=\"32\"", backButton);
        Assert.Contains("MinWidth=\"32\"", backButton);
        Assert.Contains("MinHeight=\"32\"", backButton);
        Assert.Contains("AutomationProperties.AutomationId=\"SettingsBackButton\"", backButton);
        Assert.Contains("AutomationProperties.Name=\"返回工作台\"", backButton);
        Assert.DoesNotContain("Visibility=", backButton);
        Assert.Contains("MinWidth=\"128\"", applyButton);
        Assert.Contains("MinHeight=\"40\"", applyButton);
        Assert.Contains("Padding=\"12,8\"", applyButton);
        Assert.Contains("Visibility=\"Collapsed\"", applyButton);
        Assert.Contains("Text=\"应用\"", header);
        Assert.DoesNotContain(" Width=\"", applyButton);
        Assert.DoesNotContain(" Height=\"", applyButton);
        Assert.True(
            Regex.Matches(header, "IsTextScaleFactorEnabled=\"False\"").Count >= 1,
            "Header glyph icons must not grow with the system text scale factor.");
        Assert.Contains("IsTextScaleFactorEnabled=\"False\"", header);

        // The content owns the old footer space: no footer layout code and a
        // stable 24 DIP bottom padding in both density modes.
        Assert.DoesNotContain("FooterStackedBreakpoint", responsive);
        Assert.DoesNotContain("Grid.SetRow(SettingsFooterButtonGrid", responsive);
        Assert.DoesNotContain("ApplyFooterButtonLayout", responsive);
        Assert.Contains("new Thickness(0, 0, 16, 24)", responsive);
        Assert.Contains("new Thickness(0, 0, 12, 24)", responsive);
        Assert.Contains("GetTextScaleFactor", responsive);
        Assert.DoesNotContain(".MinWidth = compact", responsive);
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
        Assert.Contains("IsOn=\"{Binding WriteReport, Mode=TwoWay}\"", runSetup);
        Assert.Contains("AutomationProperties.AutomationId=\"WriteReportDescription\"", runSetup);
        Assert.Contains("关闭后仅完成检测并显示摘要", runSetup);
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
        Assert.Contains("Header=\"更新状态\"", settings);
        Assert.Contains("版本信息在“关于”中查看", settings);
        Assert.DoesNotContain("Text=\"{Binding UpdateStatusText}\"", settings);
        Assert.Contains("Text=\"{Binding About.ProductVersion}\"", about);
        Assert.DoesNotContain("当前版本", settings);
    }

    [Fact]
    public void ConnectionAndNotificationTestsOnlyUseInlineStatus()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");

        Assert.DoesNotContain("ShowSettingsFeedback($\"LLM 连接测试", commands);
        Assert.DoesNotContain("ShowSettingsFeedback(\"已发送桌面通知测试", commands);
        Assert.DoesNotContain("ShowSettingsFeedback(\"测试推送已发送", commands);
        Assert.DoesNotContain("ShowSettingsFeedback($\"测试推送失败", commands);
        Assert.Contains("DesktopNotificationTestStatus.Succeed(", commands);
        Assert.Contains("LlmConnectionStatus.Fail(", commands);
        Assert.Contains("AutomationProperties.AutomationId=\"DesktopNotificationTestStatus\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"LlmConnectionStatus\"", xaml);
    }

    [Fact]
    public void AboutCopyIncludesDesktopHealthAndSystemSnapshot()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var copy = Regex.Match(
            commands,
            @"private async Task CopyAboutDiagnosticsAsync\(\)[\s\S]*?AddLog\(""状态检查"", ""已复制脱敏诊断信息。""\);",
            RegexOptions.Singleline).Value;

        Assert.NotEmpty(copy);
        Assert.Contains("await About.EnsureLoadedAsync();", copy);
        foreach (var required in new[]
                 {
                     "DesktopHealth.SummaryText",
                     "DesktopHealth.NotificationText",
                     "DesktopHealth.StartupText",
                     "DesktopHealth.SettingsText",
                     "DesktopHealth.PackageText",
                     "DesktopHealth.BackendText",
                     "About.OsName",
                     "About.CpuName",
                     "About.Memory",
                     "About.Architecture",
                     "About.InstallMode",
                     "About.CommitText",
                     "DiagnosticsRedactor.Redact",
                 })
        {
            Assert.Contains(required, copy);
        }
    }

    [Fact]
    public void RunAndAboutDiagnosticsUseSeparateCommands()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        Assert.Contains("private void CopyRunDiagnostics()", commands);
        Assert.Contains("Diagnostics.BuildClipboardText()", commands);
        Assert.DoesNotContain("About.EnsureLoadedAsync()", Regex.Match(
            commands,
            @"private void CopyRunDiagnostics\(\)[\s\S]*?private async Task CopyAboutDiagnosticsAsync",
            RegexOptions.Singleline).Value);
        Assert.Contains("Command=\"{Binding CopyRunDiagnosticsCommand}\"", workbench);
        Assert.Contains("Command=\"{Binding CopyRunDiagnosticsCommand}\"", runSetup);
        Assert.Contains("Command=\"{Binding CopyAboutDiagnosticsCommand}\"", about);
        Assert.DoesNotContain("Command=\"{Binding CopyDiagnosticsCommand}\"", workbench + runSetup + about);
    }

    [Fact]
    public void AboutHealthDescribesDetectorAvailabilityAndDevelopmentPackages()
    {
        var health = ReadSource("desktop/EDetection.Desktop/Services/DesktopHealthService.cs");
        var packageHealth = ReadSource("desktop/EDetection.Desktop.Core/Services/DesktopPackageHealth.cs");

        Assert.Contains("检测功能可用", health);
        Assert.DoesNotContain("const string backendText = \"检测功能\";", health);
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
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");

        foreach (var title in new[]
                 {
                     "关闭窗口时隐藏到托盘",
                     "启动时隐藏到托盘",
                     "登录后自动启动",
                     "桌面通知",
                     "启用智能助手",
                     "启用 ntfy 推送",
                     "启用 Bark 推送",
                     "检查更新",
                     "获取更新",
                     "生成 Excel 报告",
                     "重置设置",
                     "清除已保存的密钥",
                     "诗词来源",
                     "诗词语言",
                     "LLM 模型",
                     "ntfy 主题（Topic）",
                     "ntfy 优先级",
                     "Bark 分组",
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
                     "启用 ntfy 推送",
                     "启用 Bark 推送",
                     "ntfy 主题（Topic）",
                     "Bark 分组",
                 })
        {
            Assert.Contains($"Header=\"{header}\"", xaml);
        }

        Assert.Contains("Header=\"生成 Excel 报告\"", runSetup);
        Assert.Contains("Header=\"生成 Excel 报告\"", xaml);
        Assert.DoesNotContain("IsOn=\"{Binding WriteReport", xaml);
    }

    [Fact]
    public void RuleCheckBoxesCommitWithApplyAndDetailOutputStillDrivesThePreview()
    {
        var rules = ReadSource("desktop/EDetection.Desktop/Views/Settings/DetectionRulesSettingsSection.xaml");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var comparer = ReadSource("desktop/EDetection.Desktop.Core/Models/DetectionConfigSettingsComparer.cs");

        Assert.Equal(4, Regex.Matches(rules, "<CheckBox ").Count);
        Assert.DoesNotContain("ToggleSwitch", rules);
        foreach (var binding in new[]
                 {
                     "CurrentOverloadEnabled",
                     "CurrentUnbalanceEnabled",
                     "PowerFactorEnabled",
                     "DetailOutputEnabled",
                 })
        {
            Assert.Contains($"IsChecked=\"{{Binding {binding}, Mode=TwoWay}}\"", rules);
            Assert.Contains($"partial void On{binding}Changed(bool value) => RefreshDetectionConfigDirty();", properties);
            Assert.Contains(binding, comparer);
        }

        Assert.Contains("DetailValueColumnVisibility", properties);
        Assert.Contains("DetailOutputEnabled", properties);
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
