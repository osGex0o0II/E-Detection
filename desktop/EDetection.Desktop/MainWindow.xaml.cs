using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.Desktop.ViewModels;
using EDetection.Desktop.Views;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation.Metadata;
using Windows.Graphics;
using Windows.System.Power;
using Windows.UI;
using Windows.UI.ViewManagement;
using WinRT.Interop;
using WinUIEx.Messaging;

namespace EDetection.Desktop;

public sealed partial class MainWindow : Window, IDisposable
{
    private readonly TaskbarProgressService _taskbarProgress = new();
    private readonly DesktopNotificationService _desktopNotifications = new();
    private readonly PushChannelDispatcher _remoteNotifications;
    private readonly ShellResourceService _shellResources = new();
    private readonly TrayIconService _trayIcon;
    private readonly WindowMessageMonitor _windowMessageMonitor;
    private readonly nint _windowHandle;
    private readonly string _idleIconPath;
    private readonly string _runningIconPath;
    private readonly AccessibilitySettings _accessibilitySettings = new();
    private readonly UISettings _uiSettings = new();
    private DispatcherQueueTimer? _automaticUpdateCheckTimer;
    private CancellationTokenSource? _automaticUpdateCheckCts;
    private CancellationTokenSource _updateOperationCts = new();
    private int _automaticUpdateCheckGeneration;
    private bool _windowShowsRunningIcon;
    private bool _windowIconInitialized;
    private bool _highContrastEventSubscribed;
    private bool _advancedEffectsEventSubscribed;
    private bool _energySaverEventSubscribed;
    private bool _isExitRequested;
    private bool _isHiddenToTray;
    private bool _isSessionEnding;
    private bool _shellResourcesCleanedUp;
    private bool _isClosed;
    private bool _closeConfirmed;
    private bool _closePromptOpen;
    private bool _poetryActivationSeen;

    private const uint WmQueryEndSession = 0x0011;
    private const uint WmEndSession = 0x0016;
    private const uint WmGetMinMaxInfo = 0x0024;
    private const string UISettingsTypeName = "Windows.UI.ViewManagement.UISettings";
    private const string AccessibilitySettingsTypeName = "Windows.UI.ViewManagement.AccessibilitySettings";
    private const string PowerManagerTypeName = "Windows.System.Power.PowerManager";
    private const string HighContrastChangedEventName = "HighContrastChanged";
    private const string AdvancedEffectsEnabledChangedEventName = "AdvancedEffectsEnabledChanged";
    private const string EnergySaverStatusChangedEventName = "EnergySaverStatusChanged";

    public MainViewModel ViewModel { get; }

