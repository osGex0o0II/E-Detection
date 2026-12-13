using EDetection.Desktop.Infrastructure;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views.Settings;

public sealed partial class AboutSettingsSection : UserControl
{
    private readonly MotionSettings _motionSettings = new();
    private bool? _singleColumn;

    public AboutSettingsSection()
    {
        InitializeComponent();
        ApplyMotionPreference();
        _motionSettings.AnimationsEnabledChanged += MotionSettings_AnimationsEnabledChanged;
    }

    private void MotionSettings_AnimationsEnabledChanged(object? sender, EventArgs e) =>
        DispatcherQueue.TryEnqueue(ApplyMotionPreference);

    private void ApplyMotionPreference() =>
        AboutLoadingRing.IsActive = _motionSettings.AnimationsEnabled;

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
    /// At 200% text the two-column grids would squeeze values into a few
    /// characters.  Collapse them into one column based on the unscaled
    /// effective content width; the project block also moves below the
    /// identity block instead of competing for the same row.  The breakpoint
    /// is deliberately below the normal 920 DIP content width so the About
    /// card keeps its two-column identity/technical layout at the minimum
    /// window size.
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
                AboutBuildDateCell,
                AboutRuntimeCell,
            ],
            singleColumn);
        // The build row fills both columns; leaving 运行时 in a half-width cell
        // would reserve an empty block at the bottom right of the card.
        Grid.SetColumnSpan(AboutRuntimeCell, 2);
        ApplyGridColumns(
            AboutHardwareGrid,
            [
                AboutOsCell,
                AboutCpuCell,
                AboutMemoryCell,
                AboutArchitectureCell,
            ],
            singleColumn);
        ApplyTopGrid(singleColumn);
        ApplyProjectPanel(singleColumn);
    }

    private async void OpenProjectAddress_Click(object sender, RoutedEventArgs e)
    {
        // The view model constant is the single source; the literal fallback
        // keeps the action usable if the About data failed to load.
        var url = AboutViewModel.RepositoryUrl;
        if (string.IsNullOrWhiteSpace(url))
        {
            url = "https://github.com/osGex0o0II/E-Detection";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }

        try
        {
            await Windows.System.Launcher.LaunchUriAsync(uri);
        }
        catch (Exception ex)
        {
            (DataContext as MainViewModel)?.AddRuntimeLog(
                "关于",
                $"打开项目地址失败: {ex.Message}");
        }
    }

    private void ApplyTopGrid(bool singleColumn)
    {
        var requiredRows = 3;
        while (AboutTopGrid.RowDefinitions.Count < requiredRows)
        {
            AboutTopGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        // Wide: identity | technical, then the project row beneath both.
        // Single: identity, technical and project each get their own row.
        AboutTopGrid.RowDefinitions[0].Height = GridLength.Auto;
        AboutTopGrid.RowDefinitions[1].Height = GridLength.Auto;
        AboutTopGrid.RowDefinitions[2].Height = singleColumn
            ? GridLength.Auto
            : new GridLength(0);
        AboutTopGrid.ColumnSpacing = singleColumn ? 0 : 24;
        // Row 2 is zero-height on a wide pane; RowSpacing would still leave the
        // gap after the project row, so apply the separation as a margin only
        // in the wide layout.
        AboutTopGrid.RowSpacing = singleColumn ? 14 : 0;
        AboutProjectPanel.Margin = singleColumn
            ? new Thickness(0)
            : new Thickness(0, 14, 0, 0);
        AboutTopGrid.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        AboutTopGrid.ColumnDefinitions[1].Width = singleColumn
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        Grid.SetRow(AboutIdentityPanel, 0);
        Grid.SetColumn(AboutIdentityPanel, 0);
        Grid.SetColumnSpan(AboutIdentityPanel, singleColumn ? 2 : 1);
        Grid.SetRow(AboutTechnicalInfoSection, singleColumn ? 1 : 0);
        Grid.SetColumn(AboutTechnicalInfoSection, singleColumn ? 0 : 1);
        Grid.SetColumnSpan(AboutTechnicalInfoSection, singleColumn ? 2 : 1);
        Grid.SetRow(AboutProjectPanel, singleColumn ? 2 : 1);
        Grid.SetColumn(AboutProjectPanel, 0);
        Grid.SetColumnSpan(AboutProjectPanel, 2);
    }

    private void ApplyProjectPanel(bool singleColumn)
    {
        // Both actions are peers: the same row on a wide pane, two full-width
        // rows when the effective width drops below the About compact
        // breakpoint.
        AboutProjectPanel.HorizontalAlignment = HorizontalAlignment.Stretch;
        AboutProjectPanel.Spacing = singleColumn ? 6 : 8;
        AboutProjectActions.ColumnSpacing = 8;
        AboutProjectActions.RowSpacing = singleColumn ? 6 : 0;
        AboutProjectActions.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
        AboutProjectActions.ColumnDefinitions[1].Width = singleColumn
            ? new GridLength(0)
            : new GridLength(1, GridUnitType.Star);

        var requiredRows = singleColumn ? 2 : 1;
        while (AboutProjectActions.RowDefinitions.Count < requiredRows)
        {
            AboutProjectActions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var row = 0; row < AboutProjectActions.RowDefinitions.Count; row++)
        {
            AboutProjectActions.RowDefinitions[row].Height = row < requiredRows
                ? GridLength.Auto
                : new GridLength(0);
        }

        Grid.SetRow(AboutRepositoryLink, 0);
        Grid.SetColumn(AboutRepositoryLink, 0);
        Grid.SetColumnSpan(AboutRepositoryLink, singleColumn ? 2 : 1);
        Grid.SetRow(AboutCheckForUpdatesButton, singleColumn ? 1 : 0);
        Grid.SetColumn(AboutCheckForUpdatesButton, singleColumn ? 0 : 1);
        Grid.SetColumnSpan(AboutCheckForUpdatesButton, singleColumn ? 2 : 1);
        AboutRepositoryLink.HorizontalAlignment = HorizontalAlignment.Stretch;
        AboutCheckForUpdatesButton.HorizontalAlignment = HorizontalAlignment.Stretch;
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
