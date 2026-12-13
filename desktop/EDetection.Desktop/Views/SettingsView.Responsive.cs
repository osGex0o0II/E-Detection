using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private const double CompactSettingsTitleFontSize = 24;
    private const double CompactSectionTitleFontSize = 14;
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private bool? _compactHeight;
    private bool _desktopNotificationStacked;

    /// <summary>
    /// The shell owns the compact-height decision because it also sizes the
    /// title bar and status band.  At 520 DIP the settings page drops its
    /// outer spacing and shrinks over-large card padding; the header keeps its
    /// title/poem row and the content gains the former action space.
    /// </summary>
    public void SetCompactHeight(bool compact)
    {
        if (_compactHeight == compact)
        {
            return;
        }

        _compactHeight = compact;
        SettingsHeaderBand.Padding = compact
            ? new Thickness(12, 4, 12, 4)
            : new Thickness(24, 8, 24, 8);
        SettingsPageTitle.FontSize = compact ? CompactSettingsTitleFontSize : 28;
        SettingsNavigation.Margin = compact
            ? new Thickness(12, 8, 12, 0)
            : new Thickness(24, 16, 24, 0);
        SettingsContentStack.Spacing = compact ? 10 : 14;
        SettingsContentStack.Padding = compact
            ? new Thickness(0, 0, 12, 24)
            : new Thickness(0, 0, 16, 24);
        SettingsFeedbackBar.MaxWidth = compact ? 360 : 560;
        UpdateFeedbackOverlayPlacement();
        ApplySectionTitleFontSize(compact);
        ApplySettingsCardPadding(compact);
        PushChannelsSection.SetCompactHeight(compact);
        UpdateResponsiveLayout();
    }

    private void UpdateResponsiveLayout()
    {
        // About data is lazy: registry and memory queries must not run during
        // startup.  Selecting the category puts its panel into the host and
        // then calls this method; EnsureLoaded is idempotent.
        if (ReferenceEquals(SettingsCategoryHost.Content, AboutCategoryPanel))
        {
            AboutSection.EnsureLoaded();
        }

        var availableWidth = SettingsRoot.ActualWidth;
        if (availableWidth <= 0)
        {
            return;
        }

        var compactHeight = _compactHeight == true;
        var textScaleFactor = GetTextScaleFactor();
        var contentWidth = SettingsScroll.ViewportWidth;
        if (contentWidth <= 0 || double.IsNaN(contentWidth))
        {
            contentWidth = SettingsScroll.ActualWidth;
        }

        if (contentWidth <= 0)
        {
            return;
        }

        // The scroll viewer removes the vertical scrollbar from its viewport;
        // matching that value keeps the content stack inside the visible area
        // so a long settings page never grows a horizontal scrollbar.
        SettingsContentStack.Width = Math.Min(contentWidth, SettingsContentMaxWidth);
        SettingsContentStack.MinWidth = 0;

        // 200% text halves the effective content width even though the window
        // still reports ~650 DIP at the minimum size.  Stacking uses unscaled
        // width so the two threshold columns and the desktop-notification
        // actions become one column before their labels start clipping; About
        // uses a narrower breakpoint so it stays two-column at 100% text.
        // Padding on the content stack is inside the scroll viewport but outside
        // the usable form width.  Subtract it before comparing against the
        // unscaled breakpoints so the 920 DIP minimum window does not keep a
        // barely-too-wide notification row.
        var horizontalPadding =
            SettingsContentStack.Padding.Left + SettingsContentStack.Padding.Right;
        var effectiveWidth = Math.Max(0, contentWidth - horizontalPadding) / textScaleFactor;
        _desktopNotificationStacked = effectiveWidth < NotificationCompactBreakpoint;
        ApplyDesktopNotificationLayout(
            DesktopNotificationActionGrid,
            _desktopNotificationStacked);
        ApplyDesktopNotificationContentAlignment();

        if (ReferenceEquals(SettingsCategoryHost.Content, AboutCategoryPanel))
        {
            AboutSection.SetSingleColumn(effectiveWidth < AboutCompactBreakpoint);
        }

        var stackThresholds = effectiveWidth < StackedThresholdBreakpoint;
        ApplyThresholdGridLayout(PrimaryThresholdGrid, stackThresholds);
        ApplyThresholdGridLayout(MoreThresholdGrid, stackThresholds);

        // Expanders materialize their SettingsCards only when opened, so
        // refresh the compact card padding and title sizing after each
        // responsive pass rather than only when the height state changes.
        if (compactHeight)
        {
            ApplySectionTitleFontSize(compact: true);
            ApplySettingsCardPadding(compact: true);
        }
    }

    private double GetTextScaleFactor() =>
        Math.Max(1, _uiSettings.TextScaleFactor);

    /// <summary>
    /// The shell owns the shared poem decision so the workbench status band and
    /// the Settings header can never disagree.  Both surfaces use the same
    /// effective-width threshold and running-state gate; the author, dynasty
    /// and source line stay visible at every window height.  The control fades
    /// itself out before collapsing, so a hidden poem never snaps away while
    /// the page behind it is still being read.
    /// </summary>
    public void SetPoetryStatusVisibility(bool visible, bool animationsEnabled)
    {
        SettingsHeaderPoetryPanel.ShowSource = true;
        SettingsHeaderPoetryPanel.SetPresent(visible, animationsEnabled);
    }

    public bool IsPoetryStatusVisible =>
        SettingsHeaderPoetryPanel.IsPresented;

    /// <summary>
    /// Routes the settings-driven cross-fade to the Settings header through
    /// the same shared control.  Page switches never call this path.
    /// </summary>
    public void CrossFadePoetry(Action applyContent, bool animationsEnabled) =>
        SettingsHeaderPoetryPanel.CrossFade(applyContent, animationsEnabled);

    public void CancelPoetryCrossFade() =>
        SettingsHeaderPoetryPanel.CancelCrossFade();

    private void ApplySectionTitleFontSize(bool compact)
    {
        if (SettingsContentStack is null)
        {
            return;
        }

        var sectionTitleStyle = Application.Current.Resources["SectionTitleTextStyle"] as Style;
        if (sectionTitleStyle is null)
        {
            return;
        }

        foreach (var text in FindDescendants<TextBlock>(SettingsContentStack))
        {
            if (!ReferenceEquals(text.Style, sectionTitleStyle))
            {
                continue;
            }

            if (compact)
            {
                if (Math.Abs(text.FontSize - CompactSectionTitleFontSize) > 0.1)
                {
                    text.FontSize = CompactSectionTitleFontSize;
                }
            }
            else if (!double.IsNaN(text.FontSize))
            {
                text.ClearValue(TextBlock.FontSizeProperty);
            }
        }
    }

    private void ApplySettingsCardPadding(bool compact)
    {
        if (SettingsContentStack is null)
        {
            return;
        }

        var padding = new Thickness(12);
        foreach (var card in FindDescendants<CommunityToolkit.WinUI.Controls.SettingsCard>(SettingsContentStack))
        {
            if (compact)
            {
                if (!card.Padding.Equals(padding))
                {
                    card.Padding = padding;
                }
            }
            else
            {
                card.ClearValue(Control.PaddingProperty);
            }
        }
    }

    private static IEnumerable<T> FindDescendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var nested in FindDescendants<T>(child))
            {
                yield return nested;
            }
        }
    }

    private void DesktopNotificationCard_Loaded(object sender, RoutedEventArgs e) =>
        ApplyDesktopNotificationContentAlignment();

    private void DesktopNotificationCard_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyDesktopNotificationContentAlignment();

    /// <summary>
    /// SettingsCard's Left visual state collapses Header/Description and pins
    /// PART_ContentPresenter to Left, which made the four-column grid shrink to
    /// its desired width and left the status column floating mid-card.  Keep
    /// the headerless Left look but stretch that presenter so the shared Grid
    /// can honour its Auto/Auto/Auto/* columns.
    /// </summary>
    private void ApplyDesktopNotificationContentAlignment()
    {
        var presenter = FindDescendants<ContentPresenter>(DesktopNotificationCard)
            .FirstOrDefault(element =>
                ReferenceEquals(element.Content, DesktopNotificationActionGrid));
        if (presenter is null)
        {
            return;
        }

        presenter.HorizontalAlignment = HorizontalAlignment.Stretch;
        presenter.HorizontalContentAlignment = HorizontalAlignment.Stretch;

        // In the stacked form the Grid fills the card naturally.  Pinning it to
        // a measured width would keep the old wide content width after the row
        // wrapped vertically.
        if (_desktopNotificationStacked)
        {
            DesktopNotificationActionGrid.ClearValue(FrameworkElement.WidthProperty);
            return;
        }

        // The Left visual state still measures its content at DesiredSize even
        // after the presenter is stretched.  Matching the card's inner width
        // lets the shared Grid keep its Auto/Auto/Auto/* columns in one row
        // while preserving the headerless Left appearance requested by design.
        var horizontalPadding =
            DesktopNotificationCard.Padding.Left + DesktopNotificationCard.Padding.Right;
        var horizontalBorder =
            DesktopNotificationCard.BorderThickness.Left + DesktopNotificationCard.BorderThickness.Right;
        var contentWidth = DesktopNotificationCard.ActualWidth - horizontalPadding - horizontalBorder;
        if (contentWidth > 0)
        {
            DesktopNotificationActionGrid.Width = contentWidth;
        }
        else
        {
            DesktopNotificationActionGrid.ClearValue(FrameworkElement.WidthProperty);
        }
    }

    /// <summary>
    /// The desktop-notification card keeps one dense row on a wide pane:
    /// switch, test action, system-settings action and inline result.  The
    /// notification breakpoint is deliberately narrower than the About
    /// breakpoint so a 920/960 DIP window still shows the four-column row and
    /// only a 200% text scale stacks it.
    /// </summary>
    private static void ApplyDesktopNotificationLayout(Grid grid, bool stack)
    {
        if (grid.ColumnDefinitions.Count < 4)
        {
            return;
        }

        grid.ColumnSpacing = stack ? 0 : 12;
        grid.RowSpacing = stack ? 8 : 0;
        for (var column = 0; column < grid.ColumnDefinitions.Count; column++)
        {
            grid.ColumnDefinitions[column].Width = stack
                ? column == 0
                    ? new GridLength(1, GridUnitType.Star)
                    : new GridLength(0)
                : column < 3
                    ? GridLength.Auto
                    : new GridLength(1, GridUnitType.Star);
        }

        var children = grid.Children.OfType<FrameworkElement>().ToArray();
        for (var index = 0; index < children.Length; index++)
        {
            var child = children[index];
            Grid.SetColumn(child, stack ? 0 : index);
            Grid.SetRow(child, stack ? index : 0);
            Grid.SetColumnSpan(child, 1);
            if (child is Button)
            {
                child.HorizontalAlignment = HorizontalAlignment.Stretch;
            }
        }

        var requiredRows = stack ? Math.Max(1, children.Length) : 1;
        while (grid.RowDefinitions.Count < requiredRows)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var row = 0; row < grid.RowDefinitions.Count; row++)
        {
            grid.RowDefinitions[row].Height = row < requiredRows
                ? GridLength.Auto
                : new GridLength(0);
        }
    }

    private static void ApplyThresholdGridLayout(Grid grid, bool stack)
    {
        if (grid.ColumnDefinitions.Count < 2)
        {
            return;
        }

        grid.ColumnSpacing = stack ? 0 : 14;
        grid.RowSpacing = stack ? 10 : 12;
        grid.Padding = stack
            ? new Thickness(16, 12, 16, 12)
            : new Thickness(18, 12, 18, 12);
        grid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        grid.ColumnDefinitions[1].Width = stack
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        var itemIndex = 0;
        foreach (var child in grid.Children.OfType<FrameworkElement>())
        {
            Grid.SetRow(child, stack ? itemIndex : itemIndex / 2);
            Grid.SetColumn(child, stack ? 0 : itemIndex % 2);
            Grid.SetColumnSpan(child, stack ? 2 : 1);
            itemIndex++;
        }

        var requiredRows = stack
            ? itemIndex
            : (int)Math.Ceiling(itemIndex / 2.0);
        while (grid.RowDefinitions.Count < requiredRows)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < grid.RowDefinitions.Count; i++)
        {
            grid.RowDefinitions[i].Height = i < requiredRows
                ? GridLength.Auto
                : new GridLength(0);
        }
    }
}
