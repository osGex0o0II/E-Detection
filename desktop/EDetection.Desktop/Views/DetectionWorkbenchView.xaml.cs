using EDetection.Desktop.Infrastructure;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace EDetection.Desktop.Views;

public sealed partial class DetectionWorkbenchView : UserControl
{
    private const double TelemetryEntranceOffset = 12;
    private const double ActionEntranceOffset = 8;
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

    public DetectionWorkbenchView()
    {
        InitializeComponent();
        ApplyMotionTransitions();
        _motionSettings.AnimationsEnabledChanged += MotionSettings_AnimationsEnabledChanged;
        Unloaded += DetectionWorkbenchView_Unloaded;
    }

    private void MotionSettings_AnimationsEnabledChanged(object? sender, EventArgs e) =>
        ApplyMotionTransitions();

    private void DetectionWorkbenchView_Unloaded(object sender, RoutedEventArgs e)
    {
        _motionSettings.AnimationsEnabledChanged -= MotionSettings_AnimationsEnabledChanged;
        _motionSettings.Dispose();
    }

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
            return;
        }

        // The tab content controls stay alive across switches; fading the same
        // instance keeps list selection, scroll offsets and UIA peers intact.
        content.OpacityTransition = new ScalarTransition { Duration = TabContentFadeDuration };
        content.Opacity = 0;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation == _tabContentFadeGeneration)
            {
                content.Opacity = 1;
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
        ApplyMetricState(effectiveWidth >= WideMetricsWidth);
        ApplyTelemetryLayout(effectiveWidth < WideTelemetryWidth);
        ApplyActionLayouts(effectiveWidth < WideTelemetryWidth, stackButtons);
        ApplyRiskLayout(effectiveWidth < WideRiskWidth);
        ApplyDetailFilterLayout(effectiveWidth < WideFilterWidth, stackButtons);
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
        DetailFilterGrid.RowDefinitions[2].Height = stackActions
            ? GridLength.Auto
            : new GridLength(0);
        DetailSearchColumn.Width = new GridLength(1, GridUnitType.Star);
        // Content-sized filters keep their full label at 200% text scaling;
        // fixed 132/150 DIP columns clipped "全部等级"/long issue names.
        DetailSeverityColumn.Width = GridLength.Auto;
        DetailIssueColumn.Width = GridLength.Auto;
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
