using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private const double CompactSettingsTitleFontSize = 24;
    private const double CompactSectionTitleFontSize = 14;
    private const double CompactHorizontalChromeDelta = 24;
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private bool? _compactHeight;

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
            ? new Thickness(16, 10, 16, 10)
            : new Thickness(24, 16, 24, 16);
        SettingsPageTitle.FontSize = compact ? CompactSettingsTitleFontSize : 28;
        // At 520 DIP the shared poem control folds the source line exactly like
        // the workbench status band; the poem itself stays visible.
        SettingsHeaderPoetryPanel.ShowSource = !compact;
        SettingsNavigation.Margin = compact
            ? new Thickness(12, 8, 12, 0)
            : new Thickness(24, 16, 24, 0);
        SettingsContentStack.Spacing = compact ? 10 : 14;
        SettingsContentStack.Padding = compact
            ? new Thickness(0, 0, 12, 24)
            : new Thickness(0, 0, 16, 24);
        SettingsFeedbackBar.Margin = compact
            ? new Thickness(12, 8, 12, 0)
            : new Thickness(24, 8, 24, 0);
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
        // still reports ~700 DIP.  Stacking uses unscaled width so the two
        // threshold columns and paired action buttons become one column before
        // their labels start clipping.
        var effectiveWidth = contentWidth / textScaleFactor;
        var stackActions = effectiveWidth < StackedActionBreakpoint;
        foreach (var grid in GetResponsiveActionGrids())
        {
            ApplyActionGridLayout(grid, stackActions);
        }

        ApplyHeaderPoetryLayout(GetHeaderEffectiveWidth(contentWidth) < CompactContentBreakpoint);
        if (ReferenceEquals(SettingsCategoryHost.Content, AboutCategoryPanel))
        {
            AboutSection.SetSingleColumn(effectiveWidth < CompactContentBreakpoint);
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
    /// The compact height state only tightens page margins; it must not move
    /// the header poem between the inline and stacked rows.  Normalize the
    /// compact viewport back to the normal-height margins so 960x520 and
    /// 960x700 make the same decision, while 200% text still stacks at both.
    /// </summary>
    private double GetHeaderEffectiveWidth(double contentWidth)
    {
        var stableWidth = _compactHeight == true
            ? contentWidth - CompactHorizontalChromeDelta
            : contentWidth;
        return stableWidth / GetTextScaleFactor();
    }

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

    private void ApplyHeaderPoetryLayout(bool stack)
    {
        SettingsHeaderPoetryColumn.Width = stack
            ? new GridLength(0)
            : GridLength.Auto;
        SettingsHeaderPoetryRow.Height = stack
            ? GridLength.Auto
            : new GridLength(0);
        Grid.SetRow(SettingsHeaderPoetryPanel, stack ? 1 : 0);
        Grid.SetColumn(SettingsHeaderPoetryPanel, stack ? 0 : 1);
        Grid.SetColumnSpan(SettingsHeaderPoetryPanel, stack ? 2 : 1);
        SettingsHeaderPoetryPanel.HorizontalAlignment = stack
            ? HorizontalAlignment.Left
            : HorizontalAlignment.Right;
        SettingsHeaderPoetryPanel.MaxWidth = stack ? double.PositiveInfinity : 360;
    }

    private Grid[] GetResponsiveActionGrids() =>
    [
        DesktopNotificationActionGrid,
    ];

    private static void ApplyActionGridLayout(Grid grid, bool stack)
    {
        grid.RowDefinitions.Clear();
        if (grid.ColumnDefinitions.Count < 2 || grid.Children.Count < 2)
        {
            return;
        }

        grid.ColumnSpacing = stack ? 0 : 8;
        grid.RowSpacing = stack ? 8 : 0;
        grid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        grid.ColumnDefinitions[1].Width = stack
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        var children = grid.Children.OfType<FrameworkElement>().ToArray();
        for (var index = 0; index < children.Length; index++)
        {
            var child = children[index];
            if (index < 2)
            {
                Grid.SetColumn(child, stack ? 0 : index);
                Grid.SetRow(child, stack ? index : 0);
                Grid.SetColumnSpan(child, 1);
                continue;
            }

            // The update card places a status row under each command; those
            // extra children must keep their own rows below the two buttons
            // instead of collapsing into the button row when the grid is
            // rebuilt for a narrow pane.
            var extraIndex = index - 2;
            Grid.SetColumn(child, 0);
            Grid.SetRow(child, (stack ? 2 : 1) + extraIndex);
            Grid.SetColumnSpan(child, 2);
        }

        var requiredRows = stack ? children.Length : 1 + Math.Max(0, children.Length - 2);
        for (var row = 0; row < requiredRows; row++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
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
