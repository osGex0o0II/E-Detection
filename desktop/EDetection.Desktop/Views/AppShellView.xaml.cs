using System.ComponentModel;
using System.Numerics;
using EDetection.Desktop.Infrastructure;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using EDetection.Desktop.ViewModels;
using Windows.Foundation.Metadata;
using Windows.UI.ViewManagement;

namespace EDetection.Desktop.Views;

public sealed partial class AppShellView : UserControl
{
    private static readonly TimeSpan PageEnterDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PageExitDuration = TimeSpan.FromMilliseconds(167);
    private const double PageBodyEnterTranslationDistance = 10;
    private const double PageBodyExitTranslationDistance = 6;

    private readonly MotionSettings _motionSettings = new();
    private readonly UISettings _uiSettings = new();
    private readonly DispatcherQueueTimer _settingsExitTimer;
    private readonly DispatcherQueueTimer _workbenchExitTimer;
    private DispatcherQueueTimer? _compactScrollResetTimer;
    private MainViewModel? _observedViewModel;
    private bool? _lastCompactLayout;
    private bool _isSettingsPageVisible;
    private bool _applyingTitleBarInset;
    private bool _textScaleEventSubscribed;
    private bool? _lastShowPoetry;
    private const double CompactShellWidth = 900;
    private const double ComfortableShellWidth = 1100;
    private const double PoetryVisibilityHysteresisDip = 20;
    private const double CompactHeightThreshold = 620;
    private const double CompactContentHeightThreshold = 560;
    private const double FallbackTitleBarHeight = 48;
    private const string WindowTitle = "E-Detection";
    private const double CompactSetupRowWeight = 0.45;
    private const double CompactWorkbenchRowWeight = 0.55;
    private const double SetupColumnRatio = 0.31;
    private const double MinSetupColumnWidth = 300;
    private const double MaxSetupColumnWidth = 340;

