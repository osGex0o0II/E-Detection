using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views.Settings;

public sealed partial class AboutSettingsSection : UserControl
{
    private bool? _singleColumn;

    public AboutSettingsSection()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Called when the About category is shown.  The category panel is cached,
    /// so this can run repeatedly but the view model only performs the system
    /// queries once.
    /// </summary>
    public void EnsureLoaded()
    {
        if (DataContext is MainViewModel viewModel)
        {
            _ = viewModel.About.EnsureLoadedAsync();
        }
    }

    /// <summary>
    /// At 200% text the two-column build and hardware grids would squeeze
    /// values into a few characters.  Collapse them into one column based on
    /// the unscaled effective content width.
    /// </summary>
    public void SetSingleColumn(bool singleColumn)
    {
        if (_singleColumn == singleColumn)
        {
            return;
        }

        _singleColumn = singleColumn;
        ApplyGridColumns(
            AboutBuildGrid,
            [
                AboutVersionCell,
                AboutInstallModeCell,
            ],
            singleColumn);
        ApplyGridColumns(
            AboutTechnicalGrid,
            [
                AboutCommitCell,
                AboutConfigurationCell,
                AboutBuildDateCell,
                AboutRuntimeCell,
                AboutProcessArchitectureCell,
            ],
            singleColumn);
        ApplyGridColumns(
            AboutHardwareGrid,
            [
                AboutOsCell,
                AboutCpuCell,
                AboutMemoryCell,
                AboutArchitectureCell,
            ],
            singleColumn);
        ApplyLinksGrid(singleColumn);
    }

    private void ApplyLinksGrid(bool singleColumn)
    {
        var requiredRows = singleColumn ? 2 : 1;
        while (AboutLinksGrid.RowDefinitions.Count < requiredRows)
        {
            AboutLinksGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        if (AboutLinksGrid.RowDefinitions.Count > 1)
        {
            AboutLinksGrid.RowDefinitions[1].Height = singleColumn
                ? GridLength.Auto
                : new GridLength(0);
        }

        AboutLinksGrid.ColumnSpacing = singleColumn ? 0 : 24;
        AboutLinksGrid.RowSpacing = singleColumn ? 10 : 0;
        AboutLinksActionsPanel.Orientation = singleColumn
            ? Orientation.Vertical
            : Orientation.Horizontal;
        AboutLinksActionsPanel.Spacing = singleColumn ? 6 : 12;
        AboutLinksGrid.ColumnDefinitions[0].Width = singleColumn
            ? new GridLength(1, GridUnitType.Star)
            : GridLength.Auto;
        AboutLinksGrid.ColumnDefinitions[1].Width = singleColumn
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        Grid.SetRow(AboutLinksCell, 0);
        Grid.SetColumn(AboutLinksCell, 0);
        Grid.SetColumnSpan(AboutLinksCell, singleColumn ? 2 : 1);
        Grid.SetRow(AboutLinksUpdateCell, singleColumn ? 1 : 0);
        Grid.SetColumn(AboutLinksUpdateCell, singleColumn ? 0 : 1);
        Grid.SetColumnSpan(AboutLinksUpdateCell, singleColumn ? 2 : 1);
    }

    private static void ApplyGridColumns(
        Grid grid,
        FrameworkElement[] cells,
        bool singleColumn)
    {
        if (grid.ColumnDefinitions.Count < 2)
        {
            return;
        }

        grid.ColumnSpacing = singleColumn ? 0 : 16;
        grid.RowSpacing = singleColumn ? 10 : 12;
        grid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        grid.ColumnDefinitions[1].Width = singleColumn
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        var requiredRows = singleColumn
            ? cells.Length
            : (int)Math.Ceiling(cells.Length / 2.0);
        while (grid.RowDefinitions.Count < requiredRows)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var index = 0; index < cells.Length; index++)
        {
            var cell = cells[index];
            Grid.SetRow(cell, singleColumn ? index : index / 2);
            Grid.SetColumn(cell, singleColumn ? 0 : index % 2);
            Grid.SetColumnSpan(cell, singleColumn ? 2 : 1);
        }

        for (var row = 0; row < grid.RowDefinitions.Count; row++)
        {
            grid.RowDefinitions[row].Height = row < requiredRows
                ? GridLength.Auto
                : new GridLength(0);
        }
    }
}
