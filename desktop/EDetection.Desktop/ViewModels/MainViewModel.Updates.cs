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

    /// <summary>
    /// Set by the shell.  Hiding to the tray or closing the window cancels
    /// the token so an in-flight manual check or download cannot continue
    /// against an invisible XamlRoot.
    /// </summary>
    public Func<CancellationToken>? UpdateCancellationTokenProvider { get; set; }

    /// <summary>
    /// Set by the shell.  A hidden or minimized window cannot host the update
    /// ContentDialog; the manual check keeps the result in the status row
    /// instead of opening an invisible modal.
    /// </summary>
    public Func<bool>? IsUpdatePromptAvailable { get; set; }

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

        var cancellationToken = UpdateCancellationTokenProvider?.Invoke()
            ?? CancellationToken.None;
        try
        {
            var attempt = await CheckLatestMetadataAsync(
                automatic: false,
                cancellationToken);
            if (attempt.Result is not { IsUpdateAvailable: true } result)
            {
                if (attempt.Canceled)
                {
                    UpdateCheckStatus.Reset("检查已取消。");
                    AddLog("更新", "检查更新已取消。");
                }

                return;
            }

            if (IsUpdatePromptAvailable is { } canShowPrompt
                && !canShowPrompt())
            {
                UpdateCheckStatus.Reset(
                    $"发现新版本 {result.LatestVersion}，请打开窗口后重新检查。");
                AddLog(
                    "更新",
                    $"发现新版本 {result.LatestVersion}；窗口不可见，未显示更新确认。");
                return;
            }

            if (ConfirmUpdateDownloadAsync is not { } confirm
                || !await confirm(result))
            {
                return;
            }

            await DownloadUpdateAsync(result, cancellationToken);
        }
        finally
        {
            IsCheckingForUpdates = false;
        }
    }

    /// <summary>
    /// Runs the automatic attempt and returns its classified outcome.  No
    /// modal dialog, no installer, and no download can be started from this
    /// path.
    /// </summary>
    public async Task<UpdateCheckAttemptOutcome> RunAutomaticUpdateCheckAsync(
        CancellationToken cancellationToken)
    {
        if (!AutomaticUpdateChecksEnabled)
        {
            return UpdateCheckAttemptOutcome.Canceled;
        }

        if (IsCheckingForUpdates || IsRunning)
        {
            return UpdateCheckAttemptOutcome.Busy;
        }

        var attempt = await CheckLatestMetadataAsync(
            automatic: true,
            cancellationToken);
        if (attempt.Canceled)
        {
            return UpdateCheckAttemptOutcome.Canceled;
        }

        if (attempt.Busy)
        {
            return UpdateCheckAttemptOutcome.Busy;
        }

        if (attempt.Result is null)
        {
            return UpdateCheckAttemptOutcome.Failure;
        }

        // A run may have started while the request was in flight; the next
        // automatic attempt should wait rather than count as a full interval.
        return IsRunning
            ? UpdateCheckAttemptOutcome.Busy
            : UpdateCheckAttemptOutcome.Success;
    }

    private async Task<MetadataCheckAttempt> CheckLatestMetadataAsync(
        bool automatic,
        CancellationToken cancellationToken)
    {
        try
        {
            if (!await _updateCheckGate.WaitAsync(0, cancellationToken))
            {
                return MetadataCheckAttempt.CreateBusy();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return MetadataCheckAttempt.CreateCanceled();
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

            return MetadataCheckAttempt.Success(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return MetadataCheckAttempt.CreateCanceled();
        }
        catch (UpdateCheckException ex)
        {
            if (!automatic)
            {
                UpdateCheckStatus.Fail("检查更新失败，请稍后重试或检查网络。");
            }

            AddLog("更新提醒", $"检查更新失败: {ex.Message}");
            return MetadataCheckAttempt.CreateFailure();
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
                UpdateCheckStatus.Fail("检查更新失败，网络不可用。请稍后重试或检查网络。");
            }

            AddLog("更新提醒", $"检查更新失败: {ex.Message}");
            return MetadataCheckAttempt.CreateFailure();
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

    private async Task DownloadUpdateAsync(
        UpdateCheckResult result,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            UpdateCheckStatus.Reset("更新已取消。");
            return;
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
            return;
        }

        IReadOnlyList<UpdateDownloadSource> sources;
        try
        {
            sources = await _updateSources.SelectDownloadSourcesAsync(
                result,
                cancellationToken: cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            UpdateCheckStatus.Reset("更新已取消。");
            AddLog("更新", $"已取消下载 {result.LatestVersion}。");
            return;
        }

        if (cancellationToken.IsCancellationRequested)
        {
            UpdateCheckStatus.Reset("更新已取消。");
            AddLog("更新", $"已取消下载 {result.LatestVersion}。");
            return;
        }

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
            progress: progress,
            cancellationToken: cancellationToken);
        if (download.FailureKind == UpdateDownloadFailureKind.Canceled
            || cancellationToken.IsCancellationRequested)
        {
            // A hide/close cancellation is not a download failure and must
            // not open the release page.
            UpdateCheckStatus.Reset("更新已取消。");
            AddLog("更新", $"已取消下载 {result.LatestVersion}。");
            return;
        }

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

    private readonly record struct MetadataCheckAttempt(
        UpdateCheckResult? Result,
        bool Busy,
        bool Canceled)
    {
        public static MetadataCheckAttempt Success(UpdateCheckResult result) =>
            new(result, Busy: false, Canceled: false);

        public static MetadataCheckAttempt CreateFailure() =>
            new(null, Busy: false, Canceled: false);

        public static MetadataCheckAttempt CreateBusy() =>
            new(null, Busy: true, Canceled: false);

        public static MetadataCheckAttempt CreateCanceled() =>
            new(null, Busy: false, Canceled: true);
    }
}
