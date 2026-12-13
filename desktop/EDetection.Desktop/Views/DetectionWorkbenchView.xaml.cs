using System.ComponentModel;
using System.Numerics;
using System.Runtime.InteropServices;
using EDetection.Desktop.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation.Metadata;
using Windows.UI.ViewManagement;

namespace EDetection.Desktop.Views;

public sealed partial class DetectionWorkbenchView : UserControl
{
    private const double TelemetryEntranceOffset = 12;
    private const double ActionEntranceOffset = 8;
    private const double TabContentTranslationDistance = 8;
    private static readonly TimeSpan TabContentFadeDuration = TimeSpan.FromMilliseconds(167);

    private readonly MotionSettings _motionSettings = new();
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private int _tabContentFadeGeneration;
    private bool? _lastCompactHeight;
    // The workbench is sized by its own pane, not by the shell.  These
    // thresholds keep each dense region readable independently: metrics fit
    // four-across much earlier than the two risk panels or the filter row.
    private const double WideMetricsWidth = 700;
    private const double WideRiskWidth = 900;
    private const double WideFilterWidth = 720;
    private const double WideTelemetryWidth = 800;
    private const double WideDetailWidth = 620;
    private string? _lastDetailTemplateKey;
    private EDetection.Desktop.ViewModels.MainViewModel? _observedViewModel;
    private bool _textScaleEventSubscribed;

    private EDetection.Desktop.ViewModels.MainViewModel? ViewModel =>
        DataContext as EDetection.Desktop.ViewModels.MainViewModel;

    private void DetailActionsFlyout_Opening(object sender, object e)
    {
        CopyDetailPathMenuItem.IsEnabled = ViewModel?.CopySelectedDetailSourcePathCommand.CanExecute(null) == true;
        CopyFilteredDetailsMenuItem.IsEnabled = ViewModel?.CopyFilteredDetailsCommand.CanExecute(null) == true;
        ExplainSelectedDetailMenuItem.IsEnabled = ViewModel?.ExplainSelectedDetailCommand.CanExecute(null) == true;
    }

    private void CopyDetailPathMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var command = ViewModel?.CopySelectedDetailSourcePathCommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void CopyFilteredDetailsMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var command = ViewModel?.CopyFilteredDetailsCommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private void ExplainSelectedDetailMenuItem_Click(object sender, RoutedEventArgs e)
    {
        var command = ViewModel?.ExplainSelectedDetailCommand;
        if (command?.CanExecute(null) == true) command.Execute(null);
    }

