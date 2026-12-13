using System.ComponentModel;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private static readonly TimeSpan InformationalFeedbackDuration = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan WarningFeedbackDuration = TimeSpan.FromSeconds(12);
    private const double FeedbackOverlayWideMaxWidth = 560;
    private const double FeedbackOverlayCompactMaxWidth = 360;
    private const double FeedbackOverlayWideMargin = 24;
    private const double FeedbackOverlayCompactMargin = 12;
    private const double FeedbackOverlayTop = 8;

    private DispatcherQueueTimer? _settingsFeedbackTimer;
    private MainViewModel? _settingsFeedbackViewModel;
    private bool _settingsFeedbackPointerOver;
    private bool _settingsFeedbackHasFocus;

    /// <summary>
    /// Wires the auto-dismiss timer and the view-model subscription.  Called
    /// once from the constructor after <c>InitializeComponent</c>; the timer is
    /// created from the page's dispatcher so it ticks on the UI thread.
    /// </summary>
    private void InitializeSettingsFeedback()
    {
        _settingsFeedbackTimer = DispatcherQueue.CreateTimer();
        _settingsFeedbackTimer.IsRepeating = false;
        _settingsFeedbackTimer.Tick += SettingsFeedbackTimer_Tick;
        SettingsRoot.DataContextChanged += SettingsFeedback_DataContextChanged;
        Loaded += SettingsFeedback_Loaded;
        Unloaded += SettingsFeedback_Unloaded;
    }

    /// <summary>
    /// Re-entering Settings is not a reason to replay an old message.  The
    /// shell keeps this page alive, so an earlier action result could otherwise
    /// survive on the workbench and reappear when the page is shown again.
    /// </summary>
    private void DismissSettingsFeedback()
    {
        StopSettingsFeedbackTimer();
        _settingsFeedbackPointerOver = false;
        _settingsFeedbackHasFocus = false;
        if (_settingsFeedbackViewModel is { } viewModel)
        {
            viewModel.IsSettingsFeedbackOpen = false;
        }
        else if (ViewModel is { } pageViewModel)
        {
            pageViewModel.IsSettingsFeedbackOpen = false;
        }
    }

    private void SettingsFeedback_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args) =>
        AttachSettingsFeedbackViewModel(args.NewValue as MainViewModel);

    private void SettingsFeedback_Loaded(object sender, RoutedEventArgs e) =>
        AttachSettingsFeedbackViewModel(DataContext as MainViewModel);

    private void SettingsFeedback_Unloaded(object sender, RoutedEventArgs e)
    {
        StopSettingsFeedbackTimer();
        AttachSettingsFeedbackViewModel(null);
    }

    private void AttachSettingsFeedbackViewModel(MainViewModel? viewModel)
    {
        if (ReferenceEquals(_settingsFeedbackViewModel, viewModel))
        {
            return;
        }

        if (_settingsFeedbackViewModel is not null)
        {
            _settingsFeedbackViewModel.PropertyChanged -= SettingsFeedbackViewModel_PropertyChanged;
        }

        _settingsFeedbackViewModel = viewModel;
        if (_settingsFeedbackViewModel is not null)
        {
            _settingsFeedbackViewModel.PropertyChanged += SettingsFeedbackViewModel_PropertyChanged;
            UpdateFeedbackVisibility();
            if (_settingsFeedbackViewModel.IsSettingsFeedbackOpen)
            {
                StartSettingsFeedbackTimer();
            }
        }
        else
        {
            UpdateFeedbackVisibility();
        }
    }

    private void UpdateFeedbackVisibility()
    {
        // The InfoBar is already collapsed by IsOpen, but collapsing the whole
        // control also keeps the overlay's automation peer out of the tree.
        SettingsFeedbackBar.Visibility = _settingsFeedbackViewModel?.IsSettingsFeedbackOpen == true
            ? Visibility.Visible
            : Visibility.Collapsed;
        UpdateFeedbackOverlayPlacement();
    }

    /// <summary>
    /// Keeps the overlay below the header and right-aligned over the content
    /// column.  The Canvas never measures its children into the page, so
    /// opening a message cannot change the header, navigation rail or scroll
    /// content layout.  Width is capped and reflowed before the window minimum
    /// so the bar always wraps inside the page.
    /// </summary>
    private void UpdateFeedbackOverlayPlacement()
    {
        if (SettingsFeedbackLayer is null || SettingsFeedbackBar is null)
        {
            return;
        }

        var compact = _compactHeight == true;
        var margin = compact ? FeedbackOverlayCompactMargin : FeedbackOverlayWideMargin;
        var availableWidth = SettingsPageBody.ActualWidth;
        if (availableWidth <= 0)
        {
            availableWidth = SettingsRoot.ActualWidth;
        }

        var maxWidth = compact ? FeedbackOverlayCompactMaxWidth : FeedbackOverlayWideMaxWidth;
        var width = availableWidth > margin * 2
            ? Math.Min(maxWidth, availableWidth - margin * 2)
            : maxWidth;
        SettingsFeedbackBar.Width = width;
        SettingsFeedbackBar.MaxWidth = maxWidth;
        Canvas.SetLeft(
            SettingsFeedbackBar,
            Math.Max(margin, availableWidth - margin - width));
        Canvas.SetTop(SettingsFeedbackBar, compact ? 4 : FeedbackOverlayTop);
    }

    private void SettingsPageBody_SizeChanged(object sender, SizeChangedEventArgs e) =>
        UpdateFeedbackOverlayPlacement();

    private void SettingsFeedbackViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (string.Equals(e.PropertyName, nameof(MainViewModel.IsSettingsFeedbackOpen), StringComparison.Ordinal))
        {
            UpdateFeedbackVisibility();
            if (_settingsFeedbackViewModel?.IsSettingsFeedbackOpen == true)
            {
                StartSettingsFeedbackTimer();
            }
            else
            {
                StopSettingsFeedbackTimer();
            }

            return;
        }

        if (string.Equals(e.PropertyName, nameof(MainViewModel.SettingsFeedbackVersion), StringComparison.Ordinal)
            && _settingsFeedbackViewModel?.IsSettingsFeedbackOpen == true)
        {
            UpdateFeedbackVisibility();
            StartSettingsFeedbackTimer();
        }
    }

    private void StartSettingsFeedbackTimer()
    {
        if (_settingsFeedbackTimer is null
            || _settingsFeedbackViewModel?.IsSettingsFeedbackOpen != true
            || _settingsFeedbackPointerOver
            || _settingsFeedbackHasFocus
            || !IsLoaded)
        {
            return;
        }

        _settingsFeedbackTimer.Stop();
        _settingsFeedbackTimer.Interval = _settingsFeedbackViewModel.SettingsFeedbackSeverity
            is InfoBarSeverity.Warning or InfoBarSeverity.Error
                ? WarningFeedbackDuration
                : InformationalFeedbackDuration;
        _settingsFeedbackTimer.Start();
    }

    private void StopSettingsFeedbackTimer() => _settingsFeedbackTimer?.Stop();

    private void SettingsFeedbackTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        if (_settingsFeedbackViewModel is { } viewModel)
        {
            viewModel.IsSettingsFeedbackOpen = false;
        }
    }

    private void SettingsFeedbackBar_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _settingsFeedbackPointerOver = true;
        StopSettingsFeedbackTimer();
    }

    private void SettingsFeedbackBar_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        _settingsFeedbackPointerOver = false;
        ResumeAfterInteraction();
    }

    private void SettingsFeedbackBar_GotFocus(object sender, RoutedEventArgs e)
    {
        _settingsFeedbackHasFocus = true;
        StopSettingsFeedbackTimer();
    }

    private void SettingsFeedbackBar_LostFocus(object sender, RoutedEventArgs e)
    {
        _settingsFeedbackHasFocus = false;
        // LostFocus bubbles while focus moves between the close button and the
        // bar itself.  Let the new focus target settle, then resume only when
        // neither the pointer nor keyboard focus still holds the message.
        DispatcherQueue.TryEnqueue(ResumeAfterInteraction);
    }

    private void ResumeAfterInteraction()
    {
        if (_settingsFeedbackPointerOver || _settingsFeedbackHasFocus)
        {
            return;
        }

        StartSettingsFeedbackTimer();
    }

    /// <summary>
    /// Called by <see cref="DisposeMotionSettings"/> when the shell is torn
    /// down.  The timer and the view-model event are page-lifetime resources.
    /// </summary>
    private void DisposeSettingsFeedback()
    {
        StopSettingsFeedbackTimer();
        if (_settingsFeedbackTimer is not null)
        {
            _settingsFeedbackTimer.Tick -= SettingsFeedbackTimer_Tick;
            _settingsFeedbackTimer = null;
        }

        AttachSettingsFeedbackViewModel(null);
        SettingsRoot.DataContextChanged -= SettingsFeedback_DataContextChanged;
        Loaded -= SettingsFeedback_Loaded;
        Unloaded -= SettingsFeedback_Unloaded;
    }
}
