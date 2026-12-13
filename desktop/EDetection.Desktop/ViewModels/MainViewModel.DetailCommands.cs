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
    : ObservableObject,
        ILlmAssistantSettings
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

    private Task<bool> EnsureReadyToStartAsync()
    {
        RefreshLocalDiagnostics();
        var issues = _diagnostics.ValidateRunInputs(BuildDiagnosticsRequest(), prepareOutputDirectory: true);
        if (issues.Count > 0)
        {
            BlockStart(issues);
            return Task.FromResult(false);
        }

        LastFailureText = "暂无失败";
        AddLog("状态检查", "检测功能已就绪。");
        return Task.FromResult(true);
    }

    [RelayCommand]
    private void RefreshDiagnostics()
    {
        RefreshLocalDiagnostics();
        AddLog("状态检查", "检测功能已就绪。");
    }

    private void RefreshLocalDiagnostics()
    {
        var snapshot = _diagnostics.BuildLocalSnapshot(BuildDiagnosticsRequest());
        Diagnostics.ApplyLocalSnapshot(snapshot);
        OnPropertyChanged(nameof(RunSetupReadinessText));
        OnPropertyChanged(nameof(RunSetupReadinessDetailText));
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
        DesktopDiagnosticsService.IsInputReady(InputDirectory);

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
