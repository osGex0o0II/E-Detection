using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
    : ObservableObject
{
    private bool CanStart() =>
        !IsRunning
        && IsLocalInputReady()
        && !string.IsNullOrWhiteSpace(_activeDetectionConfigPath);

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync()
    {
        // The Start button can be clicked (or the tray command invoked) while
        // the input-directory field still has keyboard focus, so LostFocus has
        // not pushed the typed path into the view model yet.
        CommitPendingEditsRequested?.Invoke(this, EventArgs.Empty);
        if (!FlushDetectionConfig())
        {
            LastFailureText = "检测设置尚未保存，请修正设置后重试。";
            StatusText = "检测设置尚未保存";
            AddLog("设置提醒", LastFailureText);
            return;
        }

        if (!await EnsureReadyToStartAsync())
        {
            return;
        }

        if (IsDetectionConfigDirty)
        {
            LastFailureText = "检测设置存在未保存的修改。请修正后重试。";
            StatusText = "检测设置尚未保存";
            AddLog("设置提醒", LastFailureText);
            return;
        }

        if (string.IsNullOrWhiteSpace(_activeDetectionConfigPath))
        {
            // The workbench failure panel already explains the blocked start;
            // do not also queue a Settings-page message that would surface
            // later as a stale notification.
            LastFailureText = "当前检测设置尚未通过校验。请先导入有效的检测设置。";
            StatusText = RunStatusText.Blocked;
            return;
        }

        if (!TryValidateReportFileNameTemplateForRun(out var reportFileNameError))
        {
            // A previous Cancelled/Failed run may have left its paused/error
            // taskbar state, report snapshot or old report actions behind.
            // Clear that run presentation before showing the blocked template
            // error; keep the failure wording/status contract unchanged.
            ResetRunState();
            LastFailureText = $"报告文件名模板无效: {reportFileNameError}";
            StatusText = RunStatusText.Blocked;
            SetTaskbarProgress(TaskbarProgressKind.None, 0);
            AddLog("设置提醒", LastFailureText);
            return;
        }

        var configPath = EnsureEffectiveConfigPath();
        ResetRunState();
        var request = new DetectionRequest
        {
            InputDirectory = InputDirectory,
            OutputDirectory = string.IsNullOrWhiteSpace(OutputDirectory) ? null : OutputDirectory,
            ConfigPath = configPath,
            WriteReport = WriteReport,
            ReportFileNameTemplate = EffectiveReportFileNameTemplate,
        };
        StartRunTelemetry();
        IsRunning = true;
        _desktopNotificationSent = false;
        StatusText = RunStatusText.Preparing;
        SetTaskbarProgress(TaskbarProgressKind.Indeterminate, 0);
        _runCts = new CancellationTokenSource();
        QueueRunStartSettingsSave();

        var progress = new Progress<DetectionBackendEvent>(HandleBackendEvent);

        try
        {
            var backend = DetectionBackendServiceFactory.CreateDefault();
            var exitCode = await DetectionExecutionService.RunAsync(
                backend,
                request,
                progress,
                _runCts.Token);

            if (exitCode != 0)
            {
                var existingFailure = RunStatusText.IsFailure(StatusText)
                    ? LastFailureText
                    : null;
                var hadSpecificFailure = !string.IsNullOrWhiteSpace(existingFailure)
                    && !string.Equals(
                        existingFailure,
                        "暂无失败",
                        StringComparison.Ordinal);
                var failureText = RunEventService.ResolveExitFailureText(
                    hadSpecificFailure ? existingFailure : null,
                    exitCode);
                StopRunTelemetry(_runStopwatch.Elapsed, RunTelemetryPhase.Failed);
                RunTelemetry.ApplyCurrentFile(RunStatusText.Failed);
                LastFailureText = failureText;
                if (!hadSpecificFailure)
                {
                    AddLog("错误", LastFailureText);
                }

                StatusText = RunStatusText.Failed;
                SetTaskbarProgress(TaskbarProgressKind.Error, Math.Max(ProgressPercent, 100));
                RequestDesktopNotification(
                    DesktopNotificationKind.Error,
                    RunStatusText.Failed,
                    LastFailureText,
                    ReportPath);
            }
            else
            {
                await CompleteRunAsync();
            }
        }
        catch (OperationCanceledException)
        {
            ClearCancelConfirmation();
            StopRunTelemetry(_runStopwatch.Elapsed, RunTelemetryPhase.Cancelled);
            RunTelemetry.ApplyCurrentFile(RunStatusText.Cancelled);
            AddLog("取消", "检测已取消。");
            StatusText = RunStatusText.Cancelled;
            SetTaskbarProgress(TaskbarProgressKind.Paused, ProgressPercent);
            RequestDesktopNotification(
                DesktopNotificationKind.Warning,
                RunStatusText.Cancelled,
                $"已处理 {ProcessedFiles}/{TotalFiles} 个文件。",
                ReportPath);
        }
        catch (Exception ex)
        {
            ClearCancelConfirmation();
            StopRunTelemetry(_runStopwatch.Elapsed, RunTelemetryPhase.Failed);
            RunTelemetry.ApplyCurrentFile(RunStatusText.Failed);
            LastFailureText = ex.Message;
            AddLog("错误", ex.Message);
            StatusText = RunStatusText.Failed;
            SetTaskbarProgress(TaskbarProgressKind.Error, 100);
            RequestDesktopNotification(
                DesktopNotificationKind.Error,
                RunStatusText.Failed,
                ex.Message,
                ReportPath);
        }
        finally
        {
            if (_runStopwatch.IsRunning)
            {
                StopRunTelemetry();
            }

            IsRunCompleting = false;
            IsRunning = false;
            ClearCancelConfirmation();
            _runCts?.Dispose();
            _runCts = null;
        }
    }

    private bool CanCancel() => IsRunning && !IsRunCompleting;

    [RelayCommand(CanExecute = nameof(CanCancel))]
    private void Cancel()
    {
        if (IsRunCompleting)
        {
            return;
        }

        if (!IsCancelConfirmationPending)
        {
            ArmCancelConfirmation();
            return;
        }

        ClearCancelConfirmation(restoreRunningTaskbar: false);
        _runCts?.Cancel();
        StatusText = "正在取消...";
    }

    private void HandleBackendEvent(DetectionBackendEvent evt)
    {
        if (evt.EventName == "run_completed")
        {
            if (_runCompletionApplied
                || _runPhase is RunTelemetryPhase.Completed
                    or RunTelemetryPhase.Failed
                    or RunTelemetryPhase.Cancelled)
            {
                return;
            }

            // The backend has finished.  Keep its completion payload until the
            // display hold elapsed so a sub-400 ms run still paints a working
            // frame; until then the UI says "正在完成", never "检测完成" early.
            // Zero-file runs are different: they have no work to complete and
            // end directly as Empty with no captured completion time.
            FlushPendingFileEvents();
            var completionAction = _runEvents.BuildAction(evt, BuildRunEventState());
            if (!RunDisplayTimingPolicy.ShouldHoldCompletion(
                    _runPhase,
                    evt.TotalFiles ?? TotalFiles))
            {
                ClearPendingCompletion();
                _runCompletionApplied = true;
                ApplyRunEventAction(completionAction, evt);
                return;
            }

            _pendingCompletionEvent = evt;
            _pendingCompletionAction = completionAction;
            CaptureRunCompletedAt();
            SetRunPhase(RunTelemetryPhase.Completing);
            IsRunCompleting = true;
            StatusText = RunStatusText.Completing;
            UpdateRunTelemetry();
            return;
        }

        if (IsBatchableFileEvent(evt.EventName))
        {
            if (RunTelemetryPhasePolicy.IsTerminal(_runPhase))
            {
                return;
            }

            QueueFileEvent(evt);
            return;
        }

        // Control events (start, report, error, stderr, unknown) are applied in
        // order and never merged.  Flush the pending file snapshot first so the
        // control event sees the counters it is supposed to describe.
        FlushPendingFileEvents();
        var action = _runEvents.BuildAction(evt, BuildRunEventState());
        ApplyRunEventAction(action, evt);
    }

    private void ApplyRunEventAction(
        RunEventAction action,
        DetectionBackendEvent evt)
    {
        if (action.TelemetryPhase is { } telemetryPhase)
        {
            SetRunPhase(telemetryPhase);
            OnPropertyChanged(nameof(RunTelemetryVisibility));
        }

        if (action.ApplySummary)
        {
            ApplySummary(evt);
        }

        if (action.TotalFiles is { } totalFiles)
        {
            TotalFiles = totalFiles;
        }

        if (action.ProcessedFiles is { } processedFiles)
        {
            ProcessedFiles = processedFiles;
        }

        if (action.ProgressPercent is { } progressPercent)
        {
            ProgressPercent = progressPercent;
        }

        if (action.CurrentFileText is not null)
        {
            RunTelemetry.ApplyCurrentFile(action.CurrentFileText);
        }

        if (action.StatusText is not null)
        {
            StatusText = action.StatusText;
        }
        if (action.LastFailureText is not null)
        {
            LastFailureText = action.LastFailureText;
        }

        if (evt.EventName == "report_written")
        {
            ReportPath = evt.ReportPath ?? "";
        }

        if (action.ApplyReportSummary)
        {
            ApplyReportSummary(evt);
            AddLog("摘要", _runEvents.BuildReportSummaryLogMessage(BuildRunEventState()));
        }

        if (action.AddRecentReport)
        {
            AddRecentReport(ReportPath, evt);
        }

        if (action.StopTelemetry)
        {
            StopRunTelemetry(
                _completionElapsed ?? _runStopwatch.Elapsed,
                action.TelemetryPhase ?? _runPhase);
        }
        else if (ShouldUpdateTelemetry(evt.EventName))
        {
            UpdateRunTelemetry();
        }

        if (action.TaskbarKind is { } taskbarKind)
        {
            SetTaskbarProgress(taskbarKind, action.TaskbarPercent ?? ProgressPercent);
        }

        if (action.LogKind is not null)
        {
            AddLog(action.LogKind, action.LogMessage ?? "");
        }

        if (action.ApplySummary)
        {
            AddLog("完成", _runEvents.BuildRunCompletedLogMessage(BuildRunEventState()));
            var notification = _runEvents.BuildRunCompletedNotification(BuildRunEventState(), ReportPath);
            RequestDesktopNotification(
                notification.Kind,
                notification.Title,
                notification.Message,
                notification.ReportPath);
        }

        if (action.Notification is { } notificationRequest)
        {
            RequestDesktopNotification(
                notificationRequest.Kind,
                notificationRequest.Title,
                notificationRequest.Message,
                notificationRequest.ReportPath);
        }

        if (RunTelemetryPhasePolicy.IsTerminal(_runPhase))
        {
            FlushPendingFileEvents();
            RefreshRuntimeLogBatch(force: true);
        }
    }

    private static bool ShouldUpdateTelemetry(string eventName) =>
        eventName is "run_started"
            or "file_result"
            or "file_progress"
            or "report_written"
            or "report_summary";

    private RunEventState BuildRunEventState() =>
        new(
            TotalFiles,
            ProcessedFiles,
            AnomalyFiles,
            AnomalyRecords,
            SkippedFiles,
            ProgressPercent,
            HighRiskDevices.Count,
            TopIssueTypes.Count,
            SensorOfflineDevices,
            SensorFaultRows,
            SensorMissingRows,
            SensorSkippedRows);

    private void ApplySummary(DetectionBackendEvent evt)
    {
        ApplyRunSummarySnapshot(_runState.BuildSummary(evt, BuildRunSummarySnapshot()));
        if (!string.IsNullOrWhiteSpace(ReportPath))
        {
            AddRecentReport(ReportPath, evt);
        }
    }

    private RunSummarySnapshot BuildRunSummarySnapshot() =>
        new(
            TotalFiles,
            ProcessedFiles,
            AnomalyFiles,
            AnomalyRecords,
            SkippedFiles,
            ReportPath);

    private void ApplyRunSummarySnapshot(RunSummarySnapshot snapshot)
    {
        TotalFiles = snapshot.TotalFiles;
        ProcessedFiles = snapshot.ProcessedFiles;
        AnomalyFiles = snapshot.AnomalyFiles;
        AnomalyRecords = snapshot.AnomalyRecords;
        SkippedFiles = snapshot.SkippedFiles;
        ReportPath = snapshot.ReportPath;
    }

    private static string FormatPathLeaf(string? path, string fallback)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return fallback;
        }

        var trimmed = path.Trim().TrimEnd(
            Path.DirectorySeparatorChar,
            Path.AltDirectorySeparatorChar);
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return fallback;
        }

        var fileName = Path.GetFileName(trimmed);
        return string.IsNullOrWhiteSpace(fileName) ? trimmed : fileName;
    }

    private void ArmCancelConfirmation()
    {
        if (!IsRunning)
        {
            return;
        }

        _cancelPromptCts?.Cancel();
        var promptCts = new CancellationTokenSource();
        _cancelPromptCts = promptCts;
        IsCancelConfirmationPending = true;
        StatusText = "再次确认取消";
        SetTaskbarProgress(TaskbarProgressKind.Paused, ProgressPercent);
        AddLog("取消确认", "再次按 Esc 或点击“确认取消”即可停止检测。");
        _ = ClearCancelConfirmationAfterDelayAsync(promptCts);
    }

    private async Task ClearCancelConfirmationAfterDelayAsync(CancellationTokenSource promptCts)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5), promptCts.Token);
            if (ReferenceEquals(_cancelPromptCts, promptCts) && IsRunning)
            {
                IsCancelConfirmationPending = false;
                _cancelPromptCts = null;
                StatusText = RunStatusText.Running;
                SetTaskbarProgress(TaskbarProgressKind.Normal, ProgressPercent);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            promptCts.Dispose();
        }
    }

    private void ClearCancelConfirmation(bool restoreRunningTaskbar = true)
    {
        _cancelPromptCts?.Cancel();
        _cancelPromptCts = null;
        IsCancelConfirmationPending = false;
        if (restoreRunningTaskbar && IsRunning)
        {
            SetTaskbarProgress(TaskbarProgressKind.Normal, ProgressPercent);
        }
    }

    private void ResetRunState()
    {
        _currentRunIdentity = Guid.NewGuid().ToString("N");
        ClearCancelConfirmation();
        ResetRunTelemetrySession();
        ClearRunCompletedAt();
        SelectedReport = null;
        ApplyRunSummarySnapshot(_runState.ResetSummary);
        ProgressPercent = 0;
        SetTaskbarProgress(TaskbarProgressKind.None, 0);
        ApplyReportSummarySnapshot(_runState.ResetReportSummary);
        BeginDetailPreviewRefreshBatch();
        try
        {
            DetailSearchText = "";
            SelectedSeverityFilterIndex = 0;
            SelectedIssueTypeFilterIndex = 0;
            SelectedDetailSortKey = "";
            DetailSortDescending = false;
            DetailIssueTypeFilters.Clear();
            DetailIssueTypeFilters.Add("全部类型");
            RunTelemetry.Reset();
            _detailGroups = [];
        }
        finally
        {
            EndDetailPreviewRefreshBatch(refresh: false);
        }

        // The run log honours a retention limit, so wiping it at the start of
        // every run made that setting meaningless and destroyed the trace from
        // the previous run.  Keep the entries; only reset the filters.
        RuntimeLogs.ClearFilters();
        NotifyDetailPreviewChanged();
    }

    private void ApplyReportSummary(DetectionBackendEvent evt)
    {
        ApplyReportSummarySnapshot(_runState.BuildReportSummary(evt));
        RefreshDetailPreview();
    }

    private void ApplyReportSummarySnapshot(ReportSummarySnapshot snapshot)
    {
        ReportDeviceCount = snapshot.DeviceCount;
        HighRiskDevices.Clear();
        foreach (var device in snapshot.HighRiskDevices)
        {
            HighRiskDevices.Add(device);
        }

        TopIssueTypes.Clear();
        foreach (var issue in snapshot.TopIssueTypes)
        {
            TopIssueTypes.Add(issue);
        }

        SensorOfflineDevices = snapshot.SensorOverview.OfflineDevices;
        SensorFaultRows = snapshot.SensorOverview.SensorFaultRows;
        SensorMissingRows = snapshot.SensorOverview.SensorMissingRows;
        SensorSkippedRows = snapshot.SensorOverview.SkippedRows;

        DetailPreview.Clear();
        foreach (var detail in snapshot.DetailPreview)
        {
            DetailPreview.Add(detail);
        }

        DetailPreviewTotalCount = snapshot.DetailPreviewCount;
    }

    private void RefreshDetailPreview()
    {
        IEnumerable<ReportDetailPreview> source = SelectedReport is { } report
            ? report.DetailPreview
            : DetailPreview;
        var result = _detailPreview.Refresh(
            source,
            selectedDetail: null,
            DetailIssueTypeFilters,
            BuildDetailFilterState());
        DetailIssueTypeFilters.Clear();
        foreach (var issueType in result.IssueTypeFilters)
        {
            DetailIssueTypeFilters.Add(issueType);
        }

        if (SelectedIssueTypeFilterIndex != result.SelectedIssueTypeFilterIndex)
        {
            SelectedIssueTypeFilterIndex = result.SelectedIssueTypeFilterIndex;
        }

        var groups = _detailRanges.Compose(
            source,
            SelectedReport?.InputDirectory ?? InputDirectory);
        var filtered = _detailRanges.Filter(groups, BuildDetailFilterState(), DetailIssueTypeFilters);
        _detailGroups = _detailRanges.Sort(filtered, SelectedDetailSortKey, DetailSortDescending);

        NotifyDetailPreviewChanged();
    }

    private void NotifyDetailPreviewChanged()
    {
        OnPropertyChanged(nameof(DetailPreviewStatusText));
        OnPropertyChanged(nameof(WorkbenchFilteredDetailGroups));
        OnPropertyChanged(nameof(WorkbenchDetailPreviewStatusText));
        OnPropertyChanged(nameof(DetailSortStatusText));
        OnPropertyChanged(nameof(DetailTableEmptyStateTitle));
        OnPropertyChanged(nameof(DetailTableEmptyStateHint));
        OnPropertyChanged(nameof(DetailTableEmptyStateVisibility));
    }

    private ReportDetailFilterState BuildDetailFilterState() =>
        new(
            DetailSearchText,
            SelectedSeverityFilterIndex,
            SelectedIssueTypeFilterIndex,
            SelectedDetailSortKey,
            DetailSortDescending);

    private static string SensorOverviewTextFrom(ReportSensorOverview sensor) =>
        $"离线 {sensor.OfflineDevices} · 传感器故障 {sensor.SensorFaultRows} · 未配置 {sensor.SensorMissingRows} · 跳过 {sensor.SkippedRows}";

    private void RefreshReportHistory()
    {
        ReportHistory.SelectedReport = SelectedReport;
        ReportHistory.Refresh();
        OnPropertyChanged(nameof(ReportHistoryStatusText));
    }

    private void NotifyWorkbenchSnapshotChanged()
    {
        OnPropertyChanged(nameof(IsShowingReportSnapshot));
        OnPropertyChanged(nameof(WorkbenchStatusText));
        OnPropertyChanged(nameof(WorkbenchStatusIconVisibility));
        OnPropertyChanged(nameof(WorkbenchStatusAccessibilityText));
        OnPropertyChanged(nameof(WorkbenchStatusToolTipText));
        OnPropertyChanged(nameof(WorkbenchStatusBadgeText));
        OnPropertyChanged(nameof(WorkbenchStatusBadgeVisibility));
        OnPropertyChanged(nameof(WorkbenchProgressPercent));
        OnPropertyChanged(nameof(WorkbenchProcessedSummary));
        OnPropertyChanged(nameof(WorkbenchAnomalyFiles));
        OnPropertyChanged(nameof(WorkbenchAnomalyRecords));
        OnPropertyChanged(nameof(WorkbenchSkippedFiles));
        OnPropertyChanged(nameof(WorkbenchReportPath));
        OnPropertyChanged(nameof(WorkbenchReportPathText));
        OnPropertyChanged(nameof(WorkbenchReportPathToolTip));
        OnPropertyChanged(nameof(WorkbenchReportButtonText));
        OnPropertyChanged(nameof(WorkbenchReportDeviceCount));
        OnPropertyChanged(nameof(WorkbenchHighRiskDevices));
        OnPropertyChanged(nameof(WorkbenchTopIssueTypes));
        OnPropertyChanged(nameof(WorkbenchSensorOverviewText));
        OnPropertyChanged(nameof(WorkbenchDetailPreviewTotalCount));
        OnPropertyChanged(nameof(WorkbenchFilteredDetailGroups));
        OnPropertyChanged(nameof(WorkbenchDetailPreviewStatusText));
        OpenCurrentReportCommand.NotifyCanExecuteChanged();
        CopyCompletionSummaryCommand.NotifyCanExecuteChanged();
    }

    private bool CanShowCurrentRun() => SelectedReport is not null;

    [RelayCommand(CanExecute = nameof(CanShowCurrentRun))]
    private void ShowCurrentRun()
    {
        SelectedReport = null;
        AddLog("视图", "已返回当前检测状态。");
    }

    private bool CanCopyCompletionSummary() => ShouldShowCompletionActions;

    [RelayCommand(CanExecute = nameof(CanCopyCompletionSummary))]
    private void CopyCompletionSummary()
    {
        CopyTextToClipboard(BuildCompletionSummaryText());
        AddLog("复制", "已复制检测摘要。");
    }

}
