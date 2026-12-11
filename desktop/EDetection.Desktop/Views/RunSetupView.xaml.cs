using EDetection.Desktop.Infrastructure;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation.Metadata;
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
    private bool _textScaleEventSubscribed;

    public RunSetupView()
    {
        InitializeComponent();
        SubscribeTextScaleChanges();
        Unloaded += RunSetupView_Unloaded;
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    /// <summary>
    /// The setup pane is one half of a 520 DIP workbench.  Report history now
    /// lives in the workbench tabs, so only the setup spacing tightens here.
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
    }

    private void RunSetupRoot_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyResponsiveLayout(e.NewSize.Width);

    private void ApplyResponsiveLayout(double width)
    {
        // At 200% text the pane's effective width is halved.  Compare the
        // unscaled width so paths, filters and run commands stack before the
        // labels have to clip.
        var compact = width / GetTextScaleFactor() < CompactSetupPaneWidth;
        if (_lastCompactLayout == compact)
        {
            return;
        }

        _lastCompactLayout = compact;
        SetCompactLayout(compact);
    }

    private void SubscribeTextScaleChanges()
    {
        // TextScaleFactorChanged is present from Windows 10 1803, but the
        // explicit probe documents the supported 1809 baseline and keeps the
        // same defensive pattern as MotionSettings.
        if (!ApiInformation.IsEventPresent(
                "Windows.UI.ViewManagement.UISettings",
                "TextScaleFactorChanged"))
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged += UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = true;
    }

    private void RunSetupView_Unloaded(object sender, RoutedEventArgs e)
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
        DispatcherQueue.TryEnqueue(() => ApplyResponsiveLayout(RunSetupRoot.ActualWidth));

    private double GetTextScaleFactor() => Math.Max(1, _uiSettings.TextScaleFactor);

    public void SetCompactLayout(bool compact)
    {
        ApplyRunCommandLayout(compact);
        ApplyDiagnosticsActionLayout(compact);
    }

    public void ResetScroll() =>
        SetupScroll.ChangeView(null, 0, null, disableAnimation: true);

    /// <summary>
    /// Commits the input/output directory text while the workbench is visible.
    /// The path boxes deliberately update on focus loss, so opening Settings,
    /// starting a run or closing/hiding the window must flush them explicitly.
    /// </summary>
    public bool CommitPendingTextEdits() =>
        TextEditCommitter.CommitPendingEdits(RunSetupRoot);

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
