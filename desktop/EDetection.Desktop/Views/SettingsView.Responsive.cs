using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private const double CompactSettingsTitleFontSize = 24;
    private const double CompactSectionTitleFontSize = 14;
    // At 200% text scaling the hint plus the four primary actions need about
    // 1060 DIP.  Below this width the hint is dropped in favour of the compact
    // manual-save hint so the save action can never be clipped.
    private const double FooterHintMinimumWidth = 1120;
    private const double FooterStackedBreakpoint = 820;
    private readonly Windows.UI.ViewManagement.UISettings _uiSettings = new();
    private bool? _compactHeight;

    /// <summary>
    /// The shell owns the compact-height decision because it also sizes the
    /// title bar and status band.  At 520 DIP the settings page drops its
    /// outer spacing, shrinks over-large card padding and keeps the save path
    /// on a full-width second row so it stays visible.
    /// </summary>
    public void SetCompactHeight(bool compact)
    {
        if (_compactHeight == compact)
        {
            return;
        }

        _compactHeight = compact;
        SettingsHeaderBand.Padding = compact
            ? new Thickness(16, 12, 16, 12)
            : new Thickness(24, 18, 24, 18);
        SettingsPageTitle.FontSize = compact ? CompactSettingsTitleFontSize : 28;
        SettingsNavigation.Margin = compact
            ? new Thickness(12, 8, 12, 0)
            : new Thickness(20, 16, 20, 0);
        SettingsContentStack.Spacing = compact ? 10 : 14;
        SettingsContentStack.Padding = compact
            ? new Thickness(0, 0, 12, 12)
            : new Thickness(0, 0, 16, 20);
        ApplyFooterButtonLayout(compact);
        ApplySectionTitleFontSize(compact);
        ApplySettingsCardPadding(compact);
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
        // Text scaling enlarges both the hint and the button labels without
        // changing the window width.  Comparing the width in unscaled DIP keeps
        // the footer from clipping the actions at 200% text; the stacked state
        // then gives the hint its own full-width row and moves the buttons to a
        // right-aligned second row.
        var unscaledWidth = availableWidth / GetTextScaleFactor();
        UpdateFooterLayout(compactHeight || unscaledWidth < FooterStackedBreakpoint);
        var showFullFooterHint = !compactHeight
            && availableWidth >= FooterHintMinimumWidth;
        SettingsFooterHint.Visibility = showFullFooterHint
            ? Visibility.Visible
            : Visibility.Collapsed;
        // The full sentence does not fit beside the primary actions in the
        // compact/narrow layout.  Keep a short hint instead of hiding the
        // manual-save model entirely.
        SettingsCompactFooterHint.Visibility = showFullFooterHint
            ? Visibility.Collapsed
            : Visibility.Visible;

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

        var stackActions = contentWidth < StackedActionBreakpoint;
        foreach (var grid in GetResponsiveActionGrids())
        {
            ApplyActionGridLayout(grid, stackActions);
        }

        var stackThresholds = contentWidth < StackedThresholdBreakpoint;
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

    private void UpdateFooterLayout(bool stack)
    {
        var compactHeight = _compactHeight == true;
        SettingsFooter.Padding = compactHeight
            ? new Thickness(12, 8, 12, 8)
            : new Thickness(24, 12, 24, 12);

        SettingsFooterLayout.ColumnSpacing = 16;
        SettingsFooterLayout.RowSpacing = compactHeight ? 4 : 6;
        SettingsFooterLayout.ColumnDefinitions[1].Width = GridLength.Auto;

        // Compact height or scaled text gives the hint its own full-width row,
        // then moves [返回][应用] to a right-aligned second row.  The buttons
        // keep their minimum sizes instead of clipping, and the footer never
        // scrolls horizontally.
        Grid.SetColumn(SettingsFeedbackBar, 0);
        Grid.SetRow(SettingsFeedbackBar, 0);
        Grid.SetColumnSpan(SettingsFeedbackBar, stack ? 2 : 1);
        SettingsFeedbackBar.HorizontalAlignment = stack
            ? HorizontalAlignment.Stretch
            : HorizontalAlignment.Left;
        SettingsFeedbackBar.MaxWidth = stack ? double.PositiveInfinity : 520;

        foreach (var hint in new[] { SettingsFooterHint, SettingsCompactFooterHint })
        {
            Grid.SetColumn(hint, 0);
            Grid.SetRow(hint, 1);
            Grid.SetColumnSpan(hint, stack ? 2 : 1);
        }

        if (stack)
        {
            Grid.SetColumn(SettingsFooterButtonGrid, 0);
            Grid.SetRow(SettingsFooterButtonGrid, 2);
            Grid.SetColumnSpan(SettingsFooterButtonGrid, 2);
            Grid.SetRowSpan(SettingsFooterButtonGrid, 1);
        }
        else
        {
            Grid.SetColumn(SettingsFooterButtonGrid, 1);
            Grid.SetRow(SettingsFooterButtonGrid, 0);
            Grid.SetColumnSpan(SettingsFooterButtonGrid, 1);
            Grid.SetRowSpan(SettingsFooterButtonGrid, 2);
        }

        SettingsFooterButtonGrid.HorizontalAlignment = HorizontalAlignment.Right;
        SettingsFooterButtonGrid.VerticalAlignment = VerticalAlignment.Center;
    }

    private void ApplyFooterButtonLayout(bool compact)
    {
        // The buttons keep their XAML minimum sizes at every window width and
        // text scale.  Only the density gap follows the compact-height state.
        SettingsFooterButtonGrid.ColumnSpacing = 8;
        SettingsFooterButtonGrid.RowSpacing = compact ? 4 : 0;
    }

    private double GetTextScaleFactor() =>
        Math.Max(1, _uiSettings.TextScaleFactor);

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

    private Grid[] GetResponsiveActionGrids() =>
    [
        DesktopNotificationActionGrid,
        StartupActionGrid,
        UpdateActionGrid,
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