    private void RunSetup_ReviewDetailsRequested(object? sender, EventArgs e) =>
        DetectionWorkbench.ShowDetails();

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
                }
            });
        _motionSettings.AnimationsEnabledChanged += MotionSettings_AnimationsEnabledChanged;
        SubscribeTextScaleChanges();
        ConfigureKeyboardShortcuts();
        Loaded += AppShellView_Loaded;
        Unloaded += AppShellView_Unloaded;
        DataContextChanged += AppShellView_DataContextChanged;
        // TitleBar.Title is intentionally empty: the branded text lives in
        // LeftHeader so the shell never renders a second "E-Detection".  Keep
        // the native window title (taskbar, Alt+Tab, Narrator) in sync here
        // once the window exists.
        DispatcherQueue.TryEnqueue(ApplyWindowTitle);
        AppTitleBar.SizeChanged += (_, _) => QueueTitleBarInsetCorrection();
        AppTitleBar.LayoutUpdated += (_, _) => ApplyTitleBarInsetCorrection();
        ShellSettings.BackRequested += (_, _) => ShowWorkbench();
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
        UnsubscribeTextScaleChanges();
        _settingsExitTimer.Stop();
        _workbenchExitTimer.Stop();
        _compactScrollResetTimer?.Stop();
        _compactScrollResetTimer = null;
        CancelPoetryFade();
        if (_observedViewModel is not null)
        {
            _observedViewModel.PoetryCrossFadeRequested -= ViewModel_PoetryCrossFadeRequested;
            _observedViewModel.CommitPendingEditsRequested -= ViewModel_CommitPendingEditsRequested;
        }

        _motionSettings.AnimationsEnabledChanged -= MotionSettings_AnimationsEnabledChanged;
        _motionSettings.Dispose();
        ShellSettings.DisposeMotionSettings();
    }

    private void AppShellView_Unloaded(object sender, RoutedEventArgs e) =>
        UnsubscribeTextScaleChanges();

    private void SubscribeTextScaleChanges()
    {
        // Probe the event before subscribing: TextScaleFactorChanged exists on
        // Windows 10 1803 and later, while the shell still supports 1809.
        if (!ApiInformation.IsEventPresent(
                "Windows.UI.ViewManagement.UISettings",
                "TextScaleFactorChanged"))
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged += UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = true;
    }

    private void UnsubscribeTextScaleChanges()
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
        DispatcherQueue.TryEnqueue(
            () => ApplyResponsiveLayout(Root.ActualWidth, Root.ActualHeight));

    public FrameworkElement TitleBarElement => AppTitleBar;

    /// <summary>
    /// Shows the solid theme-aware page surface when no system backdrop is
    /// active, and lets the tinted backdrop surface carry the page when Mica or
    /// Acrylic is applied.
    /// </summary>
    public void SetBackdropSurfaceActive(bool isBackdropActive) =>
        OpaquePageSurface.Visibility = isBackdropActive
            ? Visibility.Collapsed
            : Visibility.Visible;

    private void SettingsButton_Click(object sender, RoutedEventArgs e) =>
        ShowSettingsPage();

    private void BackButton_Click(object sender, RoutedEventArgs e) =>
        ShowWorkbench();

    private void SettingsButton_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (_motionSettings.AnimationsEnabled)
        {
            AnimatedIcon.SetState(SettingsAnimatedIcon, "PointerOver");
        }
    }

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
        ApplyResponsiveLayout(e.NewSize.Width, e.NewSize.Height);

    private void AppShellView_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_observedViewModel is not null)
        {
            _observedViewModel.PropertyChanged -= ViewModel_PropertyChanged;
            _observedViewModel.PoetryCrossFadeRequested -= ViewModel_PoetryCrossFadeRequested;
            _observedViewModel.CommitPendingEditsRequested -= ViewModel_CommitPendingEditsRequested;
            _observedViewModel = null;
        }

        if (args.NewValue is MainViewModel newViewModel)
        {
            newViewModel.PropertyChanged += ViewModel_PropertyChanged;
            newViewModel.PoetryCrossFadeRequested += ViewModel_PoetryCrossFadeRequested;
            newViewModel.CommitPendingEditsRequested += ViewModel_CommitPendingEditsRequested;
            _observedViewModel = newViewModel;
        }

        ApplyResponsiveLayout(Root.ActualWidth, Root.ActualHeight);
    }

    private void ViewModel_CommitPendingEditsRequested(object? sender, EventArgs e) =>
        CommitPendingEdits();

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.IsRunning)
            or nameof(MainViewModel.EnablePoetryStatus))
        {
            ApplyResponsiveLayout(Root.ActualWidth, Root.ActualHeight);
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

        // Entering Settings is a save boundary for the workbench path fields:
        // the page transition collapses the workbench without moving focus.
        RunSetup.CommitPendingTextEdits();
        _isSettingsPageVisible = true;
        _workbenchExitTimer.Stop();
        _settingsExitTimer.Stop();
        CancelPoetryFade();
        // Every real page switch rotates the poem so the shared header shows a
        // fresh line on the incoming surface.  Both the workbench and Settings
        // headers bind to the same view-model state.
        ViewModel?.RotatePoetryForPageChange();
        ApplyPoetryStatusVisibility(Root.ActualWidth);
        SettingsTitleBarButton.Visibility = Visibility.Collapsed;
        SettingsBackButton.Visibility = Visibility.Visible;

        // Build the incoming page off-screen, then cross-fade it over the still
        // visible workbench.  Collapsing the workbench first produced an empty
        // frame for the whole entrance animation.
        ShellSettings.SetCompactHeight(IsCompactHeight(Root.ActualHeight));
        var animationsEnabled = _motionSettings.AnimationsEnabled;
        ShellSettings.PrepareEntranceAnimation(animationsEnabled);
        ShellSettings.Visibility = Visibility.Visible;
        ShellSettings.PrepareForDisplay(initialSectionName);

        if (!animationsEnabled)
        {
            StatusBand.Visibility = Visibility.Collapsed;
            WorkbenchLayout.Visibility = Visibility.Collapsed;
        }

        // Keep the workbench fully visible until the Settings page exists.
        // Starting both animations on the next dispatcher turn guarantees the
        // first frame is a cross-fade over real content instead of an empty
        // page, and keeps the shared poem header in one stable position.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isSettingsPageVisible)
            {
                return;
            }

            if (animationsEnabled)
            {
                PrepareWorkbenchExitAnimation();
                _workbenchExitTimer.Start();
            }

            ShellSettings.PlayEntranceAnimation(animationsEnabled);
        });
        ShellSettings.FocusSearchOrNavigation();
    }

    public void OpenSettingsSection(string sectionName) =>
        ShowSettingsPage(sectionName);

    /// <summary>
    /// Commits detector NumberBox text that has not reached the view model yet.
    /// Callers use this before flushing at window, tray, session and page
    /// boundaries so the last visible input is never discarded.
    /// </summary>
    public bool CommitPendingDetectionEdits() => ShellSettings.CommitPendingDetectionEdits();

    /// <summary>
    /// Commits plain TextBox/PasswordBox text on both page surfaces.  The
    /// workbench path fields and the settings poetry/push-channel/text fields
    /// use LostFocus updates, so a close or hide that does not move focus must
    /// flush them explicitly.
    /// </summary>
    public bool CommitPendingTextEdits() =>
        RunSetup.CommitPendingTextEdits() | ShellSettings.CommitPendingTextEdits();

    /// <summary>
    /// Combined boundary commit used before start/import/export/close/hide.
    /// </summary>
    public void CommitPendingEdits()
    {
        CommitPendingTextEdits();
        CommitPendingDetectionEdits();
    }

    public void ShowWorkbench()
    {
        if (!_isSettingsPageVisible)
        {
            return;
        }

        _isSettingsPageVisible = false;
        _workbenchExitTimer.Stop();
        _settingsExitTimer.Stop();
        CancelPoetryFade();
        ViewModel?.RotatePoetryForPageChange();
        // Leaving Settings is a save boundary: debounced detector edits, text
        // still sitting in a NumberBox editor and plain text fields are flushed
        // before the workbench becomes interactive again.
        CommitPendingEdits();
        ViewModel?.FlushDetectionConfig();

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
            WorkbenchLayout.TranslationTransition = null;
            StatusBand.Opacity = 1;
            WorkbenchLayout.Opacity = 1;
            WorkbenchLayout.Translation = Vector3.Zero;
        }

        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        SettingsBackButton.Visibility = Visibility.Collapsed;
        SettingsTitleBarButton.Visibility = Visibility.Visible;
        ApplyResponsiveLayout(Root.ActualWidth, Root.ActualHeight);
        SettingsTitleBarButton.Focus(FocusState.Programmatic);
    }

    private void PrepareWorkbenchExitAnimation()
    {
        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        StatusBand.OpacityTransition = null;
        WorkbenchLayout.OpacityTransition = null;
        WorkbenchLayout.TranslationTransition = null;
        StatusBand.Opacity = 1;
        WorkbenchLayout.Opacity = 1;
        WorkbenchLayout.Translation = Vector3.Zero;

        // The status band carries the shared poem, so it only cross-fades.
        // The workbench body adds a short upward drift; the Settings body
        // enters from below at the same time, keeping one continuous motion.
        StatusBand.OpacityTransition = new ScalarTransition { Duration = PageExitDuration };
        WorkbenchLayout.OpacityTransition = new ScalarTransition { Duration = PageExitDuration };
        WorkbenchLayout.TranslationTransition = new Vector3Transition { Duration = PageExitDuration };
        StatusBand.Opacity = 0;
        WorkbenchLayout.Opacity = 0;
        WorkbenchLayout.Translation = new Vector3(0, -(float)PageBodyExitTranslationDistance, 0);
    }

    private void PrepareWorkbenchEnterAnimation()
    {
        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        StatusBand.OpacityTransition = null;
        WorkbenchLayout.OpacityTransition = null;
        WorkbenchLayout.TranslationTransition = null;
        StatusBand.Opacity = 0;
        WorkbenchLayout.Opacity = 0;
        WorkbenchLayout.Translation = new Vector3(0, (float)PageBodyEnterTranslationDistance, 0);

        StatusBand.OpacityTransition = new ScalarTransition { Duration = PageEnterDuration };
        WorkbenchLayout.OpacityTransition = new ScalarTransition { Duration = PageEnterDuration };
        WorkbenchLayout.TranslationTransition = new Vector3Transition { Duration = PageEnterDuration };
    }

    private void PlayWorkbenchEnterAnimation()
    {
        StatusBand.Opacity = 1;
        WorkbenchLayout.Opacity = 1;
        WorkbenchLayout.Translation = Vector3.Zero;
    }

    private void MotionSettings_AnimationsEnabledChanged(object? sender, EventArgs e)
    {
        // A pointer-over state set before the preference changed must not stay
        // frozen mid-animation when reduced motion turns on.
        AnimatedIcon.SetState(SettingsAnimatedIcon, "Normal");
        if (_motionSettings.AnimationsEnabled)
        {
            return;
        }

        _settingsExitTimer.Stop();
        _workbenchExitTimer.Stop();
        CancelPoetryFade();
        ShellSettings.ResetVisualState();

        if (_isSettingsPageVisible)
        {
            StatusBand.Visibility = Visibility.Collapsed;
            WorkbenchLayout.Visibility = Visibility.Collapsed;
            WorkbenchLayout.TranslationTransition = null;
            WorkbenchLayout.Translation = Vector3.Zero;
            ShellSettings.Visibility = Visibility.Visible;
            return;
        }

        ShellSettings.Visibility = Visibility.Collapsed;
        StatusBand.Visibility = Visibility.Visible;
        WorkbenchLayout.Visibility = Visibility.Visible;
        StatusBand.OpacityTransition = null;
        WorkbenchLayout.OpacityTransition = null;
        WorkbenchLayout.TranslationTransition = null;
        StatusBand.Opacity = 1;
        WorkbenchLayout.Opacity = 1;
        WorkbenchLayout.Translation = Vector3.Zero;
    }

    private void ViewModel_PoetryCrossFadeRequested(object? sender, EventArgs e)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        // The Settings page hosts the same poem but a second control instance.
        // Fade the surface the user is actually looking at; when the poem is
        // folded (running or narrow effective width) apply directly instead of
        // animating an invisible element.
        var animationsEnabled = _motionSettings.AnimationsEnabled
            && (_isSettingsPageVisible
                ? ShellSettings.IsPoetryStatusVisible
                : PoetryPanel.IsPresented);
        if (!viewModel.IsPoetryPanelEffectivelyVisible || !animationsEnabled)
        {
            CancelPoetryFade();
            viewModel.ApplyPendingPoetryStatusForCrossFade();
            return;
        }

        CancelPoetryFade();
        if (_isSettingsPageVisible)
        {
            ShellSettings.CrossFadePoetry(
                () => viewModel.ApplyPendingPoetryStatusForCrossFade(),
                animationsEnabled: true);
            return;
        }

        PoetryPanel.CrossFade(
            () => viewModel.ApplyPendingPoetryStatusForCrossFade(),
            animationsEnabled: true);
    }

    private void CancelPoetryFade()
    {
        PoetryPanel.CancelCrossFade();
        ShellSettings.CancelPoetryCrossFade();
    }

    internal bool HasPendingProfile => ShellSettings.HasPendingProfile;

    internal void InvalidateProfiles() => ShellSettings.InvalidateProfiles(_isSettingsPageVisible);

    internal void PrepareLaunchCover()
    {
        if (!_motionSettings.AnimationsEnabled) return;
        LaunchCover.Visibility = Visibility.Visible;
        LaunchCover.Loaded += PlayLaunchTransition;
    }

    private async void PlayLaunchTransition(object sender, RoutedEventArgs args)
    {
        LaunchCover.Loaded -= PlayLaunchTransition;
        try
        {
            if (!_motionSettings.AnimationsEnabled) return;
            var done = new TaskCompletionSource<bool>();
            LaunchTransition.Completed += (_, _) => done.TrySetResult(true);
            LaunchTransition.Begin();
            await Task.WhenAny(done.Task, Task.Delay(750));
        }
        catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
        finally
        {
            LaunchCover.Visibility = Visibility.Collapsed;
        }
    }

    private void AppShellView_Loaded(object sender, RoutedEventArgs e)
    {
        ApplyWindowTitle();
        QueueTitleBarInsetCorrection();
        ApplyResponsiveLayout(Root.ActualWidth, Root.ActualHeight);
        if (Root.ActualWidth < CompactShellWidth)
        {
            QueueCompactScrollReset();
        }
    }

    /// <summary>
    /// Keeps the native window title (taskbar, Alt+Tab, Narrator) separate from
    /// the XAML TitleBar.Title, which now stays empty because the brand text is
    /// part of the left header.
    /// </summary>
    private static void ApplyWindowTitle()
    {
        if (App.CurrentWindow is { } window)
        {
            window.AppWindow.Title = WindowTitle;
        }
    }

    /// <summary>
    /// The work area on a 1920x1080 display at 200% DPI leaves roughly 520
    /// DIP of height.  Below 620 DIP the regular status band and workbench
    /// paddings no longer fit, so a dedicated compact-height state tightens
    /// them instead of clipping the bottom of either scroll viewport.
    /// </summary>
    private bool IsCompactHeight(double height)
    {
        if (height <= 0)
        {
            return false;
        }

        var titleBarHeight = AppTitleBar.ActualHeight > 0
            ? AppTitleBar.ActualHeight
            : FallbackTitleBarHeight;
        return height < CompactHeightThreshold
            || height - titleBarHeight < CompactContentHeightThreshold;
    }

    private double GetTextScaleFactor() => Math.Max(1, _uiSettings.TextScaleFactor);

    /// <summary>
    /// Both page headers share one poem decision: enabled, idle and enough
    /// unscaled width for the status content to keep its room.  The Settings
    /// page must not derive a different threshold from its narrower scroll
    /// viewport, or 920 DIP would show the poem on one page only.  Once the
    /// poem is on screen it is kept until the effective width falls 20 DIP
    /// below the entry threshold, so a drag around 900 DIP cannot make it
    /// flicker.  The compact width layout has no poem column at all, so that
    /// layout still wins at raw widths below 900 DIP.
    /// </summary>
    private bool ShouldShowPoetry(double width)
    {
        if (ViewModel is not { EnablePoetryStatus: true }
            || width < CompactShellWidth)
        {
            return false;
        }

        var effectiveWidth = width / GetTextScaleFactor();
        var threshold = _lastShowPoetry == true
            ? CompactShellWidth - PoetryVisibilityHysteresisDip
            : CompactShellWidth;
        return effectiveWidth >= threshold;
    }

    private void ApplyPoetryStatusVisibility(double width)
    {
        // The shell can run a layout pass before the window has a size (or
        // while a page hand-off temporarily reports zero).  A zero width is
        // not a user decision to hide the poem; wait for the real size change
        // so the cached presentation state cannot latch onto a transient.
        if (width <= 0)
        {
            return;
        }

        var showPoetry = ShouldShowPoetry(width);
        // The view model needs the same surface decision so a poem that is
        // folded away (running, completion hand-off, compact or narrow) can
        // never apply a pending line behind the visible surface.  This flag
        // is presentation-only: it must not rotate the queue.
        ViewModel?.SetPoetrySurfaceVisible(showPoetry);
        if (!showPoetry && _lastShowPoetry != false)
        {
            // Stop a settings cross-fade before the fold starts; SetPresent
            // then owns the 90 ms fade-out.  The hide state is cached below,
            // so later layout passes cannot collapse that fade early.
            CancelPoetryFade();
        }

        if (_lastShowPoetry == showPoetry)
        {
            return;
        }

        _lastShowPoetry = showPoetry;
        // The author, dynasty and source stay visible at every height.
        PoetryPanel.ShowSource = true;
        // The shared control fades itself out before collapsing and fades
        // back in after becoming visible; the Settings header uses the same
        // control and decision, so the two surfaces always move together.
        var animationsEnabled = _motionSettings.AnimationsEnabled;
        PoetryPanel.SetPresent(showPoetry, animationsEnabled);
        ShellSettings.SetPoetryStatusVisibility(showPoetry, animationsEnabled);
    }

    private void ApplyResponsiveLayout(double width, double height)
    {
        var compactHeight = IsCompactHeight(height);
        ShellSettings.SetCompactHeight(compactHeight);
        RunSetup.SetCompactHeight(compactHeight);
        DetectionWorkbench.SetCompactHeight(compactHeight);
        ApplyPoetryStatusVisibility(width);

        if (_isSettingsPageVisible)
        {
            return;
        }

        QueueTitleBarInsetCorrection();
        var compact = width < CompactShellWidth;
        var reduced = width < ComfortableShellWidth;
        var showPoetry = ShouldShowPoetry(width);
        var layoutModeChanged = _lastCompactLayout != compact;
        _lastCompactLayout = compact;

        StatusLayout.ColumnSpacing = compactHeight ? 8 : compact ? 12 : 18;
        StatusBand.Padding = compactHeight
            ? new Thickness(12, 4, 12, 4)
            : compact
                ? new Thickness(16, 8, 16, 8)
                : new Thickness(24, 8, 24, 8);
        WorkbenchLayout.Padding = compactHeight
            ? new Thickness(12)
            : compact || reduced
                ? new Thickness(16)
                : new Thickness(24);
        WorkbenchLayout.ColumnSpacing = compactHeight ? 12 : reduced ? 16 : 20;
        WorkbenchLayout.RowSpacing = compact ? (compactHeight ? 8 : 16) : 0;

        if (compact)
        {
            StatusTextColumn.Width = new GridLength(1, GridUnitType.Star);
            // The compact band has no poem column; its balance column is not
            // needed either, so the status text owns the full width.
            StatusPoetryColumn.Width = new GridLength(0);
            StatusBalanceColumn.Width = new GridLength(0);

            Grid.SetColumn(StatusTextPanel, 0);
            Grid.SetColumn(PoetryPanel, 1);
            StatusTextPanel.Visibility = Visibility.Visible;

            SetupColumn.Width = new GridLength(1, GridUnitType.Star);
            WorkbenchColumn.Width = new GridLength(1, GridUnitType.Star);
            WorkbenchLayout.RowDefinitions[0].Height = new GridLength(CompactSetupRowWeight, GridUnitType.Star);
            // Both compact rows host their own ScrollViewer.  A fixed minimum
            // made their sum exceed a high-DPI work area clamped below 520 DIP,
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

        StatusTextColumn.Width = new GridLength(1, GridUnitType.Star);
        StatusPoetryColumn.Width = showPoetry
            ? GridLength.Auto
            : new GridLength(0);
        // The empty balance column mirrors the status text column, so the
        // poem's Auto column stays exactly in the window center while the
        // status text can use the left half.
        StatusBalanceColumn.Width = showPoetry
            ? new GridLength(1, GridUnitType.Star)
            : new GridLength(0);

        Grid.SetColumn(StatusTextPanel, 0);
        Grid.SetColumn(PoetryPanel, 1);
        Grid.SetColumnSpan(PoetryPanel, 1);
        // While a run is in flight the poem is the status band's only content:
        // the transient "正在完成 / 汇总中" counters were duplicating the
        // workbench and squeezing the poem out of the centre.  Compact layouts
        // have no poem column, so they keep the status text there.
        StatusTextPanel.Visibility = showPoetry && ViewModel?.IsRunning == true
            ? Visibility.Collapsed
            : Visibility.Visible;

        // Grow the setup rail with the window but keep it compact enough for
        // the workbench metrics; the ratio only applies between the clamps.
        var setupColumnWidth = Math.Clamp(
            width * SetupColumnRatio,
            MinSetupColumnWidth,
            MaxSetupColumnWidth);
        SetupColumn.Width = new GridLength(setupColumnWidth);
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

    /// <summary>
    /// The responsive pass that switches rows to star sizing and shrinks card
    /// padding runs a second measure after the first reset.  That measure can
    /// leave the workbench scrolled by a few dozen DIP, enough to hide the
    /// metric labels at 520 DIP.  Reset once more after the layout settles;
    /// the second pass is a one-shot correction for the layout transition, so
    /// it must not be skipped when the transient offset is larger under text
    /// scaling.
    /// </summary>
    private void QueueCompactScrollReset()
    {
        ResetCompactScroll();
        _compactScrollResetTimer?.Stop();
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            _compactScrollResetTimer = null;
            ResetCompactScroll();
        };
        _compactScrollResetTimer = timer;
        timer.Start();
    }

    private void ResetCompactScroll()
    {
        WorkbenchScroll.UpdateLayout();
        WorkbenchScroll.ChangeView(null, 0, null, disableAnimation: true);
        RunSetup.ResetScroll();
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
