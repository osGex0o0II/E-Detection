using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Dispatching;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private const int RunTelemetryTimerMilliseconds = 250;
    private const int RunEventFlushMilliseconds = 90;
    private const int RuntimeLogRefreshMilliseconds = 250;

    private readonly List<(string Kind, string Message)> _pendingFileLogs = [];
    private DispatcherQueueTimer? _runTelemetryTimer;
    private DispatcherQueueTimer? _runEventFlushTimer;
    private RunTelemetryPhase _runPhase = RunTelemetryPhase.Idle;
    private TimeSpan? _completionElapsed;
    private DetectionBackendEvent? _pendingCompletionEvent;
    private RunEventAction? _pendingCompletionAction;
    private int _pendingTotalFiles;
    private int _pendingProcessedFiles;
    private double _pendingProgressPercent;
    private bool _hasPendingTotalFiles;
    private bool _hasPendingProcessedFiles;
    private bool _hasPendingProgressPercent;
    private string? _pendingCurrentFileText;
    private string? _pendingStatusText;
    private TaskbarProgressKind? _pendingTaskbarKind;
    private double? _pendingTaskbarPercent;
    private bool _hasPendingFileEvents;
    private bool _runtimeLogRefreshPending;
    private bool _runCompletionApplied;
    private long _lastRuntimeLogBatchRefreshTicks;

    private void StartRunTelemetry()
    {
        _runPhase = RunTelemetryPhase.Preparing;
        _completionElapsed = null;
        _runStopwatch.Restart();
        RunTelemetry.Start();
        EnsureRunTelemetryTimer();
        _runTelemetryTimer?.Start();
        OnPropertyChanged(nameof(RunTelemetryVisibility));
    }

    private void StopRunTelemetry() =>
        StopRunTelemetry(_runStopwatch.Elapsed, _runPhase);

    private void StopRunTelemetry(TimeSpan elapsed, RunTelemetryPhase phase)
    {
        StopRunTelemetryTimer();
        FlushPendingFileEvents();
        _runStopwatch.Stop();
        SetRunPhase(phase);
        RunTelemetry.Stop(
            elapsed,
            isRunning: false,
            ProcessedFiles,
            TotalFiles,
            ProgressPercent,
            _runPhase);
        RefreshRuntimeLogBatch(force: true);
        OnPropertyChanged(nameof(RunTelemetryVisibility));
        OnPropertyChanged(nameof(WorkbenchStatusBadgeText));
    }

    private void UpdateRunTelemetry()
    {
        RunTelemetry.Update(
            _runStopwatch.Elapsed,
            IsRunning,
            ProcessedFiles,
            TotalFiles,
            ProgressPercent,
            _runPhase);
        RefreshRuntimeLogBatch(force: false);
    }

    private void ResetRunTelemetrySession()
    {
        StopRunTelemetryTimer();
        _runEventFlushTimer?.Stop();
        ClearPendingFileEvents();
        ClearPendingCompletion();
        _runStopwatch.Reset();
        _runPhase = RunTelemetryPhase.Idle;
        _runtimeLogRefreshPending = false;
        _runCompletionApplied = false;
        _lastRuntimeLogBatchRefreshTicks = 0;
    }

    private void SetRunPhase(RunTelemetryPhase phase) =>
        _runPhase = RunTelemetryPhasePolicy.Advance(_runPhase, phase);

    private static bool IsBatchableFileEvent(string eventName) =>
        eventName is "file_result" or "file_progress";

    /// <summary>
    /// A 688-file run posts two events per file.  Applying each one rebuilt
    /// the 500-row log view and repainted the strip hundreds of times inside a
    /// single frame.  File events now merge into one snapshot per 90 ms; only
    /// the latest counters and current file survive, and normal results are
    /// counted instead of copied into the log.
    /// </summary>
    private void QueueFileEvent(DetectionBackendEvent evt)
    {
        var action = _runEvents.BuildAction(evt, BuildRunEventState());

        if (action.TotalFiles is { } totalFiles && totalFiles > 0)
        {
            _pendingTotalFiles = Math.Max(_pendingTotalFiles, totalFiles);
            _hasPendingTotalFiles = true;
        }

        if (action.ProcessedFiles is { } processedFiles)
        {
            _pendingProcessedFiles = Math.Max(_pendingProcessedFiles, processedFiles);
            _hasPendingProcessedFiles = true;
        }

        if (action.ProgressPercent is { } progressPercent)
        {
            _pendingProgressPercent = Math.Max(_pendingProgressPercent, progressPercent);
            _hasPendingProgressPercent = true;
        }

        if (action.CurrentFileText is not null)
        {
            _pendingCurrentFileText = action.CurrentFileText;
        }

        if (action.StatusText is not null)
        {
            _pendingStatusText = action.StatusText;
        }

        if (action.TaskbarKind is { } taskbarKind)
        {
            _pendingTaskbarKind = taskbarKind;
            _pendingTaskbarPercent = action.TaskbarPercent;
        }

        if (evt.EventName == "file_result"
            && action.LogKind is not null
            && action.LogKind != "正常")
        {
            _pendingFileLogs.Add((
                DiagnosticsRedactor.Redact(action.LogKind),
                DiagnosticsRedactor.Redact(action.LogMessage ?? "")));
            if (_pendingFileLogs.Count > RuntimeLogs.RetentionLimit)
            {
                _pendingFileLogs.RemoveRange(
                    0,
                    _pendingFileLogs.Count - RuntimeLogs.RetentionLimit);
            }
        }

        _hasPendingFileEvents = true;
        EnsureRunEventFlushTimer();
        _runEventFlushTimer?.Start();
    }

    private void FlushPendingFileEvents()
    {
        _runEventFlushTimer?.Stop();
        if (!_hasPendingFileEvents)
        {
            return;
        }

        _hasPendingFileEvents = false;
        if (_hasPendingTotalFiles)
        {
            TotalFiles = Math.Max(TotalFiles, _pendingTotalFiles);
        }

        if (_hasPendingProcessedFiles)
        {
            ProcessedFiles = Math.Max(ProcessedFiles, _pendingProcessedFiles);
        }

        if (_hasPendingProgressPercent)
        {
            ProgressPercent = Math.Max(ProgressPercent, _pendingProgressPercent);
        }

        if (_pendingCurrentFileText is not null)
        {
            RunTelemetry.ApplyCurrentFile(_pendingCurrentFileText);
        }

        if (_pendingStatusText is not null)
        {
            StatusText = _pendingStatusText;
        }

        if (_pendingFileLogs.Count > 0)
        {
            RuntimeLogs.AddBatch(_pendingFileLogs);
            _runtimeLogRefreshPending = true;
        }

        if (_pendingTaskbarKind is { } taskbarKind)
        {
            SetTaskbarProgress(taskbarKind, _pendingTaskbarPercent ?? ProgressPercent);
        }

        ClearPendingFileEvents();
        UpdateRunTelemetry();
    }

    private void ClearPendingFileEvents()
    {
        _pendingTotalFiles = 0;
        _pendingProcessedFiles = 0;
        _pendingProgressPercent = 0;
        _hasPendingTotalFiles = false;
        _hasPendingProcessedFiles = false;
        _hasPendingProgressPercent = false;
        _pendingCurrentFileText = null;
        _pendingStatusText = null;
        _pendingTaskbarKind = null;
        _pendingTaskbarPercent = null;
        _pendingFileLogs.Clear();
        _hasPendingFileEvents = false;
    }

    private void RefreshRuntimeLogBatch(bool force)
    {
        if (!_runtimeLogRefreshPending)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (!force
            && now - _lastRuntimeLogBatchRefreshTicks < RuntimeLogRefreshMilliseconds)
        {
            return;
        }

        RuntimeLogs.Trim();
        RuntimeLogs.Refresh();
        _runtimeLogRefreshPending = false;
        _lastRuntimeLogBatchRefreshTicks = now;
    }

    private async Task CompleteRunAsync()
    {
        _completionElapsed = _runStopwatch.Elapsed;
        _runStopwatch.Stop();
        if (!RunDisplayTimingPolicy.ShouldHoldCompletion(_runPhase, TotalFiles))
        {
            // Empty/zero-file runs end directly as Empty and must not show a
            // 400 ms Completing frame or capture a fake completion timestamp.
            if (!_runCompletionApplied)
            {
                ApplyPendingRunCompletion(captureCompletedAt: false);
            }

            return;
        }

        SetRunPhase(RunTelemetryPhase.Completing);
        IsRunCompleting = true;
        StatusText = RunStatusText.Completing;
        UpdateRunTelemetry();

        var hold = RunDisplayTimingPolicy.RemainingHold(_completionElapsed.Value);
        if (hold > TimeSpan.Zero && !_isShellShutdownRequested)
        {
            try
            {
                await Task.Delay(hold, _runCts?.Token ?? CancellationToken.None);
            }
            catch (OperationCanceledException)
            {
                // Shutdown or cancel arrived during the display-only hold.
                // The backend already succeeded, so continue with its result
                // instead of turning a completed run into a cancellation.
            }
        }

        ApplyPendingRunCompletion();
    }

    private void ApplyPendingRunCompletion(bool captureCompletedAt = true)
    {
        FlushPendingFileEvents();
        if (captureCompletedAt)
        {
            CaptureRunCompletedAt();
        }
        else
        {
            ClearRunCompletedAt();
        }

        var evt = _pendingCompletionEvent;
        var action = _pendingCompletionAction;
        if (evt is null || action is null)
        {
            evt = new DetectionBackendEvent
            {
                EventName = "run_completed",
                TotalFiles = TotalFiles,
                ProcessedFiles = ProcessedFiles,
            };
            action = _runEvents.BuildAction(evt, BuildRunEventState());
        }

        ClearPendingCompletion();
        _runCompletionApplied = true;
        ApplyRunEventAction(action, evt);
    }

    private void ClearPendingCompletion()
    {
        _pendingCompletionEvent = null;
        _pendingCompletionAction = null;
    }

    private void EnsureRunTelemetryTimer()
    {
        if (_runTelemetryTimer is not null)
        {
            return;
        }

        var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        if (dispatcherQueue is null)
        {
            return;
        }

        var timer = dispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(RunTelemetryTimerMilliseconds);
        timer.IsRepeating = true;
        timer.Tick += RunTelemetryTimer_Tick;
        _runTelemetryTimer = timer;
    }

    private void EnsureRunEventFlushTimer()
    {
        if (_runEventFlushTimer is not null)
        {
            return;
        }

        var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        if (dispatcherQueue is null)
        {
            return;
        }

        var timer = dispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(RunEventFlushMilliseconds);
        timer.IsRepeating = false;
        timer.Tick += RunEventFlushTimer_Tick;
        _runEventFlushTimer = timer;
    }

    private void RunTelemetryTimer_Tick(DispatcherQueueTimer sender, object args) =>
        UpdateRunTelemetry();

    private void RunEventFlushTimer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        FlushPendingFileEvents();
    }

    private void StopRunTelemetryTimer() => _runTelemetryTimer?.Stop();

    private void DisposeRunTelemetryTimers()
    {
        if (_runTelemetryTimer is { } telemetryTimer)
        {
            telemetryTimer.Stop();
            telemetryTimer.Tick -= RunTelemetryTimer_Tick;
            _runTelemetryTimer = null;
        }

        if (_runEventFlushTimer is { } flushTimer)
        {
            flushTimer.Stop();
            flushTimer.Tick -= RunEventFlushTimer_Tick;
            _runEventFlushTimer = null;
        }
    }

    /// <summary>
    /// Saving preferences serializes a ~176 KB document.  Doing that inline
    /// delayed the first "准备中" paint, so the write now runs after the first
    /// dispatcher turn instead of in the click handler.
    /// </summary>
    private void QueueRunStartSettingsSave()
    {
        var dispatcherQueue = DispatcherQueue.GetForCurrentThread();
        if (dispatcherQueue is null)
        {
            SaveSettings();
            return;
        }

        dispatcherQueue.TryEnqueue(
            DispatcherQueuePriority.Low,
            () => SaveSettings());
    }
}
