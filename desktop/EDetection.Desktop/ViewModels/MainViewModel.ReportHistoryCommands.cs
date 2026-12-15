using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
    : ObservableObject
{
    private void AddRecentReport(string path, DetectionBackendEvent? evt)
    {
        var added = ReportHistory.AddOrUpdate(
            path,
            evt,
            BuildRecentReportUpdateContext());
        if (!added)
        {
            return;
        }

        NotifyWorkbenchSnapshotChanged();
        ClearRecentReportsCommand.NotifyCanExecuteChanged();
        SaveSettings();
    }

    private RecentReportUpdateContext BuildRecentReportUpdateContext() =>
        new(
            InputDirectory,
            OutputDirectory,
            TotalFiles,
            ProcessedFiles,
            AnomalyRecords,
            AnomalyFiles,
            SkippedFiles,
            ReportDeviceCount,
            HighRiskDevices.ToList(),
            TopIssueTypes.ToList(),
            new ReportSensorOverview
            {
                OfflineDevices = SensorOfflineDevices,
                SensorFaultRows = SensorFaultRows,
                SensorMissingRows = SensorMissingRows,
                SkippedRows = SensorSkippedRows,
            },
            DetailPreviewTotalCount,
            DetailPreview.ToList(),
            _runCompletedAtLocal,
            _currentRunIdentity);

    private bool CanOpenCurrentReport() =>
        !string.IsNullOrWhiteSpace(WorkbenchReportPath) && File.Exists(WorkbenchReportPath);

    [RelayCommand(CanExecute = nameof(CanOpenCurrentReport))]
    private void OpenCurrentReport() => OpenReportWithFallback(WorkbenchReportPath);

    private bool CanOpenSelectedReport() =>
        SelectedReport is not null && File.Exists(SelectedReport.Path);

    [RelayCommand(CanExecute = nameof(CanOpenSelectedReport))]
    private void OpenSelectedReport()
    {
        if (SelectedReport is not null)
        {
            OpenReportWithFallback(SelectedReport.Path);
        }
    }

    private bool CanUseSelectedReportDirectories() =>
        !IsRunning && SelectedReport is not null && !string.IsNullOrWhiteSpace(SelectedReport.InputDirectory);

    [RelayCommand(CanExecute = nameof(CanUseSelectedReportDirectories))]
    private void UseSelectedReportDirectories()
    {
        if (SelectedReport is null)
        {
            return;
        }

        InputDirectory = SelectedReport.InputDirectory;
        if (!string.IsNullOrWhiteSpace(SelectedReport.OutputDirectory))
        {
            OutputDirectory = SelectedReport.OutputDirectory;
        }

        StatusText = $"已复用目录: {SelectedReport.FileName}";
        SaveSettings();
    }

    private bool CanRemoveSelectedReport() => SelectedReport is not null;

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedReport))]
    private void RemoveSelectedReport()
    {
        if (!ReportHistory.RemoveSelected())
        {
            return;
        }

        NotifyWorkbenchSnapshotChanged();
        ClearRecentReportsCommand.NotifyCanExecuteChanged();
        SaveSettings();
    }

    private bool CanClearRecentReports() => RecentReports.Count > 0;

    [RelayCommand(CanExecute = nameof(CanClearRecentReports))]
    private void ClearRecentReports()
    {
        ReportHistory.Clear();
        NotifyWorkbenchSnapshotChanged();
        ClearRecentReportsCommand.NotifyCanExecuteChanged();
        SaveSettings();
    }

    private void OpenReportWithFallback(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            ShowWorkbenchFeedback("报告文件已不存在，请刷新报告历史后重试。");
            AddLog("打开报告", "报告文件不存在。");
            return;
        }

        if (TryOpenPath(path))
        {
            return;
        }

        if (TryOpenContainingFolder(path))
        {
            ShowWorkbenchFeedback("无法直接打开报告，已在资源管理器中选中该文件。");
            AddLog("打开报告", "无法直接打开报告，已回退到资源管理器选中。");
            return;
        }

        ShowWorkbenchFeedback("无法打开报告，请稍后重试。");
        AddLog("打开报告", "无法打开报告，资源管理器回退也失败。");
    }

    private void ShowWorkbenchFeedback(string message)
    {
        WorkbenchFeedbackText = message;
        WorkbenchFeedbackSeverity = InfoBarSeverity.Warning;
        IsWorkbenchFeedbackOpen = true;
    }

    private static bool TryOpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static bool TryOpenContainingFolder(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                ArgumentList = { "/select,", path },
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static void OpenContainingFolder(string path) => TryOpenContainingFolder(path);

    private bool OpenUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri,
                UseShellExecute = true,
            });
            return true;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ShowSettingsFeedback($"打开外部链接失败: {ex.Message}", InfoBarSeverity.Warning);
            return false;
        }
    }
}
