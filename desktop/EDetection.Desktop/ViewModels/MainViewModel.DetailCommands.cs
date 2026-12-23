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
    private void AddLog(string kind, string message)
    {
        RuntimeLogs.Add(DiagnosticsRedactor.Redact(kind), DiagnosticsRedactor.Redact(message));
    }

    public void AddRuntimeLog(string kind, string message) => AddLog(kind, message);

    public string BuildLogExportText()
    {
        return RuntimeLogs.BuildExportText();
    }

    private bool CanCopyFilteredLogs() => FilteredLogItems.Count > 0;

    [RelayCommand(CanExecute = nameof(CanCopyFilteredLogs))]
    private void CopyFilteredLogs()
    {
        if (FilteredLogItems.Count == 0)
        {
            return;
        }

        CopyTextToClipboard(BuildLogExportText());
    }

    [RelayCommand]
    private void ClearLogFilters()
    {
        RuntimeLogs.ClearFilters();
    }

    private bool CanClearRuntimeLogs() => LogItems.Count > 0;

    [RelayCommand(CanExecute = nameof(CanClearRuntimeLogs))]
    private void ClearRuntimeLogs()
    {
        RuntimeLogs.Clear();
        ClearRuntimeLogsCommand.NotifyCanExecuteChanged();
        CopyFilteredLogsCommand.NotifyCanExecuteChanged();
    }

    private async Task<bool> EnsureReadyToStartAsync()
    {
        var request = BuildDiagnosticsRequest();
        var epoch = _inputEpoch;
        IReadOnlyList<string> issues;
        IsCheckingInput = true;
        try
        {
            issues = await Task.Run(() => _diagnostics.ValidateRunInputs(request, prepareOutputDirectory: true));
        }
        finally { IsCheckingInput = false; }
        if (_inputStopped || epoch != _inputEpoch || !request.Equals(BuildDiagnosticsRequest()))
        {
            if (!_inputStopped) BlockStart("目录或设置已变化", "请重新开始检测。");
            return false;
        }
        RefreshLocalDiagnostics();
        if (issues.Count > 0)
        {
            BlockStart(issues);
            return false;
        }

        LastFailureText = "暂无失败";
        AddLog("状态检查", "检测功能已就绪。");
        return true;
    }

    [RelayCommand]
    private void RefreshDiagnostics()
    {
        RefreshLocalDiagnostics();
        AddLog("状态检查", "检测功能已就绪。");
    }

    private InputDirectoryMonitor? _inputMonitor;
    private Microsoft.UI.Dispatching.DispatcherQueue? _inputQueue;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanEditRunConfiguration))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsCheckingInput { get; set; }

    private bool _inputReady;
    private bool _inputStopped;
    private int _inputEpoch;
    private int _scanRevision;
    private bool _scanning;
    internal event Action? InputFilesChanged;

    internal void StartInputMonitoring(Microsoft.UI.Dispatching.DispatcherQueue queue)
    {
        _inputQueue = queue;
        RestartInputMonitor();
    }

    internal void StopInputMonitoring()
    {
        _inputStopped = true;
        _inputEpoch++;
        _inputMonitor?.Dispose();
        _inputMonitor = null;
    }

    private void RestartInputMonitor()
    {
        var epoch = ++_inputEpoch;
        _inputMonitor?.Dispose();
        _inputMonitor = null;
        _inputReady = false;
        _scanRevision++;
        if (_inputStopped || _inputQueue is not { } queue) return;
        StartCommand.NotifyCanExecuteChanged();
        if (string.IsNullOrWhiteSpace(InputDirectory))
        {
            RefreshInput();
            return;
        }
        _inputMonitor = new InputDirectoryMonitor(InputDirectory, () => queue.TryEnqueue(() =>
        {
            if (epoch != _inputEpoch) return;
            RefreshInput();
            InputFilesChanged?.Invoke();
        }));
    }

    internal void RefreshInput()
    {
        RefreshLocalDiagnostics();
    }

    // Serialize slow share scans. A newer request supersedes any result still in flight.
    private async void RefreshLocalDiagnostics()
    {
        if (_inputStopped || _inputQueue == null) return;
        _scanRevision++;
        if (_scanning) return;
        _scanning = true;
        try
        {
            while (!_inputStopped)
            {
                var revision = _scanRevision;
                var request = BuildDiagnosticsRequest();
                DesktopDiagnosticsSnapshot? snapshot = null;
                try
                {
                    snapshot = await Task.Run(() => _diagnostics.BuildLocalSnapshot(request));
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
                {
                    Debug.WriteLine(ex);
                }
                if (_inputStopped) return;
                if (revision != _scanRevision || !request.Equals(BuildDiagnosticsRequest())) continue;
                _inputReady = snapshot?.IsInputReady == true;
                if (snapshot != null) Diagnostics.ApplyLocalSnapshot(snapshot);
                else Diagnostics.InputText = "暂时无法读取目录，请检查路径和权限。";
                OnPropertyChanged(nameof(RunSetupReadinessText));
                OnPropertyChanged(nameof(RunSetupReadinessDetailText));
                OnPropertyChanged(nameof(RunSetupReadinessVisibility));
                StartCommand.NotifyCanExecuteChanged();
                if (revision == _scanRevision) return;
            }
        }
        finally { _scanning = false; }
    }

    private DesktopDiagnosticsRequest BuildDiagnosticsRequest() =>
        new(
            InputDirectory,
            OutputDirectory,
            DetectionConfigService.ResolveEffectiveConfigPath(ConfigPath),
            WriteReport);

    private void BlockStart(IReadOnlyList<string> issues)
    {
        var message = string.Join("；", issues);
        var action = DesktopDiagnosticsService.BuildBlockStartAction(issues);
        BlockStart(message, action);
    }

    private void BlockStart(string message, string action)
    {
        StatusText = RunStatusText.Blocked;
        LastFailureText = message;
        Diagnostics.ApplyBlockStart(message, action);
        SetTaskbarProgress(TaskbarProgressKind.None, 0);
        AddLog("就绪检查", message);
    }

    private bool IsLocalInputReady() =>
        _inputReady;

    private bool IsConfigReady()
        => DetectionConfigService.ValidateConfigFile(
            DetectionConfigService.ResolveEffectiveConfigPath(ConfigPath)) is null;

    [RelayCommand]
    private void ClearDetailFilters()
    {
        BeginDetailPreviewRefreshBatch();
        try
        {
            DetailSearchText = "";
            SelectedSeverityFilterIndex = 0;
            SelectedIssueTypeFilterIndex = 0;
            SelectedDetailSortKey = "";
            DetailSortDescending = false;
        }
        finally
        {
            EndDetailPreviewRefreshBatch(refresh: true);
        }
    }

    [RelayCommand]
    private void SortDetails(string key)
    {
        if (!string.Equals(SelectedDetailSortKey, key, StringComparison.Ordinal))
        {
            SelectedDetailSortKey = key;
            DetailSortDescending = false;
            return;
        }

        if (!DetailSortDescending)
        {
            DetailSortDescending = true;
            return;
        }

        SelectedDetailSortKey = "";
        DetailSortDescending = false;
    }
}
