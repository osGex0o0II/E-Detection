using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private void UpdateResponsiveLayout()
    {
        var availableWidth = SettingsRoot.ActualWidth;
        if (availableWidth <= 0)
        {
            return;
        }

        UpdateFooterLayout(availableWidth < StackedFooterBreakpoint);

        var contentWidth = SettingsScroll.ActualWidth;
        if (contentWidth <= 0)
        {
            return;
        }

        SettingsContentStack.Width = Math.Min(contentWidth, SettingsContentMaxWidth);

        var stackActions = contentWidth < StackedActionBreakpoint;
        foreach (var grid in GetResponsiveActionGrids())
        {
            ApplyActionGridLayout(grid, stackActions);
        }

        var stackThresholds = contentWidth < StackedThresholdBreakpoint;
        ApplyThresholdGridLayout(PrimaryThresholdGrid, stackThresholds);
        ApplyThresholdGridLayout(MoreThresholdGrid, stackThresholds);
    }

    private void UpdateFooterLayout(bool stack)
    {
        SettingsFooter.Padding = stack
            ? new Thickness(18, 10, 18, 10)
            : new Thickness(24, 12, 24, 12);

        Grid.SetColumn(SettingsFeedbackBar, 0);
        Grid.SetRow(SettingsFeedbackBar, 0);
        SettingsFeedbackBar.HorizontalAlignment = stack ? HorizontalAlignment.Stretch : HorizontalAlignment.Left;
        SettingsFeedbackBar.MaxWidth = stack ? double.PositiveInfinity : 520;

        Grid.SetColumn(SettingsFooterActions, stack ? 0 : 1);
        Grid.SetRow(SettingsFooterActions, stack ? 1 : 0);
        SettingsFooterActions.HorizontalAlignment = HorizontalAlignment.Right;

        SettingsFooterLayout.ColumnSpacing = stack ? 0 : 16;
        SettingsFooterLayout.RowSpacing = stack ? 10 : 0;
        SettingsFooterLayout.ColumnDefinitions[1].Width = stack
            ? new GridLength(0)
            : GridLength.Auto;
    }

    private Grid[] GetResponsiveActionGrids() =>
    [
        DetectionParametersActionGrid,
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
