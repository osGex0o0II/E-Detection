using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class TextScalingContractTests
{
    [Fact]
    public void InlineStatusRowGrowsAndWrapsInsteadOfUsingAFixedTwentyDipHeight()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Controls/InlineStatusRow.xaml");

        Assert.DoesNotMatch("(?<!Min)Height=\"20\"", xaml);
        Assert.Contains("MinHeight=\"20\"", xaml);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", xaml);
        Assert.DoesNotContain("TextWrapping=\"NoWrap\"", xaml);
        Assert.DoesNotContain("TextTrimming=\"CharacterEllipsis\"", xaml);
    }

    [Fact]
    public void IconButtonsKeepTheirThirtyTwoDipHitArea()
    {
        var styles = ReadSource("desktop/EDetection.Desktop/Styles/Common.xaml");
        var button = Regex.Match(
            styles,
            @"<Style x:Key=""UtilityIconButtonStyle""[\s\S]*?</Style>").Value;

        Assert.NotEmpty(button);
        Assert.Contains("<Setter Property=\"Width\" Value=\"32\" />", button);
        Assert.Contains("<Setter Property=\"Height\" Value=\"32\" />", button);

        // The browse button attached to a path TextBox is the same 32 DIP
        // target.  It stretches to the text box height so 200% text cannot
        // leave a shorter hit area beside the grown field.
        var pathButton = Regex.Match(
            styles,
            @"<Style x:Key=""PathTrailingButtonStyle""[\s\S]*?</Style>").Value;
        Assert.NotEmpty(pathButton);
        Assert.Contains("<Setter Property=\"Width\" Value=\"32\" />", pathButton);
        Assert.Contains("<Setter Property=\"MinHeight\" Value=\"32\" />", pathButton);
        Assert.Contains("<Setter Property=\"VerticalAlignment\" Value=\"Stretch\" />", pathButton);
        Assert.Contains("<Setter Property=\"CornerRadius\" Value=\"0,4,4,0\" />", pathButton);
        Assert.Contains("<Setter Property=\"BorderThickness\" Value=\"0,1,1,1\" />", pathButton);
    }

    [Fact]
    public void StackedDetailFiltersAndCardHeaderFillTheirGrid()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        // Stacked filters put search on its own row across all columns and
        // severity/type/clear in three independent columns on row 1.
        Assert.Contains("x:Name=\"DetailFilterGrid\"", xaml);
        Assert.Contains("Place(DetailSearchBox, 0, 0, 5);", behind);
        Assert.Contains("Place(SeverityFilter, 1, 0);", behind);
        Assert.Contains("Place(IssueTypeFilter, 1, 1);", behind);
        Assert.Contains("Place(ClearDetailFiltersButton, 1, 2);", behind);
        Assert.Contains("DetailSearchBox.MaxWidth = double.PositiveInfinity;", behind);

        // Card header uses three equal star columns and fills each row with
        // explicit spans instead of leaving the hidden value column blank.
        Assert.Contains("Place(DetailHeaderValueButton, 0, 2);", behind);
        Assert.Contains("Place(DetailHeaderRecommendationButton, 1, 1, 2);", behind);
        Assert.Contains("Place(DetailHeaderDeviceButton, 1, 0, 3);", behind);
    }

    [Fact]
    public void DetailColumnsUseAutoWithMinimumWidthsAndTheActionRowStacks()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        Assert.Contains("x:Name=\"DetailHeaderSeverityColumn\" Width=\"Auto\" MinWidth=\"56\"", xaml);
        Assert.Contains("x:Name=\"DetailHeaderValueColumn\" Width=\"Auto\"", xaml);
        Assert.DoesNotContain("x:Name=\"DetailHeaderValueColumn\" Width=\"Auto\" MinWidth=\"72\"", xaml);
        Assert.Contains("x:Name=\"DetailIssueColumn\" Width=\"Auto\" MinWidth=\"120\"", xaml);
        Assert.Contains("<ColumnDefinition Width=\"Auto\" MinWidth=\"56\" />", xaml);
        Assert.Contains("WideDetailItemTemplateWithoutValue", xaml);
        Assert.Contains("CompactDetailItemTemplateWithoutValue", xaml);
        Assert.Contains("<ColumnDefinition Width=\"Auto\" MinWidth=\"76\" />", xaml);
        // The only remaining 72 DIP minimum is the runtime-log kind column;
        // the anomaly-value column no longer reserves that width when hidden.
        Assert.True(Regex.Matches(
            xaml,
            "<ColumnDefinition Width=\"Auto\" MinWidth=\"72\" />").Count == 1);
        Assert.Contains("DetailHeaderValueColumn.Width = !showValue", behind);
        Assert.Contains("DetailHeaderValueColumn.MinWidth = !showValue", behind);
        Assert.Contains("ApplyDetailLayout(cardDetail, showValue: ViewModel?.DetailOutputEnabled == true)", behind);
        Assert.Contains("var stackButtons = effectiveWidth < 520", behind);
        Assert.Contains("ApplyDetailFilterLayout(effectiveWidth < WideFilterWidth, stackButtons)", behind);
        Assert.Contains("DetailSearchColumn.Width = stacked", behind);
        Assert.Contains("Place(ClearDetailFiltersButton", behind);
        Assert.Contains("GetTextScaleFactor", behind);
        Assert.Contains("ReportActionsPanel.Orientation = stackButtons", behind);
    }

    [Fact]
    public void WorkbenchReportHistoryTabAndCompactDetailStayWithinThePane()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        // Report history is a result tab, not an input: it keeps search,
        // filter, empty state, open/locate/remove/clear and stable UIA ids.
        Assert.Contains("Header=\"报告历史\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportHistoryTab\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportHistorySearchBox\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportHistoryFilterComboBox\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportHistoryList\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"ReportHistoryEmptyState\"", workbench);
        Assert.Contains("Click=\"ClearRecentReports_Click\"", workbench);
        Assert.Contains("Click=\"RemoveSelectedReport_Click\"", workbench);
        Assert.DoesNotContain("ReportHistory", runSetup);

        // Two row templates keep the five columns from clipping at 200% text;
        // the header reflows instead of growing a horizontal scrollbar.
        Assert.Contains("x:Key=\"WideDetailItemTemplate\"", workbench);
        Assert.Contains("x:Key=\"CompactDetailItemTemplate\"", workbench);
        Assert.Contains("x:Name=\"DetailHeaderSecondRow\"", workbench);
        Assert.Contains("DetailTable.ItemTemplate = (DataTemplate)Resources[", behind);
        Assert.Contains("ApplyDetailLayout(cardDetail, showValue: ViewModel?.DetailOutputEnabled == true)", behind);
        Assert.Contains("ApplyReportHistoryLayout(effectiveWidth < WideFilterWidth, stackButtons)", behind);
        Assert.Contains("private async void ClearRecentReports_Click", behind);
        Assert.Contains("private async void RemoveSelectedReport_Click", behind);

        // Runtime log search owns a full row and the type filter wraps below it.
        Assert.Contains("x:Name=\"RuntimeLogFilterGrid\"", workbench);
        Assert.Contains("Place(ReportFilterComboBox, wrapFilters ? 1 : 0", behind);
    }

    [Fact]
    public void LongButtonLabelsUseWrappingGridsInsteadOfHorizontalStacks()
    {
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        foreach (var xaml in new[] { settings, runSetup, workbench })
        {
            Assert.Contains("TextWrapping=\"WrapWholeWords\"", xaml);
        }

        Assert.Contains("HorizontalContentAlignment=\"Stretch\"", settings);
        Assert.Contains("HorizontalContentAlignment=\"Stretch\"", runSetup);
        Assert.Contains("HorizontalContentAlignment=\"Stretch\"", workbench);
    }

    [Fact]
    public void SetupPaneKeepsContentSizedColumnsAndInlinePathRows()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml.cs");
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");

        // Report history moved to the workbench; the input rail no longer
        // carries its filter row or bounded list.
        Assert.DoesNotContain("ReportHistoryFilterGrid", runSetup);
        Assert.DoesNotContain("ReportHistoryList", runSetup);
        Assert.Contains("x:Name=\"ReportFilterColumn\" Width=\"Auto\" MinWidth=\"118\"", workbench);
        Assert.Contains("x:Name=\"ReportHistoryList\"", workbench);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", runSetup);
        Assert.Contains("ApplyResponsiveLayout(e.NewSize.Width)", behind);
        Assert.Contains("width / GetTextScaleFactor() < CompactSetupPaneWidth", behind);

        var inputGrid = Regex.Match(
            runSetup,
            @"<Grid x:Name=""InputPathGrid""[\s\S]*?</Grid>").Value;
        var outputGrid = Regex.Match(
            runSetup,
            @"<Grid x:Name=""OutputPathGrid""[\s\S]*?</Grid>").Value;
        Assert.NotEmpty(inputGrid);
        Assert.NotEmpty(outputGrid);

        foreach (var path in new[]
        {
            (Grid: inputGrid, TextBox: "InputDirectoryTextBox", Button: "InputDirectoryButton", Label: "输入目录", Browse: "选择输入目录", Binding: "InputDirectory"),
            (Grid: outputGrid, TextBox: "OutputDirectoryTextBox", Button: "OutputDirectoryButton", Label: "报告目录", Browse: "选择报告目录", Binding: "OutputDirectory")
        })
        {
            Assert.Contains("ColumnSpacing=\"0\"", path.Grid);
            Assert.DoesNotContain("<RowDefinition", path.Grid);
            Assert.Contains("<ColumnDefinition Width=\"*\" />", path.Grid);
            Assert.Contains("<ColumnDefinition Width=\"Auto\" />", path.Grid);
            Assert.Contains("x:Name=\"" + path.TextBox + "\"", path.Grid);
            Assert.Contains("CornerRadius=\"4,0,0,4\"", path.Grid);
            Assert.Contains("TextWrapping=\"NoWrap\"", path.Grid);
            Assert.Contains("AutomationProperties.Name=\"" + path.Label + "\"", path.Grid);
            Assert.DoesNotContain("AutomationProperties.HelpText=\"{Binding " + path.Binding + "}\"", path.Grid);
            Assert.DoesNotContain("ToolTipService.ToolTip=\"{Binding " + path.Binding + "}\"", path.Grid);
            Assert.Contains("x:Name=\"" + path.Button + "\"", path.Grid);
            Assert.Contains("Grid.Column=\"1\"", path.Grid);
            Assert.Contains("Style=\"{StaticResource PathTrailingButtonStyle}\"", path.Grid);
            Assert.Contains("AutomationProperties.Name=\"" + path.Browse + "\"", path.Grid);
            Assert.Contains("IsTextScaleFactorEnabled=\"False\"", path.Grid);
        }

        Assert.DoesNotContain("ApplyPathLayout(", behind);
        Assert.DoesNotContain("InputPathTextColumn", behind);
        Assert.DoesNotContain("OutputPathButtonColumn", behind);
        Assert.Contains("private async void BrowseInputDirectory_Click", behind);
        Assert.Contains("private async void BrowseOutputDirectory_Click", behind);
        Assert.Contains("new FolderPicker()", behind);
        Assert.Contains("PickSingleFolderAsync()", behind);
        Assert.Contains("ViewModel.InputDirectory = folder.Path;", behind);
        Assert.Contains("ViewModel.OutputDirectory = folder.Path;", behind);
        Assert.Contains("if (string.IsNullOrWhiteSpace(ViewModel.OutputDirectory))", behind);

        Assert.Contains("private const double SetupColumnRatio = 0.31;", shell);
        Assert.Contains("private const double MinSetupColumnWidth = 300;", shell);
        Assert.Contains("private const double MaxSetupColumnWidth = 340;", shell);
        Assert.Contains("width * SetupColumnRatio", shell);
        Assert.Contains("MinSetupColumnWidth", shell);
        Assert.Contains("MaxSetupColumnWidth", shell);
        Assert.Contains("SetupColumn.Width = new GridLength(setupColumnWidth);", shell);
        Assert.DoesNotContain("reduced ? 340 : 380", shell);
        Assert.DoesNotContain("new GridLength(380)", shell);
    }

    [Fact]
    public void SettingsResponsiveBreakpointsUseUnscaledEffectiveWidth()
    {
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var settingsView = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml.cs");

        Assert.Contains("SettingsContentStack.Padding.Left + SettingsContentStack.Padding.Right", responsive);
        Assert.Contains(
            "var effectiveWidth = Math.Max(0, contentWidth - horizontalPadding) / textScaleFactor;",
            responsive);
        Assert.Contains("ApplyDesktopNotificationLayout(", responsive);
        Assert.Contains("DesktopNotificationActionGrid,", responsive);
        Assert.Contains("_desktopNotificationStacked = effectiveWidth < NotificationCompactBreakpoint;", responsive);
        Assert.Contains("DesktopNotificationCard_SizeChanged", responsive);
        Assert.Contains("var stackThresholds = effectiveWidth < StackedThresholdBreakpoint;", responsive);
        Assert.Contains("AboutSection.SetSingleColumn(effectiveWidth < AboutCompactBreakpoint)", responsive);
        Assert.Contains("private const double NotificationCompactBreakpoint = 600;", settingsView);
        Assert.Contains("private const double AboutCompactBreakpoint = 560;", settingsView);
        // The header poem no longer reflows from the settings viewport.  Its
        // visibility is the shell's shared window-effective-width decision.
        Assert.DoesNotContain("ApplyHeaderPoetryLayout", responsive);
        Assert.DoesNotContain("GetHeaderEffectiveWidth", responsive);
        Assert.DoesNotContain("CompactHorizontalChromeDelta", responsive);
        Assert.Contains("TextWrapping=\"Wrap\"", xaml);
        Assert.DoesNotContain("MaxLines=\"2\"", ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml"));
    }

    [Fact]
    public void PoetryHeaderVisibilityIsSharedAndSourceStaysVisibleAtTwoHundredPercent()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml.cs");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var settings = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");

        // 920 DIP at 200% text is 460 effective DIP, below the shared 900
        // threshold, so both page headers must collapse the poem.  The source
        // line is never folded away by height; it stays with the poem.
        Assert.Contains("width / GetTextScaleFactor()", shell);
        Assert.Contains("CompactShellWidth - PoetryVisibilityHysteresisDip", shell);
        Assert.Contains("ViewModel is not { EnablePoetryStatus: true }", shell);
        Assert.DoesNotContain("|| viewModel.IsRunning", shell);
        Assert.Contains("PoetryPanel.SetPresent(showPoetry, animationsEnabled);", shell);
        Assert.Contains("ShellSettings.SetPoetryStatusVisibility(showPoetry, animationsEnabled);", shell);
        Assert.Contains("PoetryPanel.ShowSource = true;", shell);
        Assert.DoesNotContain("showSource = !IsCompactHeight", shell);

        Assert.Contains("public void SetPoetryStatusVisibility(bool visible, bool animationsEnabled)", responsive);
        Assert.Contains("SettingsHeaderPoetryPanel.SetPresent(visible, animationsEnabled);", responsive);
        Assert.Contains("SettingsHeaderPoetryPanel.ShowSource = true;", responsive);
        Assert.DoesNotContain("SetPoetryStatusVisibility(bool visible, bool showSource)", responsive);
        Assert.DoesNotContain("ApplyHeaderPoetryLayout", responsive);
        Assert.DoesNotContain("SettingsHeaderPoetryRow", settings);
        Assert.DoesNotContain("SettingsHeaderPoetryColumn", settings);
    }

    [Fact]
    public void RunTelemetryTwoByTwoKeepsTextWrappedAndTheBarStretched()
    {
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs");

        Assert.Contains("x:Name=\"RunTelemetryPanel\"", workbench);
        Assert.Contains("RowSpacing=\"14\"", workbench);
        Assert.Contains("ColumnSpacing=\"8\"", workbench);
        Assert.Contains("Text=\"{Binding RunTelemetry.ProgressDetailText}\"", workbench);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", workbench);
        Assert.Contains("Text=\"{Binding TelemetryProgressPercentText}\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"RunTelemetryProgressPercentText\"", workbench);
        Assert.Contains("AutomationProperties.AutomationId=\"RunTelemetryProgressBar\"", workbench);
        Assert.DoesNotContain("StatusProgressVisibility", workbench);
        Assert.DoesNotContain("WorkbenchProgressText", workbench);
        Assert.DoesNotContain("MinHeight=\"20\"", workbench);
        Assert.Contains("HorizontalAlignment=\"Stretch\"", workbench);
        Assert.DoesNotContain(" Width=\"160\"", workbench);
        Assert.DoesNotContain("ApplyTelemetryLayout", behind);
        Assert.DoesNotContain("SetThreeColumnGrid", behind);
    }

    [Fact]
    public void RunSetupReadinessKeepsTheFullHintAndNoManualSaveAction()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");

        Assert.DoesNotContain("MaxLines=", runSetup);
        Assert.Contains("Text=\"{Binding RunSetupReadinessDetailText}\"", runSetup);
        Assert.Contains("ToolTipService.ToolTip=\"{Binding RunSetupReadinessDetailText}\"", runSetup);
        Assert.DoesNotContain("Content=\"去保存\"", runSetup);
        Assert.DoesNotContain("ApplyDetectionSettingsCommand", runSetup);
        Assert.DoesNotContain("DetectionSaveActionVisibility", runSetup);
    }

    [Fact]
    public void NoHorizontalScrollIsEnabledForDenseLists()
    {
        var runSetup = ReadSource("desktop/EDetection.Desktop/Views/RunSetupView.xaml");
        var workbench = ReadSource("desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml");

        Assert.Contains("HorizontalScrollBarVisibility=\"Disabled\"", runSetup);
        Assert.Contains("ScrollViewer.HorizontalScrollBarVisibility=\"Disabled\"", workbench);
        Assert.Contains("HorizontalScrollMode=\"Disabled\"", runSetup);
        Assert.Contains("ScrollViewer.HorizontalScrollMode=\"Disabled\"", workbench);
    }

    [Fact]
    public void DenseViewsReapplyResponsiveLayoutWhenTextScaleChanges()
    {
        foreach (var path in new[]
                 {
                     "desktop/EDetection.Desktop/Views/RunSetupView.xaml.cs",
                     "desktop/EDetection.Desktop/Views/DetectionWorkbenchView.xaml.cs",
                     "desktop/EDetection.Desktop/Views/AppShellView.xaml.cs",
                 })
        {
            var source = ReadSource(path);
            Assert.Contains("TextScaleFactorChanged", source);
            Assert.Contains("ApiInformation.IsEventPresent", source);
            Assert.Contains("DispatcherQueue.TryEnqueue", source);
            Assert.Contains("Unloaded +=", source);
        }
    }

    [Fact]
    public void SettingsFeedbackUsesANonMeasuringOverlayBelowTheHeader()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var feedback = Regex.Match(
            xaml,
            @"<InfoBar x:Name=""SettingsFeedbackBar""[\s\S]*?/>").Value;
        var layer = Regex.Match(
            xaml,
            @"<Canvas x:Name=""SettingsFeedbackLayer""[\s\S]*?</Canvas>").Value;
        var header = Regex.Match(
            xaml,
            @"<Border x:Name=""SettingsHeaderBand""[\s\S]*?</Grid>\s*</Border>").Value;

        Assert.NotEmpty(feedback);
        Assert.NotEmpty(layer);
        Assert.NotEmpty(header);
        Assert.DoesNotContain(feedback, header, StringComparison.Ordinal);
        Assert.Contains(feedback, layer, StringComparison.Ordinal);
        Assert.Contains("Grid.Row=\"1\"", layer);
        Assert.Contains("HorizontalAlignment=\"Left\"", feedback);
        Assert.Contains("MaxWidth=\"560\"", feedback);

        // The overlay lives after the navigation so it can paint above the
        // content column, but it is a zero-measure Canvas anchored to the far
        // right and never covers the navigation rail or the header.
        var navigationIndex = xaml.IndexOf("x:Name=\"SettingsNavigation\"", StringComparison.Ordinal);
        var layerIndex = xaml.IndexOf("x:Name=\"SettingsFeedbackLayer\"", StringComparison.Ordinal);
        Assert.True(layerIndex > navigationIndex);
        Assert.Contains("Canvas.SetLeft(", ReadSource(
            "desktop/EDetection.Desktop/Views/SettingsView.Feedback.cs"));
    }

    [Fact]
    public void SettingsFeedbackTimerUsesSeverityDurationsAndPausesOnInteraction()
    {
        var feedback = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Feedback.cs");
        var properties = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs");
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");

        Assert.Contains("TimeSpan.FromSeconds(8)", feedback);
        Assert.Contains("TimeSpan.FromSeconds(12)", feedback);
        Assert.Contains("DispatcherQueue.CreateTimer()", feedback);
        Assert.Contains("SettingsFeedbackVersion", feedback);
        Assert.Contains("PointerEntered=\"SettingsFeedbackBar_PointerEntered\"", ReadSource(
            "desktop/EDetection.Desktop/Views/SettingsView.xaml"));
        Assert.Contains("LostFocus=\"SettingsFeedbackBar_LostFocus\"", ReadSource(
            "desktop/EDetection.Desktop/Views/SettingsView.xaml"));
        Assert.Contains("DismissSettingsFeedback();", ReadSource(
            "desktop/EDetection.Desktop/Views/SettingsView.xaml.cs"));
        Assert.Contains("DisposeSettingsFeedback();", ReadSource(
            "desktop/EDetection.Desktop/Views/SettingsView.xaml.cs"));
        Assert.Contains("public partial int SettingsFeedbackVersion", properties);
        Assert.Contains("SettingsFeedbackVersion++;", persistence);
    }

    [Fact]
    public void InlineStatusIconsShareOneCenteredSixteenDipContainer()
    {
        var row = ReadSource("desktop/EDetection.Desktop/Controls/InlineStatusRow.xaml");

        Assert.Contains("<Grid Width=\"16\"", row);
        Assert.Contains("Height=\"16\"", row);
        Assert.Contains("UseLayoutRounding=\"True\"", row);
        Assert.Contains("FontSize=\"12\"", row);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", row);
        Assert.DoesNotContain("VerticalAlignment=\"Top\"", row);
        Assert.Equal(4, Regex.Matches(row, "VerticalAlignment=\"Center\"").Count);
    }

    [Fact]
    public void PushChannelRowsStackAtTwoHundredPercentTextWithoutHorizontalScrolling()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");
        var behind = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml.cs");

        Assert.Contains("x:Name=\"PushChannelSummaryGrid\"", xaml);
        Assert.Contains("x:Name=\"PushChannelActionsPanel\"", xaml);
        Assert.Contains("Visibility=\"{Binding ExpandedVisibility}\"", xaml);
        Assert.Contains("Style=\"{StaticResource PushChannelCardStyle}\"", xaml);
        Assert.Contains("TextWrapping=\"WrapWholeWords\"", xaml);
        Assert.Contains("PasswordBox Password=\"{Binding PendingSecret, Mode=TwoWay}\"", xaml);
        Assert.Contains("AddPushChannelButton", xaml);
        Assert.Contains("AddPushChannelToolbarButton", xaml);
        Assert.Contains("PushPolicyRow", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"PushChannelList\"", xaml);
        Assert.DoesNotContain("HorizontalScrollBarVisibility=\"Auto\"", xaml);
        Assert.DoesNotContain("Width=\"960\"", xaml);
        Assert.DoesNotContain("Width=\"420\"", xaml);

        Assert.Contains("StackedSummaryWidth = 460", behind);
        Assert.Contains("width / GetTextScaleFactor() < StackedSummaryWidth", behind);
        Assert.Contains("ApplySummaryGridLayout", behind);
        Assert.Contains("grid.RowDefinitions[1].Height = stacked", behind);
        Assert.Contains("Grid.SetRow(actions, stacked ? 1 : 0)", behind);
        Assert.Contains("TextScaleFactorChanged", behind);
        Assert.Contains("ApiInformation.IsEventPresent", behind);
        Assert.Contains("DispatcherQueue.TryEnqueue", behind);
        Assert.Contains("Unloaded +=", behind);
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
