using System.Runtime.InteropServices;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.UI.ViewManagement;
using WinRT.Interop;

namespace EDetection.Desktop.Views;

public sealed partial class RunSetupView : UserControl
{
    // The setup pane is full width in the compact shell, so compact field
    // layout has to follow the pane itself instead of the shell breakpoint.
    // Stay below the narrowest wide-shell column (340 DIP).
    private const double CompactSetupPaneWidth = 320;

    private readonly UISettings _uiSettings = new();
    private bool? _lastCompactLayout;
    private bool? _lastCompactHeight;

    public RunSetupView()
    {
        InitializeComponent();
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>
    /// The setup pane is one half of a 520 DIP workbench.  Shrinking the
    /// report history list keeps its surrounding controls and the scrollable
    /// footer reachable without a nested fixed-height wall.
    /// </summary>
    public void SetCompactHeight(bool compact)
    {
        if (_lastCompactHeight == compact)
        {
            return;
        }

        _lastCompactHeight = compact;
        RunSetupRoot.RowSpacing = compact ? 8 : 12;
        SetupContentStack.Spacing = compact ? 8 : 12;
        ReportHistoryList.Height = compact ? 120 : 160;
    }

    private void RunSetupRoot_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // At 200% text the pane's effective width is halved.  Compare the
        // unscaled width so paths, filters and run commands stack before the
        // labels have to clip.
        var compact = e.NewSize.Width / GetTextScaleFactor() < CompactSetupPaneWidth;
        if (_lastCompactLayout == compact)
        {
            return;
        }

        _lastCompactLayout = compact;
        SetCompactLayout(compact);
    }

    private double GetTextScaleFactor() => Math.Max(1, _uiSettings.TextScaleFactor);

    public void SetCompactLayout(bool compact)
    {
        ApplyPathLayout(
            InputPathGrid,
            InputPathTextColumn,
            InputPathButtonColumn,
            InputDirectoryTextBox,
            InputDirectoryButton,
            compact);
        ApplyPathLayout(
            OutputPathGrid,
            OutputPathTextColumn,
            OutputPathButtonColumn,
            OutputDirectoryTextBox,
            OutputDirectoryButton,
            compact);
        ApplyRunCommandLayout(compact);
        ApplyReportFilterLayout(compact);
        ApplyDiagnosticsActionLayout(compact);
    }

    public void ResetScroll() =>
        SetupScroll.ChangeView(null, 0, null, disableAnimation: true);

    public async Task BrowseInputDirectoryAsync()
    {
        var folder = await PickFolderAsync();
        if (folder is not null && ViewModel is not null)
        {
            ViewModel.InputDirectory = folder.Path;
            if (string.IsNullOrWhiteSpace(ViewModel.OutputDirectory))
            {
                ViewModel.OutputDirectory = folder.Path;
            }
        }
    }

    private async void BrowseInputDirectory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            await BrowseInputDirectoryAsync();
        }
        catch (OperationCanceledException)
        {
            // The user dismissed the picker; keep the existing paths unchanged.
        }
        catch (Exception ex)
        {
            PickerFailureFeedback.Report(ViewModel, "无法打开输入目录选择器", ex);
        }
    }

    private async void BrowseOutputDirectory_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = await PickFolderAsync();
            if (folder is not null && ViewModel is not null)
            {
                ViewModel.OutputDirectory = folder.Path;
            }
        }
        catch (OperationCanceledException)
        {
            // The user dismissed the picker; keep the existing paths unchanged.
        }
        catch (Exception ex)
        {
            PickerFailureFeedback.Report(ViewModel, "无法打开报告目录选择器", ex);
        }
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

    private static async Task<StorageFolder?> PickFolderAsync()
    {
        var picker = new FolderPicker();
        picker.FileTypeFilter.Add("*");
        if (App.CurrentWindow is not null)
        {
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentWindow));
        }

        return await picker.PickSingleFolderAsync();
    }

    private static void ApplyPathLayout(
        Grid grid,
        ColumnDefinition textColumn,
        ColumnDefinition buttonColumn,
        FrameworkElement textBox,
        FrameworkElement button,
        bool compact)
    {
        grid.RowDefinitions[1].Height = compact ? GridLength.Auto : new GridLength(0);
        textColumn.Width = new GridLength(1, GridUnitType.Star);
        buttonColumn.Width = compact ? new GridLength(0) : GridLength.Auto;
        Grid.SetRow(textBox, 0);
        Grid.SetColumn(textBox, 0);
        Grid.SetColumnSpan(textBox, compact ? 2 : 1);
        Grid.SetRow(button, compact ? 1 : 0);
        Grid.SetColumn(button, compact ? 0 : 1);
        Grid.SetColumnSpan(button, compact ? 2 : 1);
        button.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
    }

    private void ApplyReportFilterLayout(bool compact)
    {
        ReportHistoryFilterGrid.RowDefinitions[1].Height = compact ? GridLength.Auto : new GridLength(0);
        ReportSearchColumn.Width = new GridLength(1, GridUnitType.Star);
        // Auto + MinWidth keeps the filter label complete at 200% text; a
        // fixed 118 DIP column clipped “全部/有异常/可打开/缺失”.
        ReportFilterColumn.Width = compact ? new GridLength(0) : GridLength.Auto;
        Grid.SetRow(ReportSearchBox, 0);
        Grid.SetColumn(ReportSearchBox, 0);
        Grid.SetColumnSpan(ReportSearchBox, compact ? 2 : 1);
        Grid.SetRow(ReportFilterComboBox, compact ? 1 : 0);
        Grid.SetColumn(ReportFilterComboBox, compact ? 0 : 1);
        Grid.SetColumnSpan(ReportFilterComboBox, compact ? 2 : 1);
        ReportFilterComboBox.MaxWidth = double.PositiveInfinity;
        ReportFilterComboBox.HorizontalAlignment = HorizontalAlignment.Stretch;
    }

    private void ApplyDiagnosticsActionLayout(bool compact)
    {
        DiagnosticsActionGrid.RowDefinitions[1].Height = compact
            ? GridLength.Auto
            : new GridLength(0);
        Grid.SetRow(RefreshDiagnosticsButton, 0);
        Grid.SetColumn(RefreshDiagnosticsButton, 0);
        Grid.SetColumnSpan(RefreshDiagnosticsButton, compact ? 2 : 1);
        Grid.SetRow(CopyDiagnosticsButton, compact ? 1 : 0);
        Grid.SetColumn(CopyDiagnosticsButton, compact ? 0 : 1);
        Grid.SetColumnSpan(CopyDiagnosticsButton, compact ? 2 : 1);
    }

    private void ApplyRunCommandLayout(bool compact)
    {
        RunCommandGrid.RowDefinitions[1].Height = compact ? GridLength.Auto : new GridLength(0);
        RunPrimaryCommandColumn.Width = new GridLength(1, GridUnitType.Star);
        RunSecondaryCommandColumn.Width = compact ? new GridLength(0) : GridLength.Auto;

        Grid.SetRow(RunStartButton, 0);
        Grid.SetColumn(RunStartButton, 0);
        Grid.SetColumnSpan(RunStartButton, compact ? 2 : 1);
        Grid.SetRow(RunCancelButton, compact ? 1 : 0);
        Grid.SetColumn(RunCancelButton, compact ? 0 : 1);
        Grid.SetColumnSpan(RunCancelButton, compact ? 2 : 1);
    }
}