    public MainWindow(
        MainViewModel viewModel,
        PushChannelDispatcher pushChannelDispatcher)
    {
        ViewModel = viewModel;
        _remoteNotifications = pushChannelDispatcher;
        InitializeComponent();
        Shell.DataContext = ViewModel;
        _windowHandle = WindowNative.GetWindowHandle(this);
        _idleIconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", "app.ico");
        _runningIconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "Icons", "running.ico");
        _trayIcon = new TrayIconService(
            _windowHandle,
            _idleIconPath,
            _runningIconPath);
        _windowMessageMonitor = new WindowMessageMonitor(this);
        _windowMessageMonitor.WindowMessageReceived += OnWindowMessageReceived;
        _trayIcon.ShowRequested += (_, _) =>
        {
            ShowFromTray();
            Shell.ShowWorkbench();
        };
        _trayIcon.ExitRequested += (_, _) => ExitFromTray();
        _trayIcon.StartRequested += (_, _) =>
        {
            // The tray can start a run while Settings is open.  Commit visible
            // text and NumberBox text before the start command flushes the
            // view model.
            CommitPendingEdits();
            ExecuteTrayCommand(ViewModel.StartCommand);
        };
        _trayIcon.CancelRequested += (_, _) => ExecuteTrayCommand(ViewModel.CancelCommand);
        _trayIcon.OpenReportRequested += (_, _) => ExecuteTrayCommand(ViewModel.OpenCurrentReportCommand);
        _trayIcon.OpenReportFolderRequested += (_, _) => ExecuteTrayCommand(ViewModel.OpenCurrentReportFolderCommand);
        _desktopNotifications.Activated += DesktopNotifications_Activated;
        _desktopNotifications.Register();
        Activated += MainWindow_Activated;
        Activated += MainWindow_AppearanceActivated;
        Activated += MainWindow_PoetryActivationChanged;
        AppWindow.Changed += AppWindow_Changed;
        Shell.ActualThemeChanged += (_, _) =>
            ApplyCaptionButtonTheme(ResolveEffectiveTheme(Shell.RequestedTheme));
        SubscribeSystemAppearanceChanges();
        Shell.Unloaded += Shell_Unloaded;

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(Shell.TitleBarElement);
        AppWindow.TitleBar.PreferredTheme = TitleBarTheme.UseDefaultAppMode;
        AppWindow.Closing += AppWindow_Closing;
        ApplyWindowSizeConstraints();
        RestoreWindowPlacement();
        ViewModel.ConfirmUpdateDownloadAsync = ShowUpdateConfirmationAsync;
        ViewModel.UpdateCancellationTokenProvider = () => _updateOperationCts.Token;
        ViewModel.IsUpdatePromptAvailable = CanShowUpdatePrompt;
        ViewModel.UpdateCheckScheduleRequested += HandleUpdateCheckScheduleRequested;
        InitializeAutomaticUpdateChecks();
        ViewModel.AppearanceChanged += (_, _) => ApplyAppearance();
        ViewModel.DesktopNotificationRequested += ViewModel_DesktopNotificationRequested;
        ViewModel.PropertyChanged += ViewModel_PropertyChanged;
        Closed += (_, _) =>
        {
            _isClosed = true;
            CleanupShellResources(savePlacement: true);
        };
        ApplyAppearance();
        UpdateShellStatus();
        UpdateTrayCommands();
    }

    private async void MainWindow_Activated(object sender, WindowActivatedEventArgs args)
    {
        Activated -= MainWindow_Activated;
        await Task.Delay(TimeSpan.FromSeconds(2));
        if (_isClosed)
        {
            return;
        }

        // Nothing started here is essential to the shell.  This is an async void
        // handler, so an exception escaping it has no caller to observe it and
        // terminates the process - a bad persisted setting would otherwise kill
        // the app a couple of seconds after every launch, with no way back in.
        await RunBackgroundTaskAsync(
            ViewModel.PrefetchPoetryStatusAsync,
            "Poetry status prefetch failed");
    }

    private void MainWindow_PoetryActivationChanged(object sender, WindowActivatedEventArgs args)
    {
        // Deactivation covers minimize even on systems where AppWindow.Changed
        // does not report a presenter/visibility transition.
        UpdatePoetryPanelVisibility();

        // The first activation is covered by the delayed startup prefetch in
        // MainWindow_Activated; every later activation (and deactivation) is a
        // fresh opportunity to get the next poem ready off-screen.
        if (!_poetryActivationSeen)
        {
            _poetryActivationSeen = true;
            return;
        }

        _ = RunBackgroundTaskAsync(
            ViewModel.PrefetchPoetryStatusAsync,
            "Poetry status prefetch failed");
    }

    private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args) =>
        UpdatePoetryPanelVisibility();

    private void UpdatePoetryPanelVisibility()
    {
        // Both page surfaces host the poem now, so opening Settings or
        // returning to the workbench is not a hidden period.  Only the real
        // window states (tray, minimize, restore) may rotate the queue.
        ViewModel.SetPoetryPanelVisibility(
            AppWindow.IsVisible && !IsWindowMinimized());
    }

    private bool IsWindowMinimized() =>
        AppWindow.Presenter is OverlappedPresenter presenter
        && presenter.State == OverlappedPresenterState.Minimized;

    private void MainWindow_AppearanceActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            return;
        }

        ApplyCaptionButtonTheme(ResolveEffectiveTheme(Shell.RequestedTheme));
    }

    private static async Task RunBackgroundTaskAsync(Func<Task> operation, string failureDescription)
    {
        try
        {
            await operation();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.WriteException(failureDescription, ex);
        }
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_isSessionEnding)
        {
            return;
        }

        // Neither a running detection nor unsaved threshold edits may be
        // destroyed by a stray window close or a tray Exit click.  Pending
        // auto-save edits and plain text fields are flushed first; a validation
        // failure keeps the dirty state and still asks before discarding
        // anything.
        CommitPendingEdits();
        if (!ViewModel.IsRunning)
        {
            ViewModel.FlushDetectionConfig();
        }

        var action = ShellClosePolicy.Resolve(
            closeConfirmed: _closeConfirmed,
            exitRequested: _isExitRequested,
            isRunning: ViewModel.IsRunning,
            isDetectionConfigDirty: ViewModel.IsDetectionConfigDirty,
            closeToTrayOnClose: ViewModel.CloseToTrayOnClose);
        if (action == ShellCloseAction.PromptForUnsavedWork)
        {
            args.Cancel = true;
            _ = PromptCloseWithUnsavedWorkAsync();
            return;
        }

        if (action == ShellCloseAction.Exit)
        {
            return;
        }

        args.Cancel = HideToTray();
    }

    private async Task PromptCloseWithUnsavedWorkAsync()
    {
        if (_closePromptOpen)
        {
            return;
        }

        if (Shell.XamlRoot is null)
        {
            // The close was already cancelled.  Keeping an armed exit here
            // would let the next close skip the prompt and discard the run.
            _isExitRequested = false;
            _closeConfirmed = false;
            return;
        }

        _closePromptOpen = true;
        try
        {
            var running = ViewModel.IsRunning;
            var dirty = ViewModel.IsDetectionConfigDirty;
            var title = running && dirty
                ? "检测正在运行，阈值尚未保存"
                : running
                    ? "检测正在运行"
                    : "检测阈值尚未保存";
            var content = running && dirty
                ? "关闭窗口会终止当前检测，且未保存的阈值修改会丢失。"
                : running
                    ? "关闭窗口会终止当前检测，且不会生成未完成的报告。"
                    : "检测阈值有未保存的修改，关闭后这些修改会丢失。";
            var dialog = new ContentDialog
            {
                XamlRoot = Shell.XamlRoot,
                Title = title,
                Content = content,
                PrimaryButtonText = running ? "终止并关闭" : "放弃修改并关闭",
                CloseButtonText = running ? "继续检测" : "返回设置",
                DefaultButton = ContentDialogButton.Close,
            };
            DialogTheme.Apply(dialog, Shell);
            if (await dialog.ShowAsync() != ContentDialogResult.Primary)
            {
                // A cancelled close must leave the app in its previous state,
                // including close-to-tray behaviour on the next close and the
                // automatic update plan that the tray exit stopped.
                _isExitRequested = false;
                _closeConfirmed = false;
                ResumeUpdateOperationsAfterCancelledClose();
                ViewModel.ResumeAfterCancelledShellShutdown();
                return;
            }

            // A confirmed termination is an exit, not a hide.  Both flags are
            // armed before the second Closing runs, so it cannot fall back to
            // HideToTray when the close-to-tray preference is on.
            _closeConfirmed = true;
            _isExitRequested = true;
            // Only a confirmed close may tear down the run and save settings.
            PrepareShellShutdown();
            Close();
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            // A second dialog (or a closing XamlRoot) must not crash the app.
            // The close was cancelled, so restore the prompt/exit state.
            _isExitRequested = false;
            _closeConfirmed = false;
            ResumeUpdateOperationsAfterCancelledClose();
            ViewModel.ResumeAfterCancelledShellShutdown();
            StartupDiagnostics.WriteException("Close confirmation failed", ex);
        }
        finally
        {
            _closePromptOpen = false;
        }
    }

    public bool PrepareForStartupHidden()
    {
        if (!_trayIcon.IsAvailable)
        {
            AppWindow.IsShownInSwitchers = true;
            ViewModel.AddRuntimeLog("托盘状态", "系统托盘不可用，启动时保持主窗口可见。");
            return false;
        }

        AppWindow.IsShownInSwitchers = false;
        AppWindow.Move(new PointInt32(-32000, -32000));
        return true;
    }

    public void HideForStartup() => HideToTray(savePlacement: false);

    public void RestoreFromExternalActivation() => ShowFromTray();

    private void DesktopNotifications_Activated(
        object? sender,
        DesktopNotificationActivation e)
    {
        DispatcherQueue.TryEnqueue(() => HandleDesktopNotificationActivation(e));
    }

    private void OnWindowMessageReceived(object? sender, WindowMessageEventArgs e)
    {
        if (e.Message.MessageId == WmGetMinMaxInfo)
        {
            ApplyMinMaxInfo(e.Message.LParam);
            e.Handled = true;
            return;
        }

        if (e.Message.MessageId == WmQueryEndSession)
        {
            MarkSessionEnding();
            e.Result = 1;
            e.Handled = true;
            return;
        }

        if (e.Message.MessageId != WmEndSession)
        {
            return;
        }

        if (e.Message.WParam == 0)
        {
            _isSessionEnding = false;
            _isExitRequested = false;
            return;
        }

        BeginShellShutdown();
        CleanupShellResources(savePlacement: true);
        Environment.Exit(0);
    }

    private void MarkSessionEnding()
    {
        _isSessionEnding = true;
        _isExitRequested = true;
        _isHiddenToTray = false;
    }

    private void BeginShellShutdown()
    {
        MarkSessionEnding();
        CommitPendingEdits();
        PrepareShellShutdown();
    }

    private void PrepareShellShutdown()
    {
        CancelUpdateOperations();
        ViewModel.PrepareForShellShutdown();
    }

    private void CancelUpdateOperations()
    {
        _automaticUpdateCheckCts?.Cancel();
        _updateOperationCts.Cancel();
    }

    private void ResetUpdateOperations()
    {
        if (_isClosed || !_updateOperationCts.IsCancellationRequested)
        {
            return;
        }

        _updateOperationCts.Dispose();
        _updateOperationCts = new CancellationTokenSource();
    }

    private void ResumeUpdateOperationsAfterCancelledClose()
    {
        // ExitFromTray cancels before the confirmation dialog runs.  When the
        // user keeps the app open, the tray exit never happened, so the update
        // plan must not stay cancelled or stopped until the next settings edit.
        if (_isClosed || !_updateOperationCts.IsCancellationRequested)
        {
            return;
        }

        ResetUpdateOperations();
        if (ViewModel.AutomaticUpdateChecksEnabled)
        {
            ViewModel.ReplanAutomaticUpdateChecks();
        }
    }

    private bool CanShowUpdatePrompt()
    {
        if (_isClosed || _isHiddenToTray)
        {
            // Do not touch Shell.XamlRoot after the window has closed.
            return UpdatePromptPolicy.CanShow(
                _isClosed,
                _isHiddenToTray,
                appWindowVisible: false,
                isMinimized: false,
                hasXamlRoot: false);
        }

        return UpdatePromptPolicy.CanShow(
            isClosed: false,
            isHiddenToTray: false,
            AppWindow.IsVisible,
            IsWindowMinimized(),
            Shell.XamlRoot is not null);
    }

    private void HandleDesktopNotificationActivation(DesktopNotificationActivation activation)
    {
        ShowFromTray();
        if (activation.Action == DesktopNotificationActivation.OpenWorkbenchAction)
        {
            Shell.ShowWorkbench();
        }
        else if (ViewModel.ShowCurrentRunCommand.CanExecute(null))
        {
            ViewModel.ShowCurrentRunCommand.Execute(null);
        }

        if (activation.Action == DesktopNotificationActivation.OpenReportAction
            && !string.IsNullOrWhiteSpace(activation.ReportPath)
            && File.Exists(activation.ReportPath))
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = activation.ReportPath,
                    UseShellExecute = true,
                });
            }
            catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
            {
            }
        }

        if (activation.Action == DesktopNotificationActivation.OpenUpdateAction
            && !string.IsNullOrWhiteSpace(activation.ActionUrl))
        {
            TryOpenExternalUri(activation.ActionUrl);
        }
    }

    private static void TryOpenExternalUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri,
                UseShellExecute = true,
            });
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                   or Win32Exception
                                   or ArgumentException
                                   or NotSupportedException)
        {
        }
    }

    private async void ViewModel_DesktopNotificationRequested(
        object? sender,
        DesktopNotificationRequest e)
    {
        var plan = NotificationDeliveryPolicy.Resolve(
            e,
            ViewModel.EnableDesktopNotifications,
            ViewModel.HasEnabledPushChannel);
        if (plan.ShowDesktop)
        {
            var shown = _desktopNotifications.Show(e);
            ViewModel.ReportDesktopNotificationResult(e, shown);
        }

        if (!plan.ForwardToRemote)
        {
            return;
        }

        try
        {
            var result = await _remoteNotifications.SendAsync(
                e,
                ViewModel.GetPushChannelSettingsSnapshot(),
                ViewModel.PushPolicy);
            if (_isClosed)
            {
                return;
            }

            foreach (var channelResult in result.Channels)
            {
                LogPushChannel(channelResult);
            }
        }
        catch (Exception ex)
        {
            if (!_isClosed)
            {
                ViewModel.AddRuntimeLog(
                    "推送提醒",
                    $"推送失败: {DiagnosticsRedactor.Redact(ex.Message)}");
            }
        }
    }

    private void LogPushChannel(PushChannelResult result)
    {
        if (result.Outcome == PushChannelOutcome.Sent)
        {
            ViewModel.AddRuntimeLog(
                "消息推送",
                $"已发送 {result.Name}（{result.Provider}）推送。");
            return;
        }

        if (result.Outcome == PushChannelOutcome.Failed)
        {
            var detail = string.IsNullOrWhiteSpace(result.Error)
                ? "推送失败"
                : result.Error;
            ViewModel.AddRuntimeLog(
                "推送提醒",
                $"{result.Name}（{result.Provider}）推送失败: {detail}");
            return;
        }

        if (result.Outcome == PushChannelOutcome.NotAttempted)
        {
            ViewModel.AddRuntimeLog(
                "消息推送",
                $"{result.Name}（{result.Provider}）因推送策略停止而未尝试。");
            return;
        }

        if (result.Outcome == PushChannelOutcome.Skipped)
        {
            ViewModel.AddRuntimeLog(
                "消息推送",
                $"{result.Name}（{result.Provider}）未启用，已跳过。");
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.ShellStatus))
        {
            UpdateShellStatus();
            UpdateTrayCommands();
        }

        if (e.PropertyName is nameof(MainViewModel.ReportPath)
            or nameof(MainViewModel.SelectedReport)
            or nameof(MainViewModel.IsDetectionConfigDirty)
            or nameof(MainViewModel.IsRunning))
        {
            UpdateTrayCommands();
        }
    }

    private void UpdateShellStatus()
    {
        var status = ViewModel.ShellStatus;
        _taskbarProgress.Update(_windowHandle, status);
        _trayIcon.UpdateStatus(status);
        UpdateWindowIcon(status.IsRunning);
    }

    private void UpdateWindowIcon(bool isRunning)
    {
        if (_windowIconInitialized && _windowShowsRunningIcon == isRunning)
        {
            return;
        }

        var iconPath = isRunning && File.Exists(_runningIconPath)
            ? _runningIconPath
            : _idleIconPath;
        if (File.Exists(iconPath))
        {
            AppWindow.SetIcon(iconPath);
            _windowShowsRunningIcon = isRunning;
            _windowIconInitialized = true;
        }
    }

    private void UpdateTrayCommands() =>
        _trayIcon.UpdateCommands(
            ViewModel.StartCommand.CanExecute(null),
            ViewModel.CancelCommand.CanExecute(null),
            ViewModel.OpenCurrentReportCommand.CanExecute(null),
            ViewModel.OpenCurrentReportFolderCommand.CanExecute(null),
            ViewModel.SelectedReport is not null);

    private static void ExecuteTrayCommand(System.Windows.Input.ICommand command)
    {
        if (command.CanExecute(null))
        {
            command.Execute(null);
        }
    }

    /// <summary>
    /// Commits both editor families at a window/tray boundary: plain
    /// TextBox/PasswordBox text that only reaches its binding on focus loss,
    /// and NumberBox editor text that only reaches <c>Value</c> on commit.
    /// </summary>
    private void CommitPendingEdits()
    {
        Shell.CommitPendingTextEdits();
        Shell.CommitPendingDetectionEdits();
    }

    private bool HideToTray(bool savePlacement = true)
    {
        if (_isHiddenToTray)
        {
            return true;
        }

        if (!_trayIcon.IsAvailable)
        {
            _isHiddenToTray = false;
            _closeConfirmed = false;
            AppWindow.IsShownInSwitchers = true;
            RestoreWindowPlacement();
            AppWindow.Show();
            ShowWindow(_windowHandle, ShowWindowCommand.Restore);
            SetForegroundWindow(_windowHandle);
            ViewModel.AddRuntimeLog("托盘状态", "系统托盘不可用，已保持主窗口可见。");
            return false;
        }

        // A check or download must not keep running against a window that is
        // about to lose its XamlRoot.  The next visible session gets a fresh
        // token and re-arms the automatic check plan.
        CancelUpdateOperations();
        StopAutomaticUpdateChecks();

        if (savePlacement)
        {
            SaveWindowPlacement();
        }

        CommitPendingEdits();
        if (!ViewModel.IsRunning)
        {
            ViewModel.FlushDetectionConfig();
        }

        _isHiddenToTray = true;
        // Hiding is a continuation of the session, never a pending exit.  A
        // stale confirmation flag here used to make the next close skip its
        // prompt and keep the process in a half-shut-down state.
        _isExitRequested = false;
        _closeConfirmed = false;
        ViewModel.ResumeAfterCancelledShellShutdown();
        AppWindow.IsShownInSwitchers = false;
        AppWindow.Hide();
        ShowWindow(_windowHandle, ShowWindowCommand.Hide);
        ViewModel.SetPoetryPanelVisibility(false);
        _shellResources.ReleaseAfterHideToTray();

        return true;
    }

    private void ShowFromTray()
    {
        // Notification clicks, second-instance activation and tray double
        // clicks all land here while the workbench may already be visible.
        // Only a genuinely hidden/minimized window may receive the pending
        // poem; otherwise the visible strip must not change.
        var wasHidden = PoetryPanelRestorePolicy.IsWindowHidden(
            _isHiddenToTray,
            AppWindow.IsVisible,
            IsWindowMinimized());
        _isHiddenToTray = false;
        // Showing the window invalidates any earlier confirmed-close state;
        // the next close must ask again if the session is still busy.
        _closeConfirmed = false;
        ResetUpdateOperations();
        if (ViewModel.AutomaticUpdateChecksEnabled)
        {
            // The hide path canceled the in-flight attempt and its timer.
            // Re-arm the plan now that a prompt can be displayed again.
            ViewModel.ReplanAutomaticUpdateChecks();
        }

        AppWindow.IsShownInSwitchers = true;
        RestoreWindowPlacement();

        if (wasHidden)
        {
            ViewModel.ApplyPendingPoetryStatusWhileHidden(isHidden: true);
        }

        AppWindow.Show();
        ShowWindow(_windowHandle, ShowWindowCommand.Show);
        ShowWindow(_windowHandle, ShowWindowCommand.Restore);
        SetForegroundWindow(_windowHandle);
        UpdatePoetryPanelVisibility();
    }

    private void ExitFromTray()
    {
        // A hidden window cannot lay out the confirmation ContentDialog, and
        // the dialog must be visible and interactive before it can block the
        // exit.  Show the workbench first, then arm the exit.
        if (_isHiddenToTray)
        {
            ShowFromTray();
        }

        // Closing prompts when a run is active or thresholds are unsaved, so
        // those states must not be torn down here before the user confirms.
        // The shutdown path that follows a confirmed close prepares the shell.
        CancelUpdateOperations();
        StopAutomaticUpdateChecks();
        CommitPendingEdits();
        _isExitRequested = true;
        if (_closeConfirmed)
        {
            PrepareShellShutdown();
        }

        Close();
    }

    private void CleanupShellResources(bool savePlacement)
    {
        if (_shellResourcesCleanedUp)
        {
            return;
        }

        _shellResourcesCleanedUp = true;
        PrepareShellShutdown();
        StopAutomaticUpdateChecks();
        ViewModel.UpdateCheckScheduleRequested -= HandleUpdateCheckScheduleRequested;
        ViewModel.ConfirmUpdateDownloadAsync = null;
        ViewModel.UpdateCancellationTokenProvider = null;
        ViewModel.IsUpdatePromptAvailable = null;
        _updateOperationCts.Dispose();
        Dispose();
        AppWindow.Changed -= AppWindow_Changed;
        Activated -= MainWindow_Activated;
        Activated -= MainWindow_AppearanceActivated;
        Activated -= MainWindow_PoetryActivationChanged;

        if (savePlacement)
        {
            SaveWindowPlacement();
        }

        _taskbarProgress.Update(_windowHandle, TaskbarProgressKind.None, 0);
        _desktopNotifications.Activated -= DesktopNotifications_Activated;
        _desktopNotifications.Unregister();
        _windowMessageMonitor.WindowMessageReceived -= OnWindowMessageReceived;
        _windowMessageMonitor.Dispose();
        _trayIcon.Dispose();
        Shell.DisposeMotionSettings();
    }

    private void InitializeAutomaticUpdateChecks()
    {
        if (ViewModel.AutomaticUpdateChecksEnabled)
        {
            ScheduleAutomaticUpdateCheck(UpdateCheckSchedulePolicy.StartupDelay);
        }
    }

    private void HandleUpdateCheckScheduleRequested(TimeSpan? delay)
    {
        if (_isClosed)
        {
            return;
        }

        if (delay is { } next)
        {
            ScheduleAutomaticUpdateCheck(next);
        }
        else
        {
            StopAutomaticUpdateChecks();
        }
    }

    private void ScheduleAutomaticUpdateCheck(TimeSpan delay)
    {
        // Every schedule gets a generation.  An awaiting tick captures the
        // generation it started with, so a manual check, a settings change or
        // a hide that replans the timer cannot be overwritten by its result.
        _automaticUpdateCheckGeneration++;
        var timer = EnsureAutomaticUpdateCheckTimer();
        timer.Stop();
        timer.Interval = delay > TimeSpan.Zero
            ? delay
            : TimeSpan.FromSeconds(1);
        timer.Start();
    }

    private DispatcherQueueTimer EnsureAutomaticUpdateCheckTimer()
    {
        if (_automaticUpdateCheckTimer is not null)
        {
            return _automaticUpdateCheckTimer;
        }

        _automaticUpdateCheckTimer = DispatcherQueue.CreateTimer();
        _automaticUpdateCheckTimer.IsRepeating = false;
        _automaticUpdateCheckTimer.Tick += AutomaticUpdateCheckTimer_Tick;
        return _automaticUpdateCheckTimer;
    }

    private async void AutomaticUpdateCheckTimer_Tick(
        DispatcherQueueTimer sender,
        object args)
    {
        sender.Stop();
        var generation = _automaticUpdateCheckGeneration;
        if (_isClosed || !ViewModel.AutomaticUpdateChecksEnabled || _isHiddenToTray)
        {
            return;
        }

        // Cancel a still-running attempt before replacing the token source; a
        // previous check must not keep the timer alive after a newer schedule.
        _automaticUpdateCheckCts?.Cancel();
        _automaticUpdateCheckCts?.Dispose();
        var cts = new CancellationTokenSource();
        _automaticUpdateCheckCts = cts;
        UpdateCheckAttemptOutcome outcome;
        try
        {
            outcome = await ViewModel.RunAutomaticUpdateCheckAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            outcome = UpdateCheckAttemptOutcome.Canceled;
        }
        catch (Exception ex)
        {
            StartupDiagnostics.WriteException("Automatic update check failed", ex);
            outcome = UpdateCheckAttemptOutcome.Failure;
        }

        if (_isClosed
            || generation != _automaticUpdateCheckGeneration
            || !ViewModel.AutomaticUpdateChecksEnabled
            || _isHiddenToTray)
        {
            return;
        }

        var next = UpdateCheckSchedulePolicy.ResolveAfterAutomaticAttempt(
            outcome,
            ViewModel.SelectedUpdateCheckIntervalIndex);
        if (next != Timeout.InfiniteTimeSpan)
        {
            ScheduleAutomaticUpdateCheck(next);
        }
    }

    private void StopAutomaticUpdateChecks()
    {
        _automaticUpdateCheckGeneration++;
        _automaticUpdateCheckTimer?.Stop();
        _automaticUpdateCheckCts?.Cancel();
        _automaticUpdateCheckCts?.Dispose();
        _automaticUpdateCheckCts = null;
    }

    private async Task<bool> ShowUpdateConfirmationAsync(UpdateCheckResult result)
    {
        if (!CanShowUpdatePrompt())
        {
            return false;
        }

        var currentVersion = AppInfoService.FormatProductVersion(
            new AppInfoService().GetInfo(typeof(MainViewModel).Assembly).Version);
        var content = new ScrollViewer
        {
            MaxHeight = 240,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Content = new TextBlock
            {
                Text = UpdatePresentation.BuildPromptContent(result, currentVersion),
                TextWrapping = TextWrapping.Wrap,
                IsTextSelectionEnabled = true,
            },
        };
        var dialog = new ContentDialog
        {
            XamlRoot = Shell.XamlRoot,
            Title = $"发现新版本 {result.LatestVersion}",
            Content = content,
            PrimaryButtonText = "更新",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        DialogTheme.Apply(dialog, Shell);
        try
        {
            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            StartupDiagnostics.WriteException("Update confirmation failed", ex);
            return false;
        }
    }

    private void RestoreWindowPlacement()
    {
        var primaryRect = DisplayArea
            .GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary)
            .WorkArea;
        var startupScale = GetWindowScale();
        var stored = new WindowPlacementPolicy.StoredPlacement(
            ViewModel.WindowPlacementVersion,
            ViewModel.WindowLeft,
            ViewModel.WindowTop,
            ViewModel.WindowWidth,
            ViewModel.WindowHeight,
            ViewModel.IsWindowMaximized,
            ViewModel.WindowPlacementDpi);

        // Version 2 keeps the DIP size and converts it with the DPI of the
        // display under the saved physical point.  The first pass estimates
        // that DPI (monitor, then the DPI recorded by the last save); moving
        // the window reports the real DPI through WM_DPICHANGED, so a stale
        // estimate is corrected once before the window is shown.
        var restore = ResolveRestoreBounds(stored, primaryRect, startupScale, startupScale);
        AppWindow.MoveAndResize(new RectInt32(
            restore.Bounds.Left,
            restore.Bounds.Top,
            restore.Bounds.Width,
            restore.Bounds.Height));
        var actualScale = GetWindowScale();
        if (Math.Abs(actualScale - restore.Scale) > 0.001)
        {
            restore = ResolveRestoreBounds(stored, primaryRect, startupScale, actualScale);
            AppWindow.MoveAndResize(new RectInt32(
                restore.Bounds.Left,
                restore.Bounds.Top,
                restore.Bounds.Width,
                restore.Bounds.Height));
        }

        if (ViewModel.IsWindowMaximized
            && AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.Maximize();
        }

        // v0 stored physical pixels and v1 stored DIPs.  Rewrite both once,
        // immediately, so the next launch never depends on the startup DPI or
        // on whether the user happens to move the window before closing.
        if (stored.Version < WindowPlacementPolicy.CurrentVersion)
        {
            SaveWindowPlacement(
                new RectInt32(
                    restore.Bounds.Left,
                    restore.Bounds.Top,
                    restore.Bounds.Width,
                    restore.Bounds.Height),
                ViewModel.IsWindowMaximized,
                restore.Scale);
        }
    }

    private RestoredWindowBounds ResolveRestoreBounds(
        WindowPlacementPolicy.StoredPlacement stored,
        RectInt32 primaryWorkArea,
        double legacyScale,
        double preferredScale)
    {
        var preferred = WindowPlacementPolicy.Resolve(stored, preferredScale, legacyScale);
        var targetRect = preferred.Center
            ? primaryWorkArea
            : FindTargetDisplayArea(preferred, primaryWorkArea);
        var targetScale = GetScaleForWorkArea(targetRect, stored, preferredScale);
        if (Math.Abs(targetScale - preferredScale) <= 0.001)
        {
            targetScale = preferredScale;
        }
        else
        {
            // The display under the saved point may use another scale than the
            // saved or startup one; re-resolve the size with the target DPI.
            var targetPlacement = WindowPlacementPolicy.Resolve(stored, targetScale, legacyScale);
            targetRect = targetPlacement.Center
                ? primaryWorkArea
                : FindTargetDisplayArea(targetPlacement, primaryWorkArea);
            targetScale = GetScaleForWorkArea(targetRect, stored, targetScale);
        }

        var restored = WindowPlacementPolicy.Resolve(stored, targetScale, legacyScale);
        var minSize = GetMinWindowSizePixels(targetRect, targetScale);
        var bounds = WindowPlacementPolicy.FitToWorkArea(
            restored,
            ToWorkArea(targetRect),
            ToWorkArea(primaryWorkArea),
            minSize.Width,
            minSize.Height);
        return new RestoredWindowBounds(bounds, targetScale);
    }

    private double GetScaleForWorkArea(
        RectInt32 workArea,
        WindowPlacementPolicy.StoredPlacement stored,
        double fallbackScale)
    {
        // GetDpiForMonitor is only an estimate in a per-monitor aware process;
        // the restore corrects a stale value after the window has moved.  Fall
        // back to the DPI recorded by the last save, then to the startup DPI.
        var center = new PointInt32(
            workArea.X + workArea.Width / 2,
            workArea.Y + workArea.Height / 2);
        var monitor = MonitorFromPoint(
            new POINT { X = center.X, Y = center.Y },
            MonitorDefaultToNearest);
        if (monitor != 0
            && GetDpiForMonitor(monitor, MonitorDpiType.Effective, out var dpiX, out _) == 0
            && dpiX >= WindowPlacementPolicy.MinimumRecordedDpi)
        {
            return dpiX / 96.0;
        }

        return WindowPlacementPolicy.SavedScale(stored, fallbackScale);
    }

    private static RectInt32 FindTargetDisplayArea(
        WindowPlacementPolicy.RestoredPlacement placement,
        RectInt32 primaryWorkArea)
    {
        // The version 2 position is physical.  Look for the display under the
        // rectangle center first, then under its top-left corner, and only
        // fall back to the primary display when neither point exists.
        var center = new PointInt32(
            placement.Left + placement.Width / 2,
            placement.Top + placement.Height / 2);
        var display = DisplayArea.GetFromPoint(center, DisplayAreaFallback.None)
            ?? DisplayArea.GetFromPoint(
                new PointInt32(placement.Left, placement.Top),
                DisplayAreaFallback.None);
        return display?.WorkArea ?? primaryWorkArea;
    }

    private static WindowPlacementPolicy.WorkArea ToWorkArea(RectInt32 workArea) =>
        new(workArea.X, workArea.Y, workArea.Width, workArea.Height);

    private readonly record struct RestoredWindowBounds(
        WindowPlacementPolicy.PixelRect Bounds,
        double Scale);

    private void SaveWindowPlacement()
    {
        if (_isHiddenToTray
            || AppWindow.Position.X <= -30000
            || AppWindow.Position.Y <= -30000)
        {
            return;
        }

        var isMaximized = AppWindow.Presenter is OverlappedPresenter
        {
            State: OverlappedPresenterState.Maximized,
        };
        SaveWindowPlacement(
            new RectInt32(
                AppWindow.Position.X,
                AppWindow.Position.Y,
                AppWindow.Size.Width,
                AppWindow.Size.Height),
            isMaximized,
            GetWindowScale());
    }

    private void SaveWindowPlacement(RectInt32 bounds, bool isMaximized, double scale) =>
        ViewModel.SaveWindowPlacement(
            bounds.X,
            bounds.Y,
            WindowPlacementPolicy.ToDip(bounds.Width, scale),
            WindowPlacementPolicy.ToDip(bounds.Height, scale),
            isMaximized,
            WindowPlacementPolicy.CurrentVersion,
            Math.Max(
                WindowPlacementPolicy.MinimumRecordedDpi,
                (int)Math.Round(scale * 96, MidpointRounding.AwayFromZero)));

    /// <summary>
    /// Keeps the material in sync while the app is running.  Each event is
    /// probed first because the app still supports Windows 10 1809, where the
    /// newer appearance events may be absent; a missing event must not stop the
    /// remaining subscriptions.
    /// </summary>
    private void SubscribeSystemAppearanceChanges()
    {
        try
        {
            if (ApiInformation.IsTypePresent(AccessibilitySettingsTypeName)
                && ApiInformation.IsEventPresent(
                    AccessibilitySettingsTypeName,
                    HighContrastChangedEventName))
            {
                _accessibilitySettings.HighContrastChanged += AccessibilitySettings_HighContrastChanged;
                _highContrastEventSubscribed = true;
            }

            if (ApiInformation.IsTypePresent(UISettingsTypeName)
                && ApiInformation.IsEventPresent(
                    UISettingsTypeName,
                    AdvancedEffectsEnabledChangedEventName))
            {
                _uiSettings.AdvancedEffectsEnabledChanged += UiSettings_AdvancedEffectsEnabledChanged;
                _advancedEffectsEventSubscribed = true;
            }

            if (ApiInformation.IsTypePresent(PowerManagerTypeName)
                && ApiInformation.IsEventPresent(
                    PowerManagerTypeName,
                    EnergySaverStatusChangedEventName))
            {
                PowerManager.EnergySaverStatusChanged += PowerManager_EnergySaverStatusChanged;
                _energySaverEventSubscribed = true;
            }
        }
        catch (Exception ex)
        {
            // Appearance is decorative; a partial subscription must never take
            // the shell down at startup.
            StartupDiagnostics.WriteException("Appearance settings subscription failed", ex);
        }
    }

    private void UnsubscribeSystemAppearanceChanges()
    {
        try
        {
            if (_highContrastEventSubscribed)
            {
                _accessibilitySettings.HighContrastChanged -= AccessibilitySettings_HighContrastChanged;
                _highContrastEventSubscribed = false;
            }

            if (_advancedEffectsEventSubscribed)
            {
                _uiSettings.AdvancedEffectsEnabledChanged -= UiSettings_AdvancedEffectsEnabledChanged;
                _advancedEffectsEventSubscribed = false;
            }

            if (_energySaverEventSubscribed)
            {
                PowerManager.EnergySaverStatusChanged -= PowerManager_EnergySaverStatusChanged;
                _energySaverEventSubscribed = false;
            }
        }
        catch (Exception ex)
        {
            StartupDiagnostics.WriteException("Appearance settings unsubscription failed", ex);
        }
    }

    private void Shell_Unloaded(object sender, RoutedEventArgs e) =>
        Dispose();

    public void Dispose()
    {
        UnsubscribeSystemAppearanceChanges();
        Shell.Unloaded -= Shell_Unloaded;
    }

    private void AccessibilitySettings_HighContrastChanged(
        AccessibilitySettings sender,
        object args) =>
        QueueAppearanceRefresh();

    private void UiSettings_AdvancedEffectsEnabledChanged(
        UISettings sender,
        object args) =>
        QueueAppearanceRefresh();

    private void PowerManager_EnergySaverStatusChanged(object? sender, object args) =>
        QueueAppearanceRefresh();

    private void QueueAppearanceRefresh()
    {
        if (_isClosed)
        {
            return;
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            if (!_isClosed)
            {
                ApplyAppearance();
            }
        });
    }

    private void ApplyAppearance()
    {
        var requestedTheme = ViewModel.ThemeMode switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };

        // The theme has to sit on the window content, not only on the shell's
        // inner grid: the system backdrop and popups (dialogs, flyouts) resolve
        // their theme from the XamlRoot content, so an inner override left Mica
        // and dialogs on the OS light theme while the page used dark brushes.
        Shell.RequestedTheme = requestedTheme;
        if (AppWindowTitleBar.IsCustomizationSupported())
        {
            AppWindow.TitleBar.PreferredTheme = requestedTheme switch
            {
                ElementTheme.Light => TitleBarTheme.Light,
                ElementTheme.Dark => TitleBarTheme.Dark,
                _ => TitleBarTheme.UseDefaultAppMode,
            };
        }

        var (backdrop, backdropActive) = CreateBackdrop(ViewModel.BackdropMode);
        SystemBackdrop = backdrop;
        Shell.SetBackdropSurfaceActive(backdropActive);
        ApplyCaptionButtonTheme(ResolveEffectiveTheme(requestedTheme));
    }

    private (SystemBackdrop? Backdrop, bool IsActive) CreateBackdrop(string mode)
    {
        if (mode == BackdropSupportPolicy.None || IsBackdropSuppressedBySystem())
        {
            return (null, false);
        }

        if (mode == BackdropSupportPolicy.Acrylic)
        {
            return DesktopAcrylicController.IsSupported()
                ? (new DesktopAcrylicBackdrop(), true)
                : (null, false);
        }

        if (!MicaController.IsSupported())
        {
            return (null, false);
        }

        var mica = new MicaBackdrop();
        if (mode == BackdropSupportPolicy.MicaAlt)
        {
            mica.Kind = MicaKind.BaseAlt;
        }

        return (mica, true);
    }

    /// <summary>
    /// Windows owns these fallbacks: high contrast, the "transparency effects"
    /// switch and battery saver all make a material read as an opaque or
    /// unreadable surface.  Returning solid here keeps the page text legible.
    /// </summary>
    private bool IsBackdropSuppressedBySystem() =>
        AppearanceFallbackPolicy.ShouldSuppressBackdrop(
            _accessibilitySettings.HighContrast,
            _uiSettings.AdvancedEffectsEnabled,
            PowerManager.EnergySaverStatus == EnergySaverStatus.On);

    private ElementTheme ResolveEffectiveTheme(ElementTheme requestedTheme)
    {
        if (requestedTheme is ElementTheme.Light or ElementTheme.Dark)
        {
            return requestedTheme;
        }

        var background = _uiSettings.GetColorValue(UIColorType.Background);
        return (background.R + background.G + background.B) < 384
            ? ElementTheme.Dark
            : ElementTheme.Light;
    }

    private void ApplyCaptionButtonTheme(ElementTheme effectiveTheme)
    {
        if (!AppWindowTitleBar.IsCustomizationSupported())
        {
            // Windows versions without title bar customization keep the system
            // chrome; calling the color setters there can crash the app.
            return;
        }

        var titleBar = AppWindow.TitleBar;
        if (_accessibilitySettings.HighContrast)
        {
            // High contrast owns the window chrome colors; null means "use the
            // system high contrast value" for every caption button state.
            titleBar.ButtonBackgroundColor = null;
            titleBar.ButtonInactiveBackgroundColor = null;
            titleBar.ButtonForegroundColor = null;
            titleBar.ButtonInactiveForegroundColor = null;
            titleBar.ButtonHoverBackgroundColor = null;
            titleBar.ButtonHoverForegroundColor = null;
            titleBar.ButtonPressedBackgroundColor = null;
            titleBar.ButtonPressedForegroundColor = null;
            return;
        }

        var dark = effectiveTheme == ElementTheme.Dark;
        var foreground = dark ? Colors.White : Color.FromArgb(255, 26, 26, 26);
        var inactiveForeground = dark
            ? Color.FromArgb(255, 176, 176, 176)
            : Color.FromArgb(255, 95, 95, 95);
        var hoverBackground = dark
            ? Color.FromArgb(255, 51, 51, 51)
            : Color.FromArgb(255, 232, 232, 232);
        var pressedBackground = dark
            ? Color.FromArgb(255, 68, 68, 68)
            : Color.FromArgb(255, 218, 218, 218);

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonInactiveForegroundColor = inactiveForeground;
        titleBar.ButtonHoverBackgroundColor = hoverBackground;
        titleBar.ButtonHoverForegroundColor = foreground;
        titleBar.ButtonPressedBackgroundColor = pressedBackground;
        titleBar.ButtonPressedForegroundColor = foreground;
    }

    private void ApplyMinMaxInfo(nint lParam)
    {
        var minMaxInfo = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var minSize = GetMinWindowSizePixels(workArea, GetWindowScale());
        minMaxInfo.ptMinTrackSize.X = minSize.Width;
        minMaxInfo.ptMinTrackSize.Y = minSize.Height;
        Marshal.StructureToPtr(minMaxInfo, lParam, false);
    }

    private void ApplyWindowSizeConstraints()
    {
        if (AppWindow.Presenter is not OverlappedPresenter presenter)
        {
            return;
        }

        var workArea = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var minSize = GetMinWindowSizePixels(workArea, GetWindowScale());
        presenter.PreferredMinimumWidth = minSize.Width;
        presenter.PreferredMinimumHeight = minSize.Height;
    }

    private SizeInt32 GetMinWindowSizePixels(RectInt32 workArea, double scale)
    {
        var width = DipToPixels(MainViewModel.MinWindowWidthDip, scale);
        var height = DipToPixels(MainViewModel.MinWindowHeightDip, scale);
        return new SizeInt32(
            Math.Min(width, Math.Max(800, workArea.Width)),
            Math.Min(height, Math.Max(520, workArea.Height)));
    }

    private int DipToPixels(double value, double scale) =>
        Math.Max(1, (int)Math.Ceiling(value * scale));

    private double GetWindowScale()
    {
        var dpi = GetDpiForWindow(_windowHandle);
        return dpi > 0 ? dpi / 96.0 : 1.0;
    }

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(nint hwnd, ShowWindowCommand command);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromPoint(POINT point, uint flags);

    [DllImport("Shcore.dll")]
    private static extern int GetDpiForMonitor(
        nint monitor,
        MonitorDpiType dpiType,
        out uint dpiX,
        out uint dpiY);

    private const uint MonitorDefaultToNearest = 2;

    private enum ShowWindowCommand
    {
        Hide = 0,
        Show = 5,
        Restore = 9,
    }

    private enum MonitorDpiType
    {
        Effective = 0,
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }
}
