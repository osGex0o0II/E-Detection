using System.ComponentModel;
using EDetection.Desktop.Infrastructure;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using EDetection.Desktop.ViewModels;

namespace EDetection.Desktop.Views;

public sealed partial class AppShellView : UserControl
{
    private static readonly TimeSpan PageEnterDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PageExitDuration = TimeSpan.FromMilliseconds(167);
    private static readonly TimeSpan PoetryFadeOutDuration = TimeSpan.FromMilliseconds(90);
    private static readonly TimeSpan PoetryFadeInDuration = TimeSpan.FromMilliseconds(110);

    private readonly MotionSettings _motionSettings = new();
    private readonly DispatcherQueueTimer _settingsExitTimer;
    private readonly DispatcherQueueTimer _workbenchExitTimer;
    private DispatcherQueueTimer? _poetryFadeTimer;
    private MainViewModel? _observedViewModel;
    private bool? _lastCompactLayout;
    private bool _isSettingsPageVisible;
    private bool _applyingTitleBarInset;
    private const double StackedStatusWidth = 1008;
    private const double CompactShellWidth = 1080;
    private const double ComfortableShellWidth = 1100;
    private const double CompactSetupRowWeight = 0.42;
    private const double CompactWorkbenchRowWeight = 0.58;
    private const double StatusPanelEntranceOffset = 6;

    public AppShellView()
    {
        InitializeComponent();
        _settingsExitTimer = CreateExitTimer(
            PageExitDuration,
            () =>
            {
                if (!_isSettingsPageVisible)
                {
                    ShellSettings.Visibility = Visibility.Collapsed;
                }
            });
        _workbenchExitTimer = CreateExitTimer(
            PageExitDuration,
            () =>
            {
                if (_isSettingsPageVisible)
                {
                    StatusBand.Visibility = Visibility.Collapsed;
                    WorkbenchLayout.Visibility = Visibility.Collapsed;
                    ViewModel?.SetPoetryPanelVisibility(false);
                }
            });
        _motionSettings.AnimationsEnabledChanged += MotionSettings_AnimationsEnabledChanged;
        ApplyStatusPanelTransitions();
        ConfigureKeyboardShortcuts();
        Loaded += AppShellView_Loaded;
        DataContextChanged += AppShellView_DataContextChanged;
        AppTitleBar.SizeChanged += (_, _) => QueueTitleBarInsetCorrection();
        AppTitleBar.LayoutUpdated += (_, _) => ApplyTitleBarInsetCorrection();
        ShellSettings.BackRequested += (_, _) => ShowWorkbench();
        ShellSettings.AboutRequested += (_, _) => AboutRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Progress and poetry enter the status band independently while a run
    /// starts.  A short native entrance keeps that change from snapping in;
    /// removed transitions when the system asks for reduced motion.
    /// </summary>
    private void ApplyStatusPanelTransitions()
    {
        var animationsEnabled = _motionSettings.AnimationsEnabled;
        SetEntranceTransition(ProgressPanel, animationsEnabled, StatusPanelEntranceOffset);
        SetEntranceTransition(PoetryPanel, animationsEnabled, StatusPanelEntranceOffset);
    }

    private static void SetEntranceTransition(UIElement element, bool enabled, double verticalOffset)
    {
        element.Transitions ??= new Microsoft.UI.Xaml.Media.Animation.TransitionCollection();
        element.Transitions.Clear();
        if (!enabled)
        {
            return;
        }

        element.Transitions.Add(new Microsoft.UI.Xaml.Media.Animation.EntranceThemeTransition
        {
            FromVerticalOffset = verticalOffset,
            IsStaggeringEnabled = false,
        });
    }

    private DispatcherQueueTimer CreateExitTimer(TimeSpan duration, Action onTick)
    {
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = duration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) => onTick();
        return timer;
    }

    /// <summary>
    /// Removes the system animation-preference subscription when the shell is
    /// torn down.  The Windows 10 1809-compatible probe lives in
    /// <see cref="MotionSettings"/>.
    /// </summary>
    public void DisposeMotionSettings()
    {
        _settingsExitTimer.Stop();
        _workbenchExitTimer.Stop();
        CancelPoetryFade(restoreOpacity: true);
        if (_observedViewModel is not null)
        {
            _observedViewModel.PoetryCrossFadeRequested -= ViewModel_PoetryCrossFadeRequested;
        }

        _motionSettings.AnimationsEnabledChanged -= MotionSettings_AnimationsEnabledChanged;
        _motionSettings.Dispose();
        ShellSettings.DisposeMotionSettings();
    }

