using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private readonly DetectionSettingsAutoSavePolicy _detectionAutoSavePolicy = new();
    private DispatcherQueueTimer? _detectionAutoSaveTimer;
    private bool _detectionSaveInFlight;
    private bool _detectionSaveRequested;

    /// <summary>
    /// Creates the one-shot debounce timer.  The view model is constructed on
    /// the UI thread; a missing dispatcher (tests or a non-UI host) simply
    /// leaves the timer unavailable while explicit flush calls keep working.
    /// </summary>
    private void InitializeDetectionAutoSave()
    {
        var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        if (dispatcherQueue is null)
        {
            return;
        }

        _detectionAutoSaveTimer = dispatcherQueue.CreateTimer();
        _detectionAutoSaveTimer.Interval = TimeSpan.FromMilliseconds(
            DetectionSettingsAutoSavePolicy.DebounceMilliseconds);
        _detectionAutoSaveTimer.IsRepeating = false;
        _detectionAutoSaveTimer.Tick += DetectionAutoSaveTimer_Tick;
    }

    /// <summary>
    /// Called by every detector editor after its value reached the view model.
    /// A clean value cancels a pending debounce; a changed value arms the
    /// shorter of the debounce and the remaining two-second maximum wait.
    /// </summary>
    public void NotifyDetectionSettingEdited()
    {
        if (_applyingDetectionConfig || _isShellShutdownRequested)
        {
            return;
        }

        RefreshDetectionConfigDirty();
        if (!IsDetectionConfigDirty)
        {
            CancelDetectionAutoSave();
            return;
        }

        ScheduleDetectionAutoSave();
    }

    /// <summary>
    /// Persists the current detector values immediately.  Used by the debounce
    /// timer and by every boundary the user can cross before the timer fires
    /// (focus loss, Enter, start, close, tray, export and category switch).
    /// A validation or cross-field failure never writes the file and leaves
    /// the dirty state intact for correction.
    /// </summary>
    public bool FlushDetectionConfig()
    {
        _detectionAutoSaveTimer?.Stop();
        if (!IsDetectionConfigDirty)
        {
            _detectionAutoSavePolicy.Reset();
            return true;
        }

        if (IsRunning)
        {
            return false;
        }

        if (_detectionSaveInFlight)
        {
            _detectionSaveRequested = true;
            return false;
        }

        _detectionSaveInFlight = true;
        var generation = _detectionAutoSavePolicy.BeginSave();
        try
        {
            string resolvedPath;
            try
            {
                resolvedPath = Path.GetFullPath(DetectionConfigService.ResolveConfigPath(ConfigPath));
            }
            catch (Exception ex) when (ex is ArgumentException
                                       or NotSupportedException
                                       or PathTooLongException)
            {
                ShowSettingsFeedback(
                    "检测设置保存失败：检测设置路径无效。",
                    InfoBarSeverity.Warning);
                AddLog("设置警告", "检测设置自动保存失败：检测设置路径无效。");
                _detectionAutoSavePolicy.Reset();
                return false;
            }

            if (string.IsNullOrWhiteSpace(_activeDetectionConfigPath)
                || !string.Equals(resolvedPath, _activeDetectionConfigPath, StringComparison.OrdinalIgnoreCase))
            {
                ShowSettingsFeedback(
                    "检测设置保存失败：当前检测设置尚未安全导入，请重新导入检测设置。",
                    InfoBarSeverity.Warning);
                AddLog("设置警告", "检测设置自动保存失败：活动设置文件不可用。");
                _detectionAutoSavePolicy.Reset();
                return false;
            }

            var snapshot = CaptureDetectionConfig();
            try
            {
                _detectionConfig.Save(_activeDetectionConfigPath, snapshot);
            }
            catch (Exception ex) when (ex is IOException
                                       or UnauthorizedAccessException
                                       or ArgumentException
                                       or NotSupportedException
                                       or InvalidOperationException
                                       or System.Security.SecurityException)
            {
                var detail = FormatDetectionSaveFailure(ex);
                ShowSettingsFeedback($"检测设置保存失败：{detail}", InfoBarSeverity.Warning);
                AddLog("设置警告", $"检测设置自动保存失败：{detail}");
                _detectionAutoSavePolicy.Reset();
                return false;
            }

            AcceptDetectionConfigAsSaved(snapshot);
            ClearDetectionSaveFailureFeedback();
            var representsLatestEdit = _detectionAutoSavePolicy.CompleteSave(generation);
            NotifyDetectionConfigSessionChanged();
            if (!representsLatestEdit)
            {
                // A newer edit arrived while the file was being written.  The
                // accepted baseline is the snapshot, so the extra edit is still
                // dirty and gets its own debounce.
                ScheduleDetectionAutoSave();
            }

            return !IsDetectionConfigDirty;
        }
        finally
        {
            _detectionSaveInFlight = false;
            if (_detectionSaveRequested)
            {
                _detectionSaveRequested = false;
                ScheduleDetectionAutoSave();
            }
        }
    }

    private void ScheduleDetectionAutoSave()
    {
        if (IsRunning || _isShellShutdownRequested || _detectionAutoSaveTimer is null)
        {
            return;
        }

        var delay = _detectionAutoSavePolicy.MarkDirty(Environment.TickCount64);
        _detectionAutoSaveTimer.Stop();
        _detectionAutoSaveTimer.Interval = TimeSpan.FromMilliseconds(delay);
        _detectionAutoSaveTimer.Start();
    }

    private void CancelDetectionAutoSave()
    {
        _detectionAutoSaveTimer?.Stop();
        _detectionAutoSavePolicy.Reset();
    }

    /// <summary>
    /// Stops and detaches the debounce timer at shell shutdown.  A pending
    /// flush still runs explicitly; without this the timer remains rooted by
    /// the dispatcher after the window has gone.
    /// </summary>
    public void StopDetectionAutoSaveForShutdown()
    {
        if (_detectionAutoSaveTimer is { } timer)
        {
            timer.Stop();
            timer.Tick -= DetectionAutoSaveTimer_Tick;
            _detectionAutoSaveTimer = null;
        }

        _detectionAutoSavePolicy.Reset();
    }

    private void DetectionAutoSaveTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        FlushDetectionConfig();
    }

    partial void OnIsRunningChanged(bool value)
    {
        if (value)
        {
            CancelDetectionAutoSave();
        }
    }

    /// <summary>
    /// Dismisses a stale detector-save error after a later save succeeds.
    /// Other page feedback (for example a secret-vault or startup warning) is
    /// left alone so this path never hides an unrelated action result.
    /// </summary>
    private void ClearDetectionSaveFailureFeedback()
    {
        if (IsSettingsFeedbackOpen
            && SettingsFeedbackText.StartsWith("检测设置保存失败", StringComparison.Ordinal))
        {
            IsSettingsFeedbackOpen = false;
        }
    }

    private static string FormatDetectionSaveFailure(Exception exception)
    {
        if (exception is ArgumentException)
        {
            var message = exception.Message;
            var parameterIndex = message.IndexOf(" (Parameter", StringComparison.Ordinal);
            if (parameterIndex > 0)
            {
                message = message[..parameterIndex];
            }

            return string.IsNullOrWhiteSpace(message)
                ? "检测设置未通过校验。"
                : message.Trim();
        }

        if (exception is InvalidOperationException && !string.IsNullOrWhiteSpace(exception.Message))
        {
            return exception.Message.Trim();
        }

        // IO and permission messages may contain a path.  The settings surface
        // stays path-free; the redacted runtime log keeps the detail.
        return "无法写入检测设置文件。";
    }
}
