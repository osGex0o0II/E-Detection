using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    public const string ProjectHomeUrl = "https://github.com/osGex0o0II/E-Detection";

    private static readonly TimeSpan ConnectivityProbeTimeout = TimeSpan.FromSeconds(5);

    private readonly ConnectivityProbeService _connectivityProbe = new();

    [ObservableProperty]
    public partial bool IsCheckingConnectivity { get; set; }

    private bool CanCheckConnectivity() => !IsCheckingConnectivity;

    partial void OnIsCheckingConnectivityChanged(bool value) =>
        CheckConnectivityCommand.NotifyCanExecuteChanged();

    /// <summary>
    /// Probes the poetry service and GitHub in parallel.  Each result owns its
    /// own status row, so one unavailable endpoint never hides the other
    /// result.  No URL, credential or response body reaches the log.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCheckConnectivity))]
    private async Task CheckConnectivityAsync()
    {
        if (IsCheckingConnectivity)
        {
            return;
        }

        IsCheckingConnectivity = true;
        PoetryConnectivityStatus.Run("正在检测…");
        GitHubConnectivityStatus.Run("正在检测…");
        using var cancellation = new CancellationTokenSource(ConnectivityProbeTimeout);
        try
        {
            await Task.WhenAll(
                ProbePoetryConnectivityAsync(cancellation.Token),
                ProbeGitHubConnectivityAsync(cancellation.Token));
        }
        catch (Exception)
        {
            // Both probes contain their own failure handling.  This guard only
            // covers an unexpected host failure and still resolves both rows.
            PoetryConnectivityStatus.Fail("诗词服务连接失败");
            GitHubConnectivityStatus.Fail("GitHub 连接失败");
            AddLog("连接检测", "连接检测未能完成。");
        }
        finally
        {
            IsCheckingConnectivity = false;
        }
    }

    private async Task ProbePoetryConnectivityAsync(CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        try
        {
            var outcome = await _poetryStatus.GetRandomOutcomeAsync(
                PoetryServiceUrl,
                SelectedPoetryLanguageIndex,
                SelectedPoetryGenre,
                cancellationToken: cancellationToken);
            stopwatch.Stop();
            if (outcome.Succeeded)
            {
                PoetryConnectivityStatus.Succeed(
                    $"诗词服务连接正常 · {stopwatch.ElapsedMilliseconds} ms");
                return;
            }

            PoetryConnectivityStatus.Fail("诗词服务连接失败");
            var reason = outcome.StatusCode is { } statusCode
                ? $"HTTP {(int)statusCode}"
                : "无有效响应";
            AddLog("连接检测", $"诗词服务检测失败（{reason}）。");
        }
        catch (Exception)
        {
            stopwatch.Stop();
            PoetryConnectivityStatus.Fail("诗词服务连接失败");
            AddLog("连接检测", "诗词服务检测异常。");
        }
    }

    private async Task ProbeGitHubConnectivityAsync(CancellationToken cancellationToken)
    {
        var result = await _connectivityProbe.ProbeAsync(
            ProjectHomeUrl,
            ConnectivityProbeTimeout,
            cancellationToken);
        if (result.Succeeded)
        {
            GitHubConnectivityStatus.Succeed(
                $"GitHub 连接正常 · {result.LatencyMilliseconds ?? 0} ms");
            return;
        }

        GitHubConnectivityStatus.Fail("GitHub 连接失败");
        AddLog(
            "连接检测",
            string.IsNullOrWhiteSpace(result.Detail)
                ? "GitHub 检测失败。"
                : $"GitHub 检测失败（{result.Detail}）。");
    }
}