    public FrameworkElement TitleBarElement => AppTitleBar;

    public bool IsWorkbenchVisible => !_isSettingsPageVisible;

    /// <summary>
    /// Shows the solid theme-aware page surface when no system backdrop is
    /// active, and lets the tinted backdrop surface carry the page when Mica or
    /// Acrylic is applied.
    /// </summary>
    public void SetBackdropSurfaceActive(bool isBackdropActive) =>
        OpaquePageSurface.Visibility = isBackdropActive
            ? Visibility.Collapsed
            : Visibility.Visible;

    public event EventHandler? AboutRequested;

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        ShowSettingsPage();

    private void SettingsButton_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        AnimatedIcon.SetState(SettingsAnimatedIcon, "PointerOver");

    private void SettingsButton_PointerExited(object sender, PointerRoutedEventArgs e) =>
        AnimatedIcon.SetState(SettingsAnimatedIcon, "Normal");

    private void ConfigureKeyboardShortcuts()
    {
        // Windows.System.VirtualKey has no comma member, so the OEM comma key
        // code is used directly for the conventional Ctrl+, Settings shortcut.
        var settingsAccelerator = new KeyboardAccelerator
        {
            Key = (Windows.System.VirtualKey)0xBC,
            Modifiers = Windows.System.VirtualKeyModifiers.Control,
        };
        settingsAccelerator.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (!_isSettingsPageVisible)
            {
                ShowSettingsPage();
            }
        };
        Root.KeyboardAccelerators.Add(settingsAccelerator);

        var backAccelerator = new KeyboardAccelerator
        {
            Key = Windows.System.VirtualKey.Left,
            Modifiers = Windows.System.VirtualKeyModifiers.Menu,
        };
        backAccelerator.Invoked += (_, args) =>
        {
            args.Handled = true;
            if (_isSettingsPageVisible)
            {
                ShowWorkbench();
            }
        };
        Root.KeyboardAccelerators.Add(backAccelerator);

        // The cancel flow tells the user to press Esc again; without this the
        // instruction was a promise the app never kept.  The Settings page owns
        // Escape while it is visible, so this only applies to the workbench.
        var cancelAccelerator = new KeyboardAccelerator
        {
            Key = Windows.System.VirtualKey.Escape,
        };
        cancelAccelerator.Invoked += (_, args) =>
        {
            if (_isSettingsPageVisible || ViewModel?.IsRunning != true)
            {
                return;
            }

            args.Handled = true;
            if (ViewModel.CancelCommand.CanExecute(null))
            {
                ViewModel.CancelCommand.Execute(null);
            }
        };
        Root.KeyboardAccelerators.Add(cancelAccelerator);
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    private void Root_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyResponsiveLayout(e.NewSize.Width);