    private async void ClearRecentReports_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel?.ClearRecentReportsCommand.CanExecute(null) != true)
            {
                return;
            }

            if (await ConfirmationDialog.ConfirmDestructiveActionAsync(
                    XamlRoot,
                    this,
                    "清空报告历史？",
                    "将清除历史列表，不会删除磁盘上的 Excel 报告。",
                    "清空历史"))
            {
                ViewModel?.ClearRecentReportsCommand.Execute(null);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // A second dialog or a torn-down XamlRoot must not crash the shell.
            PickerFailureFeedback.Report(ViewModel, "无法显示清空确认对话框", ex);
        }
    }

    private async void RemoveSelectedReport_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (ViewModel?.RemoveSelectedReportCommand.CanExecute(null) != true)
            {
                return;
            }

            // Removing an entry is not undoable, so it asks first.
            if (await ConfirmationDialog.ConfirmDestructiveActionAsync(
                    XamlRoot,
                    this,
                    "移除选中报告？",
                    "只会从历史列表中移除该条目，不会删除磁盘上的 Excel 报告。",
                    "移除"))
            {
                ViewModel?.RemoveSelectedReportCommand.Execute(null);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            PickerFailureFeedback.Report(ViewModel, "无法显示移除确认对话框", ex);
        }
    }

    public DetectionWorkbenchView()
    {
        InitializeComponent();
        ApplyMotionTransitions();
        _motionSettings.AnimationsEnabledChanged += MotionSettings_AnimationsEnabledChanged;
        SubscribeTextScaleChanges();
        DataContextChanged += DetectionWorkbenchView_DataContextChanged;
        Unloaded += DetectionWorkbenchView_Unloaded;
    }

    private void MotionSettings_AnimationsEnabledChanged(object? sender, EventArgs e) =>
        ApplyMotionTransitions();

    private void DetectionWorkbenchView_Unloaded(object sender, RoutedEventArgs e)
    {
        UnsubscribeTextScaleChanges();
        _motionSettings.AnimationsEnabledChanged -= MotionSettings_AnimationsEnabledChanged;
        _motionSettings.Dispose();
        if (_observedViewModel is not null)
        {
            _observedViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _observedViewModel = null;
        }
    }

    private void DetectionWorkbenchView_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_observedViewModel is not null)
        {
            _observedViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _observedViewModel = null;
        }

        if (args.NewValue is EDetection.Desktop.ViewModels.MainViewModel viewModel)
        {
            viewModel.PropertyChanged += ViewModel_PropertyChanged;
            _observedViewModel = viewModel;
        }

        ApplyResponsiveLayout(Root.ActualWidth);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EDetection.Desktop.ViewModels.MainViewModel.DetailOutputEnabled))
        {
            DispatcherQueue.TryEnqueue(() => ApplyResponsiveLayout(Root.ActualWidth));
        }
    }

    private void SubscribeTextScaleChanges()
    {
        // TextScaleFactorChanged exists on Windows 10 1803 and later, but the
        // event probe keeps the 1809 minimum honest and mirrors MotionSettings.
        if (!ApiInformation.IsEventPresent(
                "Windows.UI.ViewManagement.UISettings",
                "TextScaleFactorChanged"))
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged += UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = true;
    }

    private void UnsubscribeTextScaleChanges()
    {
        if (!_textScaleEventSubscribed)
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged -= UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = false;
    }

    private void UiSettings_TextScaleFactorChanged(
        UISettings sender,
        object args) =>
        DispatcherQueue.TryEnqueue(() => ApplyResponsiveLayout(Root.ActualWidth));

    private void ApplyMotionTransitions()
    {
        var animationsEnabled = _motionSettings.AnimationsEnabled;
        SetEntranceTransition(RunTelemetryPanel, animationsEnabled, TelemetryEntranceOffset);
        SetEntranceTransition(CompletionActionsPanel, animationsEnabled, ActionEntranceOffset);
        SetEntranceTransition(FailureActionsPanel, animationsEnabled, ActionEntranceOffset);
        if (!animationsEnabled)
        {
            ResetTabContentFade();
        }
    }

    private void WorkbenchTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not TabView { SelectedItem: TabViewItem { Content: UIElement content } })
        {
            return;
        }

        var generation = ++_tabContentFadeGeneration;
        if (!_motionSettings.AnimationsEnabled)
        {
            content.OpacityTransition = null;
            content.Opacity = 1;
            content.TranslationTransition = null;
            content.Translation = Vector3.Zero;
            return;
        }

        // The tab content controls stay alive across switches; fading and
        // lightly lifting the same instance keeps list selection, scroll
        // offsets and UIA peers intact.  Initial values are committed before
        // the transitions are attached so the tab cannot flash at full
        // opacity/zero offset for one frame.
        content.OpacityTransition = null;
        content.TranslationTransition = null;
        content.Opacity = 0;
        content.Translation = new Vector3(0, (float)TabContentTranslationDistance, 0);
        content.OpacityTransition = new ScalarTransition { Duration = TabContentFadeDuration };
        content.TranslationTransition = new Vector3Transition { Duration = TabContentFadeDuration };
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation == _tabContentFadeGeneration)
            {
                content.Opacity = 1;
                content.Translation = Vector3.Zero;
            }
        });
    }

    private void ResetTabContentFade()
    {
        _tabContentFadeGeneration++;
        if (WorkbenchTabs is null)
        {
            return;
        }

        foreach (var item in WorkbenchTabs.TabItems.OfType<TabViewItem>())
        {
            if (item.Content is UIElement content)
            {
                content.OpacityTransition = null;
                content.Opacity = 1;
                content.TranslationTransition = null;
                content.Translation = Vector3.Zero;
            }
        }
    }

    private static void SetEntranceTransition(UIElement element, bool enabled, double verticalOffset)
    {
        element.Transitions ??= new TransitionCollection();
        element.Transitions.Clear();
        if (!enabled)
        {
            return;
        }

        element.Transitions.Add(new EntranceThemeTransition
        {
            FromVerticalOffset = verticalOffset,
            IsStaggeringEnabled = false,
        });
    }

    // The detail table's header sits outside the ListView, so a vertical
    // scrollbar appearing on demand narrows only the rows and every column
    // drifts out of alignment.  Mirror the real scrollbar width onto the
    // header's right inset instead of guessing a fixed value.
    private void DetailTable_Loaded(object sender, RoutedEventArgs e) =>
        SyncDetailHeaderInset();

    private void DetailTable_SizeChanged(object sender, SizeChangedEventArgs e) =>
        SyncDetailHeaderInset();

    private void SyncDetailHeaderInset()
    {
        var scrollViewer = FindDescendant<ScrollViewer>(DetailTable);
        if (scrollViewer is null)
        {
            return;
        }

        var inset = scrollViewer.ComputedVerticalScrollBarVisibility == Visibility.Visible
            ? scrollViewer.ActualWidth - scrollViewer.ViewportWidth
            : 0;
        if (double.IsNaN(inset) || inset <= 0 || inset > 40)
        {
            inset = 0;
        }

        if (Math.Abs(DetailHeaderGrid.Margin.Right - inset) > 0.5)
        {
            DetailHeaderGrid.Margin = new Thickness(0, 0, inset, 0);
        }
    }

    private static T? FindDescendant<T>(DependencyObject root)
        where T : DependencyObject
    {
        var childCount = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < childCount; i++)
        {
            var child = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    /// <summary>
    /// The workbench lives inside the shell's scroll viewer, so its own
    /// ActualHeight is the full content height rather than the visible
    /// viewport.  The shell passes the compact-height decision down instead.
    /// </summary>
    public void SetCompactHeight(bool compact)
    {
        if (_lastCompactHeight == compact)
        {
            return;
        }

        _lastCompactHeight = compact;
        var cardPadding = new Thickness(compact ? 12 : 16);
        foreach (var card in new[]
                 {
                     ProcessedMetricCard,
                     AnomalyFilesMetricCard,
                     AnomalyRecordsMetricCard,
                     SkippedMetricCard,
                     ActivityCard,
                     RiskCard,
                     DetailCard,
                 })
        {
            card.Padding = cardPadding;
        }

        Root.RowSpacing = compact ? 8 : 12;
        MetricGrid.ColumnSpacing = compact ? 8 : 12;
        MetricGrid.RowSpacing = compact ? 8 : 12;
        RiskLayout.ColumnSpacing = compact ? 12 : 18;
        RiskLayout.RowSpacing = compact ? 8 : 14;
        DetailTable.MaxHeight = compact ? 280 : 420;
        ReportHistoryList.MaxHeight = compact ? 280 : 420;
    }

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyResponsiveLayout(e.NewSize.Width);

    private void ApplyResponsiveLayout(double width)
    {
        // Text scaling grows labels without changing the window width, so
        // compare the unscaled width.  At 200% the dense rows switch to their
        // stacked form before any label would clip.
        var effectiveWidth = width / GetTextScaleFactor();
        var stackButtons = effectiveWidth < 520;
        var cardDetail = effectiveWidth < WideDetailWidth;
        ApplyMetricState(effectiveWidth >= WideMetricsWidth);
        ApplyTelemetryLayout(effectiveWidth < WideTelemetryWidth);
        ApplyActionLayouts(effectiveWidth < WideTelemetryWidth, stackButtons);
        ApplyRiskLayout(effectiveWidth < WideRiskWidth);
        ApplyDetailFilterLayout(effectiveWidth < WideFilterWidth, stackButtons);
        ApplyDetailLayout(cardDetail, showValue: ViewModel?.DetailOutputEnabled == true);
        ApplyReportHistoryLayout(effectiveWidth < WideFilterWidth, stackButtons);
    }

    private double GetTextScaleFactor() => Math.Max(1, _uiSettings.TextScaleFactor);

    private void ApplyMetricState(bool wide)
    {
        WideMetricsTrigger.IsActive = wide;
        CompactMetricsTrigger.IsActive = !wide;
    }

    private void ApplyTelemetryLayout(bool compact)
    {
        SetFourColumnGrid(RunTelemetryStatsGrid, compact, TelemetryColumn0, TelemetryColumn1, TelemetryColumn2, TelemetryColumn3);
        TelemetryColumn0.Width = compact ? new GridLength(1, GridUnitType.Star) : new GridLength(1.4, GridUnitType.Star);
        PlaceWide(TelemetryProgressPanel, 0);
        PlaceWide(TelemetrySpeedPanel, 1);
        PlaceCompactOrWide(TelemetryElapsedPanel, compact, 1, 0, 2);
        PlaceCompactOrWide(TelemetryRemainingPanel, compact, 1, 1, 3);
    }

    private void ApplyActionLayouts(bool compact, bool stackButtons)
    {
        ApplyTwoColumnActionLayout(
            CompletionActionsLayout,
            CompletionButtonPanel,
            CompletionButtonColumn,
            compact,
            stackButtons);
        ApplyTwoColumnActionLayout(
            FailureActionsLayout,
            FailureButtonPanel,
            FailureButtonColumn,
            compact,
            stackButtons);
        ReportActionsPanel.Orientation = stackButtons
            ? Orientation.Vertical
            : Orientation.Horizontal;
    }

    private void ApplyRiskLayout(bool compact)
    {
        RiskLayout.RowDefinitions[1].Height = compact ? GridLength.Auto : new GridLength(0);
        HighRiskColumn.Width = new GridLength(1.4, GridUnitType.Star);
        IssueRankColumn.Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);

        Grid.SetRow(HighRiskPanel, 0);
        Grid.SetColumn(HighRiskPanel, 0);
        Grid.SetColumnSpan(HighRiskPanel, compact ? 2 : 1);

        Grid.SetRow(IssueRankPanel, compact ? 1 : 0);
        Grid.SetColumn(IssueRankPanel, compact ? 0 : 1);
        Grid.SetColumnSpan(IssueRankPanel, compact ? 2 : 1);
    }

    private void ApplyDetailFilterLayout(bool compact, bool stackActions)
    {
        DetailFilterGrid.RowDefinitions[1].Height = GridLength.Auto;
        DetailFilterGrid.RowDefinitions[2].Height = compact || stackActions
            ? GridLength.Auto
            : new GridLength(0);
        DetailSearchColumn.Width = new GridLength(1, GridUnitType.Star);
        // Content-sized filters keep their full label at normal text scale.
        // In the narrow form both filters share the row so a long issue name
        // clips inside its ComboBox instead of widening the pane past it.
        DetailSeverityColumn.Width = compact
            ? new GridLength(1, GridUnitType.Star)
            : GridLength.Auto;
        DetailSeverityColumn.MinWidth = compact ? 0 : 56;
        DetailIssueColumn.Width = compact
            ? new GridLength(1, GridUnitType.Star)
            : GridLength.Auto;
        DetailIssueColumn.MinWidth = compact ? 0 : 120;
        Place(DetailSearchBox, 0, 0, compact ? 3 : 1);
        Place(SeverityFilter, compact ? 1 : 0, compact ? 0 : 1);
        Place(IssueTypeFilter, compact ? 1 : 0, compact ? 1 : 2);
        // At 200% the row cannot hold four separate actions side by side, so
        // the detail action row stacks instead of growing a horizontal scroll.
        Place(DetailActionsPanel, stackActions || compact ? 2 : 1, 0, 3);
        DetailActionsPanel.Orientation = stackActions
            ? Orientation.Vertical
            : Orientation.Horizontal;
    }

    private void ApplyDetailLayout(bool card, bool showValue)
    {
        ApplyDetailHeaderLayout(card, showValue);
        var templateKey = (card, showValue) switch
        {
            (true, true) => "CompactDetailItemTemplate",
            (true, false) => "CompactDetailItemTemplateWithoutValue",
            (false, true) => "WideDetailItemTemplate",
            _ => "WideDetailItemTemplateWithoutValue",
        };
        if (string.Equals(_lastDetailTemplateKey, templateKey, StringComparison.Ordinal))
        {
            return;
        }

        _lastDetailTemplateKey = templateKey;
        DetailTable.ItemTemplate = (DataTemplate)Resources[templateKey];
    }

    /// <summary>
    /// Five sort headers at their normal minimum widths need roughly 560 DIP.
    /// In the card layout they reflow into three columns over two rows so every
    /// sort key stays reachable without a horizontal scrollbar.  When
    /// detail_output is off the value column collapses to zero and the
    /// recommendation header takes its place; the row template drops the same
    /// column so no blank gutter remains.
    /// </summary>
    private void ApplyDetailHeaderLayout(bool card, bool showValue)
    {
        DetailHeaderSecondRow.Height = card ? GridLength.Auto : new GridLength(0);
        DetailHeaderGrid.ColumnSpacing = card ? 8 : 12;

        DetailHeaderSeverityColumn.Width = card
            ? new GridLength(1, GridUnitType.Star)
            : GridLength.Auto;
        DetailHeaderSeverityColumn.MinWidth = card ? 0 : 56;
        DetailHeaderDeviceColumn.Width = card
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(1.2, GridUnitType.Star);
        DetailHeaderDeviceColumn.MinWidth = card ? 0 : 96;
        DetailHeaderIssueColumn.Width = card
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(1.8, GridUnitType.Star);
        DetailHeaderIssueColumn.MinWidth = card ? 0 : 120;
        DetailHeaderValueColumn.Width = !showValue
            ? card
                ? new GridLength(0)
                : new GridLength(1.4, GridUnitType.Star)
            : card
                ? new GridLength(1, GridUnitType.Star)
                : GridLength.Auto;
        DetailHeaderValueColumn.MinWidth = !showValue
            ? card ? 0 : 120
            : card ? 0 : 56;
        DetailHeaderActionColumn.Width = card || !showValue
            ? new GridLength(0)
            : new GridLength(1.4, GridUnitType.Star);
        DetailHeaderActionColumn.MinWidth = card || !showValue ? 0 : 120;

        if (card)
        {
            Place(DetailHeaderSeverityButton, 0, 0);
            Place(DetailHeaderIssueButton, 0, 1);
            Place(DetailHeaderDeviceButton, 1, 0);
            if (showValue)
            {
                Place(DetailHeaderValueButton, 0, 2);
                Place(DetailHeaderRecommendationButton, 1, 1);
            }
            else
            {
                Place(DetailHeaderRecommendationButton, 0, 2);
            }

            return;
        }

        Place(DetailHeaderSeverityButton, 0, 0);
        Place(DetailHeaderDeviceButton, 0, 1);
        Place(DetailHeaderIssueButton, 0, 2);
        if (showValue)
        {
            Place(DetailHeaderValueButton, 0, 3);
            Place(DetailHeaderRecommendationButton, 0, 4);
        }
        else
        {
            Place(DetailHeaderRecommendationButton, 0, 3);
        }
    }

    private void ApplyReportHistoryLayout(bool wrapFilters, bool stackActions)
    {
        ReportHistoryFilterGrid.RowDefinitions[1].Height = wrapFilters
            ? GridLength.Auto
            : new GridLength(0);
        ReportSearchColumn.Width = new GridLength(1, GridUnitType.Star);
        ReportFilterColumn.Width = wrapFilters
            ? new GridLength(0)
            : GridLength.Auto;
        Place(ReportSearchBox, 0, 0, wrapFilters ? 2 : 1);
        Place(ReportFilterComboBox, wrapFilters ? 1 : 0, wrapFilters ? 0 : 1, wrapFilters ? 2 : 1);

        ReportHistoryPrimaryActions.RowDefinitions[1].Height = stackActions
            ? GridLength.Auto
            : new GridLength(0);
        ReportHistorySecondaryActions.RowDefinitions[1].Height = stackActions
            ? GridLength.Auto
            : new GridLength(0);
        Place(OpenSelectedReportButton, 0, 0, stackActions ? 2 : 1);
        Place(OpenSelectedReportFolderButton, stackActions ? 1 : 0, stackActions ? 0 : 1, stackActions ? 2 : 1);
        Place(ReuseSelectedReportButton, 0, 0, stackActions ? 2 : 1);
        Place(RemoveSelectedReportButton, stackActions ? 1 : 0, stackActions ? 0 : 1, stackActions ? 2 : 1);
    }

    private static void SetFourColumnGrid(
        Grid grid,
        bool compact,
        ColumnDefinition first,
        ColumnDefinition second,
        ColumnDefinition third,
        ColumnDefinition fourth)
    {
        grid.RowDefinitions[1].Height = compact ? GridLength.Auto : new GridLength(0);
        first.Width = new GridLength(1, GridUnitType.Star);
        second.Width = new GridLength(1, GridUnitType.Star);
        third.Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        fourth.Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
    }

    private static void ApplyTwoColumnActionLayout(
        Grid layout,
        StackPanel buttonPanel,
        ColumnDefinition buttonColumn,
        bool compact,
        bool stackButtons)
    {
        layout.RowDefinitions[1].Height = compact ? GridLength.Auto : new GridLength(0);
        buttonColumn.Width = compact ? new GridLength(0) : GridLength.Auto;
        Grid.SetRow(buttonPanel, compact ? 1 : 0);
        Grid.SetColumn(buttonPanel, compact ? 0 : 1);
        Grid.SetColumnSpan(buttonPanel, compact ? 2 : 1);
        buttonPanel.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Right;
        buttonPanel.Orientation = stackButtons
            ? Orientation.Vertical
            : Orientation.Horizontal;
    }

    private static void PlaceWide(FrameworkElement element, int column) =>
        Place(element, 0, column);

    private static void PlaceCompactOrWide(
        FrameworkElement element,
        bool compact,
        int compactRow,
        int compactColumn,
        int wideColumn) =>
        Place(element, compact ? compactRow : 0, compact ? compactColumn : wideColumn);

    private static void Place(FrameworkElement element, int row, int column, int columnSpan = 1)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, columnSpan);
    }
}
