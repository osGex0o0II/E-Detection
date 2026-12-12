using System.Text.Json;
using CommunityToolkit.Mvvm.Input;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
{
    private readonly SemaphoreSlim _updateCheckGate = new(1, 1);
    private string _lastNotifiedUpdateVersion = "";
    private DateTimeOffset? _lastNotifiedUpdateUtc;

    /// <summary>
    /// Requests the one-shot automatic timer to be restarted with the given
    /// delay; null stops it.  The window owns the timer because only the UI
    /// thread has a DispatcherQueue.
    /// </summary>
    public event Action<TimeSpan?>? UpdateCheckScheduleRequested;

    /// <summary>
    /// Set by the shell.  A manual check must show this confirmation before a
    /// download or a release-page redirect can happen.
    /// </summary>
    public Func<UpdateCheckResult, Task<bool>>? ConfirmUpdateDownloadAsync { get; set; }

    partial void OnAutomaticUpdateChecksEnabledChanged(bool value)
    {
        if (!_settingsLoaded)
        {
            return;
        }

        SavePreferenceSettings();
        ReplanAutomaticUpdateChecks();
    }

    partial void OnSelectedUpdateCheckIntervalIndexChanged(int value)
    {
        if (!_settingsLoaded)
        {
            return;
        }

        SavePreferenceSettings();
        if (AutomaticUpdateChecksEnabled)
        {
            ReplanAutomaticUpdateChecks();
        }
    }

    public void ReplanAutomaticUpdateChecks()
    {
        if (!AutomaticUpdateChecksEnabled)
        {
            UpdateCheckScheduleRequested?.Invoke(null);
            return;
        }

        var interval = UpdateCheckSchedulePolicy.GetInterval(
            SelectedUpdateCheckIntervalIndex);
        UpdateCheckScheduleRequested?.Invoke(
            LastUpdateCheckUtc is { } lastCheck
                ? UpdateCheckSchedulePolicy.ResolveAfterManualCheck(
                    lastCheck,
                    DateTimeOffset.UtcNow,
                    SelectedUpdateCheckIntervalIndex)
                : interval);
    }

    private bool CanCheckForUpdates() => !IsCheckingForUpdates;

    [RelayCommand(CanExecute = nameof(CanCheckForUpdates))]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingForUpdates)
        {
            return;
        }

        try
        {
            var result = await CheckLatestMetadataAsync(
                automatic: false,
                CancellationToken.None);
            if (result is null || !result.IsUpdateAvailable)
            {
                return;
            }

            if (ConfirmUpdateDownloadAsync is not { } confirm
                || !await confirm(result))
            {
                return;
            }

            await DownloadUpdateAsync(result);
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    /// <summary>
    /// Runs the automatic attempt and returns the delay the window timer must
    /// use next.  No modal dialog, no installer, and no download can be started
    /// from this path.
    /// </summary>
    public async Task<TimeSpan> RunAutomaticUpdateCheckAsync(
        CancellationToken cancellationToken)
    {
        if (!AutomaticUpdateChecksEnabled)
        {
            return Timeout.InfiniteTimeSpan;
        }

        if (IsCheckingForUpdates || IsRunning)
        {
            return UpdateCheckSchedulePolicy.BusyDelay;
        }

        var result = await CheckLatestMetadataAsync(
            automatic: true,
            cancellationToken);

        return result is null
            ? UpdateCheckSchedulePolicy.FailureRetryDelay
            : UpdateCheckSchedulePolicy.ResolveAfterAttempt(
                succeeded: true,
                detectionRunning: IsRunning,
                selectedIntervalIndex: SelectedUpdateCheckIntervalIndex);
    }

    private async Task<UpdateCheckResult?> CheckLatestMetadataAsync(
        bool automatic,
        CancellationToken cancellationToken)
    {
        if (!await _updateCheckGate.WaitAsync(0, cancellationToken))
        {
            return null;
        }

        IsCheckingForUpdates = true;
        if (!automatic)
        {
            UpdateCheckStatus.Run("正在检查更新…");
        }

        try
        {
            var currentVersion = new AppInfoService()
                .GetInfo(typeof(MainViewModel).Assembly)
                .Version;
            var result = await _updateCheck.CheckLatestAsync(
                currentVersion,
                handler: null,
                cancellationToken);

            LastUpdateCheckUtc = DateTimeOffset.UtcNow;
            LastUpdateCheckVersion = result.LatestVersion;
            SavePreferenceSettings();
            if (automatic)
            {
                ApplyAutomaticUpdateResult(result);
            }
            else
            {
                ReplanAutomaticUpdateChecks();
                if (result.IsUpdateAvailable)
                {
                    UpdateCheckStatus.Succeed(
                        $"发现新版本 {result.LatestVersion} · {UpdatePresentation.FormatInstallerSize(result.InstallerSize)}");
                }
                else
                {
                    var notice = result.Notice;
                    UpdateCheckStatus.Succeed(
                        $"已是最新版本 {AppInfoService.FormatProductVersion(currentVersion)}");
                    AddLog(
                        "更新",
                        string.IsNullOrWhiteSpace(notice)
                            ? $"已是最新版本 {AppInfoService.FormatProductVersion(currentVersion)}"
                            : $"已是最新版本 {AppInfoService.FormatProductVersion(currentVersion)}。{notice}");
                }
            }

            return result;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (UpdateCheckException ex)
        {
            if (!automatic)
            {
                UpdateCheckStatus.Fail("检查更新失败，请稍后重试或打开发布页面。");
            }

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
            if (!automatic)
            {
                UpdateCheckStatus.Fail("检查更新失败，网络不可用。请稍后重试或打开发布页面。");
            }

            AddLog("更新提醒", $"检查更新失败: {ex.Message}");
            return null;
        }
        finally
        {
            if (automatic)
            {
                IsCheckingForUpdates = false;
            }

            _updateCheckGate.Release();
        }
    }

    private void ApplyAutomaticUpdateResult(UpdateCheckResult result)
    {
        if (!result.IsUpdateAvailable)
        {
            AddLog("更新", "自动检查：已是最新版本。");
            return;
        }

        var sizeText = UpdatePresentation.FormatInstallerSize(result.InstallerSize);
        UpdateCheckStatus.Reset($"发现新版本 {result.LatestVersion} · {sizeText}");
        AddLog(
            "更新",
            $"自动检查发现新版本 {result.LatestVersion}（{sizeText}），等待手动更新。");

        if (!EnableDesktopNotifications
            || string.Equals(
                _lastNotifiedUpdateVersion,
                result.LatestVersion,
                StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var notes = UpdatePresentation.SummarizeReleaseNotes(result.ReleaseNotes);
        var message = $"{sizeText} · {(string.IsNullOrWhiteSpace(notes) ? "打开发布页查看更新内容" : notes)}";
        _lastNotifiedUpdateVersion = result.LatestVersion;
        _lastNotifiedUpdateUtc = DateTimeOffset.UtcNow;
        SavePreferenceSettings();
        DesktopNotificationRequested?.Invoke(
            this,
            new DesktopNotificationRequest(
                DesktopNotificationKind.Update,
                $"发现新版本 {result.LatestVersion}",
                message,
                ActionUrl: ResolveReleasePageUrl(result),
                ForwardToRemoteNotifications: false));
    }

    private async Task DownloadUpdateAsync(UpdateCheckResult result)
    {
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
            return;
        }

        var sources = await _updateSources.SelectDownloadSourcesAsync(result);
        if (sources.Count == 0)
        {
            UpdateCheckStatus.Fail("暂时无法下载更新，已打开发布页面。");
            AddLog("更新提醒", "没有可用的安装包下载源。");
            OpenUri(ResolveReleasePageUrl(result));
            return;
        }

        UpdateCheckStatus.Run($"正在下载 {result.LatestVersion}…");
        var lastPercent = -1;
        var progress = new Progress<UpdateDownloadProgress>(value =>
        {
            if (value.TotalBytes is not > 0)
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
            return;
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
    }

    private static string ResolveReleasePageUrl(UpdateCheckResult result) =>
        string.IsNullOrWhiteSpace(result.ReleaseUrl)
            ? UpdateCheckService.OfficialLatestReleaseUrl
            : result.ReleaseUrl;
}