    private void AppShellView_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_observedViewModel is not null)
        {
            _observedViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _observedViewModel.PoetryCrossFadeRequested -= ViewModel_PoetryCrossFadeRequested;
            _observedViewModel = null;
        }

        if (args.NewValue is MainViewModel newViewModel)
        {
            newViewModel.PropertyChanged += ViewModel_PropertyChanged;
            newViewModel.PoetryCrossFadeRequested += ViewModel_PoetryCrossFadeRequested;
            newViewModel.SetPoetryPanelVisibility(!_isSettingsPageVisible);
            _observedViewModel = newViewModel;
        }

        ApplyResponsiveLayout(Root.ActualWidth);
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsRunning))
        {
            ApplyResponsiveLayout(Root.ActualWidth);
        }
    }

    public void ShowSettingsPage(string? initialSectionName = null)
    {
        if (_isSettingsPageVisible)
        {
            if (!string.IsNullOrWhiteSpace(initialSectionName))
            {
                ShellSettings.NavigateToSectionByName(initialSectionName);
            }

            return;
        }

        _isSettingsPageVisible = true;
        _workbenchExitTimer.Stop();
        _settingsExitTimer.Stop();
        CancelPoetryFade(restoreOpacity: true);
        SettingsTitleBarButton.Visibility = Visibility.Collapsed;

        // Build the incoming page off-screen, then cross-fade it over the still
        // visible workbench.  Collapsing the workbench first produced an empty
        // frame for the whole entrance animation.
        var animationsEnabled = _motionSettings.AnimationsEnabled;
        ShellSettings.PrepareEntranceAnimation(animationsEnabled);
        ShellSettings.Visibility = Visibility.Visible;
        ShellSettings.PrepareForDisplay(initialSectionName);

        if (animationsEnabled)
        {
            PrepareWorkbenchExitAnimation();
            _workbenchExitTimer.Start();
        }
        else
        {
            StatusBand.Visibility = Visibility.Collapsed;
            WorkbenchLayout.Visibility = Visibility.Collapsed;
            ViewModel?.SetPoetryPanelVisibility(false);
        }

        // Let the initial opacity/translation commit before animating to the
        // final state; setting both in one turn would skip the transition.
        DispatcherQueue.TryEnqueue(() => ShellSettings.PlayEntranceAnimation(animationsEnabled));
        ShellSettings.FocusSearchOrNavigation();
    }

    public void OpenSettingsSection(string sectionName) =>
        ShowSettingsPage(sectionName);

    public void ShowWorkbench()
    {
        if (!_isSettingsPageVisible)
        {
            return;
        }

        _isSettingsPageVisible = false;
        _workbenchExitTimer.Stop();
        _settingsExitTimer.Stop();
        CancelPoetryFade(restoreOpacity: true);
        // The status band is still hidden here; move any prefetched poem in
        // before it becomes visible so the workbench never snaps to new text.
        ViewModel?.ApplyPendingPoetryStatusWhileHidden(isHidden: true);

        var animationsEnabled = _motionSettings.AnimationsEnabled;
        if (animationsEnabled)
        {
            ShellSettings.PlayExitAnimation(animationsEnabled: true);
            _settingsExitTimer.Start();
            PrepareWorkbenchEnterAnimation();
            DispatcherQueue.TryEnqueue(PlayWorkbenchEnterAnimation);
        }
        else
        {
            ShellSettings.ResetVisualState();
            ShellSettings.Visibility = Visibility.Collapsed;
            StatusBand.OpacityTransition = null;
            WorkbenchLayout.OpacityTransition = null;
            StatusBand.Opacity = 1;
            WorkbenchLayout.Opacity = 1;
        }

        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        ViewModel?.SetPoetryPanelVisibility(true);
        SettingsTitleBarButton.Visibility = Visibility.Visible;
        ApplyResponsiveLayout(Root.ActualWidth);
        SettingsTitleBarButton.Focus(FocusState.Programmatic);
    }

    private void PrepareWorkbenchExitAnimation()
    {
        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        StatusBand.OpacityTransition = null;
        WorkbenchLayout.OpacityTransition = null;
        StatusBand.Opacity = 1;
        WorkbenchLayout.Opacity = 1;

        StatusBand.OpacityTransition = new ScalarTransition { Duration = PageExitDuration };
        WorkbenchLayout.OpacityTransition = new ScalarTransition { Duration = PageExitDuration };
        StatusBand.Opacity = 0;
        WorkbenchLayout.Opacity = 0;
    }

    private void PrepareWorkbenchEnterAnimation()
    {
        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        StatusBand.OpacityTransition = null;
        WorkbenchLayout.OpacityTransition = null;
        StatusBand.Opacity = 0;
        WorkbenchLayout.Opacity = 0;

        StatusBand.OpacityTransition = new ScalarTransition { Duration = PageEnterDuration };
        WorkbenchLayout.OpacityTransition = new ScalarTransition { Duration = PageEnterDuration };
    }

    private void PlayWorkbenchEnterAnimation()
    {
        StatusBand.Opacity = 1;
        WorkbenchLayout.Opacity = 1;
    }

    private void MotionSettings_AnimationsEnabledChanged(object? sender, EventArgs e)
    {
        ApplyStatusPanelTransitions();
        if (_motionSettings.AnimationsEnabled)
        {
            return;
        }

        _settingsExitTimer.Stop();
        _workbenchExitTimer.Stop();
        CancelPoetryFade(restoreOpacity: true);
        ShellSettings.ResetVisualState();

        if (_isSettingsPageVisible)
        {
            StatusBand.Visibility = Visibility.Collapsed;
            WorkbenchLayout.Visibility = Visibility.Collapsed;
            ShellSettings.Visibility = Visibility.Visible;
            ViewModel?.SetPoetryPanelVisibility(false);
            return;
        }

        ShellSettings.Visibility = Visibility.Collapsed;
        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        ViewModel?.SetPoetryPanelVisibility(true);
        StatusBand.OpacityTransition = null;
        WorkbenchLayout.OpacityTransition = null;
        StatusBand.Opacity = 1;
        WorkbenchLayout.Opacity = 1;
    }

    private void ViewModel_PoetryCrossFadeRequested(object? sender, EventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        if (!viewModel.IsPoetryPanelEffectivelyVisible
            || !_motionSettings.AnimationsEnabled)
        {
            viewModel.ApplyPendingPoetryStatusForCrossFade();
            return;
        }

        CancelPoetryFade(restoreOpacity: true);
        PoetryPanel.OpacityTransition = new ScalarTransition { Duration = PoetryFadeOutDuration };
        PoetryPanel.Opacity = 0;

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = PoetryFadeOutDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            _poetryFadeTimer = null;
            if (ViewModel is not { } currentViewModel)
            {
                return;
            }

            currentViewModel.ApplyPendingPoetryStatusForCrossFade();
            PoetryPanel.OpacityTransition = new ScalarTransition { Duration = PoetryFadeInDuration };
            PoetryPanel.Opacity = 1;
        };
        _poetryFadeTimer = timer;
        timer.Start();
    }

    private void CancelPoetryFade(bool restoreOpacity)
    {
        _poetryFadeTimer?.Stop();
        _poetryFadeTimer = null;
        if (!restoreOpacity)
        {
            return;
        }

        PoetryPanel.OpacityTransition = null;
        PoetryPanel.Opacity = 1;
    }

    private void AppShellView_Loaded(object sender, RoutedEventArgs e)
    {
        QueueTitleBarInsetCorrection();
        if (Root.ActualWidth < CompactShellWidth)
        {
            QueueCompactScrollReset();
        }
    }

    private void ApplyResponsiveLayout(double width)
    {
        if (_isSettingsPageVisible)
        {
            return;
        }

        QueueTitleBarInsetCorrection();
        var compact = width < CompactShellWidth;
        var reduced = width < ComfortableShellWidth;
        var showProgress = ViewModel?.IsRunning == true;
        var stackedStatus = compact && width < StackedStatusWidth;
        var layoutModeChanged = _lastCompactLayout != compact;
        _lastCompactLayout = compact;

        StatusLayout.RowDefinitions[1].Height = stackedStatus ? GridLength.Auto : new GridLength(0);
        StatusLayout.RowDefinitions[2].Height = compact ? GridLength.Auto : new GridLength(0);
        StatusLayout.ColumnSpacing = stackedStatus ? 0 : compact ? 12 : 18;
        StatusLayout.RowSpacing = stackedStatus ? 6 : 8;
        StatusBand.Padding = compact
            ? new Thickness(16, 8, 16, 8)
            : new Thickness(24, 8, 24, 8);
        WorkbenchLayout.Padding = compact
            ? new Thickness(16)
            : new Thickness(24);
        WorkbenchLayout.ColumnSpacing = reduced ? 16 : 20;
        WorkbenchLayout.RowSpacing = compact ? 16 : 0;

        if (compact)
        {
            StatusTextColumn.Width = new GridLength(1, GridUnitType.Star);
            StatusProgressColumn.Width = showProgress
                ? new GridLength(1, GridUnitType.Star)
                : new GridLength(0);
            StatusPoetryColumn.Width = !showProgress
                ? new GridLength(1.4, GridUnitType.Star)
                : stackedStatus
                ? new GridLength(0)
                : new GridLength(1, GridUnitType.Star);

            Grid.SetRow(StatusTextPanel, 0);
            Grid.SetColumn(StatusTextPanel, 0);
            Grid.SetColumnSpan(StatusTextPanel, stackedStatus ? 3 : 1);
            Grid.SetRow(ProgressPanel, stackedStatus ? 1 : 0);
            Grid.SetColumn(ProgressPanel, stackedStatus ? 0 : 1);
            Grid.SetColumnSpan(ProgressPanel, stackedStatus ? 3 : 1);
            Grid.SetRow(PoetryPanel, 0);
            Grid.SetColumn(PoetryPanel, showProgress ? 2 : 1);
            Grid.SetColumnSpan(PoetryPanel, showProgress ? 1 : 2);

            SetupColumn.Width = new GridLength(1, GridUnitType.Star);
            WorkbenchColumn.Width = new GridLength(1, GridUnitType.Star);
            WorkbenchLayout.RowDefinitions[0].Height = new GridLength(CompactSetupRowWeight, GridUnitType.Star);
            // Both compact rows host their own ScrollViewer.  A fixed minimum
            // made their sum exceed a high-DPI work area clamped below 700 DIP,
            // leaving the bottom of the inner scroll viewports outside the
            // window; proportional star rows keep every pane reachable.
            WorkbenchLayout.RowDefinitions[0].MinHeight = 0;
            WorkbenchLayout.RowDefinitions[1].Height = new GridLength(CompactWorkbenchRowWeight, GridUnitType.Star);
            WorkbenchLayout.RowDefinitions[1].MinHeight = 0;

            Grid.SetRow(RunSetup, 0);
            Grid.SetColumn(RunSetup, 0);
            Grid.SetColumnSpan(RunSetup, 2);

            Grid.SetRow(WorkbenchScroll, 1);
            Grid.SetColumn(WorkbenchScroll, 0);
            Grid.SetColumnSpan(WorkbenchScroll, 2);
            if (layoutModeChanged)
            {
                QueueCompactScrollReset();
            }

            return;
        }

        StatusTextColumn.Width = showProgress
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(320);
        StatusProgressColumn.Width = !showProgress
            ? new GridLength(0)
            : reduced
            ? new GridLength(188)
            : new GridLength(220);
        StatusPoetryColumn.Width = new GridLength(1.4, GridUnitType.Star);

        Grid.SetRow(StatusTextPanel, 0);
        Grid.SetColumn(StatusTextPanel, 0);
        Grid.SetColumnSpan(StatusTextPanel, 1);
        Grid.SetRow(ProgressPanel, 0);
        Grid.SetColumn(ProgressPanel, 1);
        Grid.SetColumnSpan(ProgressPanel, 1);
        Grid.SetRow(PoetryPanel, 0);
        Grid.SetColumn(PoetryPanel, showProgress ? 2 : 1);
        Grid.SetColumnSpan(PoetryPanel, showProgress ? 1 : 2);

        SetupColumn.Width = new GridLength(reduced ? 340 : 380);
        WorkbenchColumn.Width = new GridLength(1, GridUnitType.Star);
        WorkbenchLayout.RowDefinitions[0].Height = new GridLength(1, GridUnitType.Star);
        WorkbenchLayout.RowDefinitions[0].MinHeight = 0;
        WorkbenchLayout.RowDefinitions[1].Height = new GridLength(0);
        WorkbenchLayout.RowDefinitions[1].MinHeight = 0;

        Grid.SetRow(RunSetup, 0);
        Grid.SetColumn(RunSetup, 0);
        Grid.SetColumnSpan(RunSetup, 1);

        Grid.SetRow(WorkbenchScroll, 0);
        Grid.SetColumn(WorkbenchScroll, 1);
        Grid.SetColumnSpan(WorkbenchScroll, 1);
        if (layoutModeChanged)
        {
            WorkbenchScroll.ChangeView(null, 0, null, disableAnimation: true);
        }
    }

    private void QueueCompactScrollReset()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            WorkbenchScroll.UpdateLayout();
            WorkbenchScroll.ChangeView(null, 0, null, disableAnimation: true);
            RunSetup.ResetScroll();
        });
    }

    private void QueueTitleBarInsetCorrection()
    {
        if (_isSettingsPageVisible)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(ApplyTitleBarInsetCorrection);
    }

    private void ApplyTitleBarInsetCorrection()
    {
        if (_applyingTitleBarInset
            || App.CurrentWindow is null
            || XamlRoot is null)
        {
            return;
        }

        var scale = XamlRoot.RasterizationScale;
        var rightInset = App.CurrentWindow.AppWindow.TitleBar.RightInset;
        if (scale <= 0 || rightInset <= 0)
        {
            return;
        }

        // The TitleBar control currently writes the physical right inset into
        // the XAML padding column without dividing by the rasterization scale.
        // At non-100% DPI that pushes the right header inwards by the inset
        // again; keep the padding in DIPs so the header stays next to the
        // caption buttons.
        var insetDip = rightInset / scale;
        _applyingTitleBarInset = true;
        try
        {
            if (AppTitleBar.TrySetRightPaddingDip(insetDip))
            {
                DispatcherQueue.TryEnqueue(
                    Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    AppTitleBar.RecomputeDragRegions);
            }
        }
        finally
        {
            _applyingTitleBarInset = false;
        }
    }
}
