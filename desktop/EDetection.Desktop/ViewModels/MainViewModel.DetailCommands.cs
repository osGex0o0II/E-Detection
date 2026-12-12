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
    : ObservableObject,
        ILlmAssistantSettings
{
    private bool CanOpenFirstAnomalySource()
    {
        var detail = FindMostSevereDetail();
        return detail is not null && File.Exists(ResolveDetailSourcePath(detail));
    }

    // "Locate first anomaly" used to mean the first row in the current filter
    // order, so sorting by time pointed at the newest row instead of the worst
    // one.  Pick the highest severity, then the earliest time within it.
    private ReportDetailPreview? FindMostSevereDetail() =>
        DetailSortPresentation.MostSevere(WorkbenchFilteredDetailPreview);

    [RelayCommand(CanExecute = nameof(CanOpenFirstAnomalySource))]
    private void OpenFirstAnomalySource()
    {
        var detail = FindMostSevereDetail();
        if (detail is null)
        {
            return;
        }

        SelectedDetail = detail;
        var path = ResolveDetailSourcePath(detail);
        if (!File.Exists(path))
        {
            return;
        }

        OpenContainingFolder(path);
        AddLog("定位", "已打开首个异常的源文件位置。");
    }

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

    [RelayCommand]
    private void RefreshDesktopHealth() => DesktopHealth.Refresh();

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

    private bool CanCheckForUpdates() => !IsCheckingForUpdates;

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingForUpdates)
        {
            return;
        }

        await CheckForUpdatesCoreAsync();
    }

    private async Task<UpdateCheckResult?> CheckForUpdatesCoreAsync()
    {
        IsCheckingForUpdates = true;
        UpdateCheckStatus.Run("正在检查更新…");

        try
        {
            var currentVersion = new AppInfoService().GetInfo(typeof(MainViewModel).Assembly).Version;
            var result = await _updateCheck.CheckLatestAsync(currentVersion);
            if (!result.IsUpdateAvailable)
            {
                var notice = result.Notice;
                UpdateCheckStatus.Succeed(
                    $"已是最新版本 {AppInfoService.FormatProductVersion(currentVersion)}");
                AddLog(
                    "更新",
                    string.IsNullOrWhiteSpace(notice)
                        ? $"已是最新版本 {AppInfoService.FormatProductVersion(currentVersion)}"
                        : $"已是最新版本 {AppInfoService.FormatProductVersion(currentVersion)}。{notice}");
                return result;
            }

            if (!UpdateTrustPolicy.CanAutoDownload(result))
            {
                var reason = result.HasInstallerDownload
                    ? "发布信息缺少完整性信息"
                    : "暂时无法自动获取安装包";
                var notice = result.Notice;
                UpdateCheckStatus.Fail($"{reason}，已打开发布页面。");
                AddLog(
                    "更新提醒",
                    string.IsNullOrWhiteSpace(notice)
                        ? $"{reason}，未自动下载 {result.LatestVersion}。"
                        : $"{reason}，未自动下载 {result.LatestVersion}。{notice}");
                OpenUri(ResolveReleasePageUrl(result));
                return result;
            }

            var sources = await _updateSources.SelectDownloadSourcesAsync(result);
            if (sources.Count == 0)
            {
                UpdateCheckStatus.Fail("暂时无法下载更新，已打开发布页面。");
                AddLog("更新提醒", "没有可用的安装包下载源。");
                OpenUri(ResolveReleasePageUrl(result));
                return result;
            }

            UpdateCheckStatus.Run($"正在下载 {result.LatestVersion}…");
            var lastPercent = -1;
            var progress = new Progress<UpdateDownloadProgress>(value =>
            {
                if (!IsCheckingForUpdates || value.TotalBytes is not > 0)
                {
                    return;
                }

                var percent = (int)(value.BytesReceived * 100 / value.TotalBytes.Value);
                if (percent == lastPercent)
                {
                    return;
                }

                lastPercent = percent;
                UpdateCheckStatus.Run($"正在下载 {result.LatestVersion} {percent}%…");
            });
            var download = await _updateDownload.DownloadAsync(
                result,
                sources,
                UpdateDownloadService.DefaultDownloadDirectory,
                progress: progress);
            if (!download.Success)
            {
                var notice = result.Notice;
                UpdateCheckStatus.Fail("更新下载失败，已打开发布页面。");
                AddLog(
                    "更新提醒",
                    string.IsNullOrWhiteSpace(notice)
                        ? download.Message
                        : $"{download.Message} {notice}");
                OpenUri(ResolveReleasePageUrl(result));
                return result;
            }

            OpenContainingFolder(download.FilePath);
            var immutableDetail = result.IsImmutable
                ? ""
                : " 资产未标记为不可变，可能被替换。";
            var sourceDetail = string.IsNullOrWhiteSpace(result.Notice)
                ? ""
                : $" {result.Notice}";
            UpdateCheckStatus.Succeed(
                $"{UpdateTrustPolicy.IntegrityVerifiedUnsignedText} · 已打开文件夹");
            AddLog(
                "更新",
                $"已下载并校验 {result.LatestVersion}（{download.SourceId}），未自动运行安装器。{immutableDetail}{sourceDetail}");
            return result;
        }
        catch (UpdateCheckException ex)
        {
            UpdateCheckStatus.Fail("检查更新失败，请稍后重试或打开发布页面。");
            AddLog("更新提醒", $"检查更新失败: {ex.Message}");
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or JsonException
                                   or ArgumentException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or OperationCanceledException
                                   or UriFormatException)
        {
            UpdateCheckStatus.Fail("检查更新失败，网络不可用。请稍后重试或打开发布页面。");
            AddLog("更新提醒", $"检查更新失败: {ex.Message}");
            return null;
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    private static string ResolveReleasePageUrl(UpdateCheckResult result) =>
        string.IsNullOrWhiteSpace(result.ReleaseUrl)
            ? UpdateCheckService.OfficialLatestReleaseUrl
            : result.ReleaseUrl;

    private bool CanCopySelectedDetail() => SelectedDetail is not null;

    [RelayCommand(CanExecute = nameof(CanCopySelectedDetail))]
    private void CopySelectedDetail()
    {
        if (SelectedDetail is null)
        {
            return;
        }

        CopyTextToClipboard(SelectedDetail.ToClipboardText());
        AddLog("复制", "已复制选中的异常明细。");
    }

    private bool CanExplainSelectedDetail() =>
        SelectedDetail is not null && !IsExplainingSelectedDetail;

    [RelayCommand(CanExecute = nameof(CanExplainSelectedDetail))]
    private async Task ExplainSelectedDetailAsync()
    {
        if (SelectedDetail is not { } detail)
        {
            return;
        }

        IsExplainingSelectedDetail = true;
        DetailExplanationStatus.Run("正在生成智能解读…");
        LlmDetailExplanationText = "正在生成智能解读...";
        try
        {
            var response = await _llmAssistant.ExplainDetailAsync(this, detail.ToClipboardText());
            if (ReferenceEquals(SelectedDetail, detail))
            {
                LlmDetailExplanationText = string.IsNullOrWhiteSpace(response)
                    ? "智能助手已响应，但未返回可显示的解读。"
                    : response;
                if (string.IsNullOrWhiteSpace(response))
                {
                    DetailExplanationStatus.Fail("智能助手未返回可解读内容");
                }
                else
                {
                    DetailExplanationStatus.Succeed("智能解读已完成");
                }
            }
            AddLog("智能助手", "已生成选中异常明细解读。");
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException
                                   or JsonException)
        {
            DetailExplanationStatus.Fail("智能解读失败");
            LlmDetailExplanationText = $"智能解读失败: {ex.Message}";
            AddLog("智能助手提醒", $"异常明细解读失败: {ex.Message}");
        }
        catch (Exception ex)
        {
            // A stale "正在生成..." label reads as a hung feature, so any
            // other failure has to terminate the state as well.
            DetailExplanationStatus.Fail("智能解读失败");
            LlmDetailExplanationText = $"智能解读失败: {ex.Message}";
            AddLog("智能助手提醒", $"异常明细解读失败: {ex.Message}");
        }
        finally
        {
            IsExplainingSelectedDetail = false;
        }
    }

    private bool CanOpenSelectedDetailSource() =>
        SelectedDetail is not null && File.Exists(ResolveSelectedDetailSourcePath());

    [RelayCommand(CanExecute = nameof(CanOpenSelectedDetailSource))]
    private void OpenSelectedDetailSource()
    {
        var path = ResolveSelectedDetailSourcePath();
        if (!File.Exists(path))
        {
            return;
        }

        OpenContainingFolder(path);
        AddLog("定位", "已打开选中异常的源文件位置。");
    }

    private bool CanCopySelectedDetailSourcePath() =>
        SelectedDetail is not null && !string.IsNullOrWhiteSpace(ResolveSelectedDetailSourcePath());

    [RelayCommand(CanExecute = nameof(CanCopySelectedDetailSourcePath))]
    private void CopySelectedDetailSourcePath()
    {
        var path = ResolveSelectedDetailSourcePath();
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        CopyTextToClipboard(path);
        AddLog("复制", "已复制源文件位置。");
    }

    private string ResolveSelectedDetailSourcePath()
    {
        if (SelectedDetail is not { } detail)
        {
            return "";
        }

        return ResolveDetailSourcePath(detail);
    }

    private string ResolveDetailSourcePath(ReportDetailPreview detail)
    {
        var rawPath = !string.IsNullOrWhiteSpace(detail.RelativePath)
            ? detail.RelativePath
            : detail.SourceFile;
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return "";
        }

        if (Path.IsPathRooted(rawPath))
        {
            return "";
        }

        var inputRoot = SelectedReport?.InputDirectory ?? InputDirectory;
        if (string.IsNullOrWhiteSpace(inputRoot))
        {
            return "";
        }

        try
        {
            var rootFullPath = Path.GetFullPath(inputRoot);
            var candidatePath = Path.GetFullPath(Path.Combine(rootFullPath, rawPath));
            var normalizedRoot = rootFullPath.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return candidatePath.StartsWith(normalizedRoot, StringComparison.OrdinalIgnoreCase)
                ? candidatePath
                : "";
        }
        catch (Exception ex) when (ex is ArgumentException
                                   or NotSupportedException
                                   or PathTooLongException)
        {
            return "";
        }
    }

    private bool CanCopyFilteredDetails() => WorkbenchFilteredDetailPreview.Any();

    [RelayCommand(CanExecute = nameof(CanCopyFilteredDetails))]
    private void CopyFilteredDetails()
    {
        var rows = WorkbenchFilteredDetailPreview.ToList();
        if (rows.Count == 0)
        {
            return;
        }

        CopyTextToClipboard(_detailPreview.BuildExportText(rows));
        // The table only receives the first DetailPreviewTransferLimit rows, so
        // say so when the export is a preview rather than the full result.
        var total = WorkbenchDetailPreviewTotalCount;
        AddLog("复制", total > rows.Count
            ? $"已复制前 {rows.Count} 条异常明细（共 {total} 条，完整数据见 Excel 报告）。"
            : $"已复制 {rows.Count} 条异常明细。");
    }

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
