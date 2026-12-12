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
