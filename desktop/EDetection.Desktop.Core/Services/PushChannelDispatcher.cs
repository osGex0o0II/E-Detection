using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public enum PushChannelOutcome
{
    Sent,

    Failed,

    Skipped,

    NotAttempted,
}

public sealed record PushChannelResult(
    string Id,
    string Name,
    string Provider,
    PushChannelOutcome Outcome,
    int? StatusCode,
    string? Error);

public sealed record PushChannelDispatchResult(IReadOnlyList<PushChannelResult> Channels)
{
    public bool AnySent => Channels.Any(static channel => channel.Outcome == PushChannelOutcome.Sent);

    public bool AnyFailed => Channels.Any(static channel => channel.Outcome == PushChannelOutcome.Failed);
}

/// <summary>
/// Applies the configured ordering policy across multiple push channels.  The
/// dispatcher owns no HTTP details; it isolates failures, enforces the per
/// channel and total time budgets and reports one deterministic result per
/// configured channel.
/// </summary>
public sealed class PushChannelDispatcher
{
    public static readonly TimeSpan DefaultChannelTimeout = TimeSpan.FromSeconds(8);

    public static readonly TimeSpan DefaultTotalBudget = TimeSpan.FromSeconds(20);

    private readonly NtfyNotificationService _ntfy;
    private readonly BarkNotificationService _bark;
    private readonly TimeSpan _channelTimeout;
    private readonly TimeSpan _totalBudget;

    public PushChannelDispatcher(
        NtfyNotificationService ntfy,
        BarkNotificationService bark,
        TimeSpan? channelTimeout = null,
        TimeSpan? totalBudget = null)
    {
        _ntfy = ntfy;
        _bark = bark;
        _channelTimeout = channelTimeout ?? DefaultChannelTimeout;
        _totalBudget = totalBudget ?? DefaultTotalBudget;
    }

    public async Task<PushChannelDispatchResult> SendAsync(
        DesktopNotificationRequest request,
        IReadOnlyList<PushChannelSettings> channels,
        string policy,
        CancellationToken cancellationToken = default)
    {
        if (channels.Count == 0)
        {
            return new PushChannelDispatchResult([]);
        }

        var normalizedPolicy = PushChannelPolicy.NormalizePolicy(policy);
        using var budget = new CancellationTokenSource(_totalBudget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            budget.Token);

        if (normalizedPolicy == PushChannelPolicy.All)
        {
            var tasks = channels
                .Select(channel => SendToChannelCoreAsync(
                    request,
                    channel,
                    linked.Token))
                .ToArray();
            var results = await Task.WhenAll(tasks).ConfigureAwait(false);
            return new PushChannelDispatchResult(results);
        }

        var sequential = new PushChannelResult[channels.Count];
        var stop = false;
        for (var index = 0; index < channels.Count; index++)
        {
            if (stop)
            {
                sequential[index] = NotAttempted(channels[index]);
                continue;
            }

            var result = await SendToChannelCoreAsync(
                request,
                channels[index],
                linked.Token).ConfigureAwait(false);
            sequential[index] = result;

            stop = normalizedPolicy switch
            {
                PushChannelPolicy.StopOnSuccess => result.Outcome == PushChannelOutcome.Sent,
                PushChannelPolicy.StopOnFailure => result.Outcome == PushChannelOutcome.Failed,
                _ => false,
            };
        }

        return new PushChannelDispatchResult(sequential);
    }

    /// <summary>
    /// Test-send entry point: bypasses the ordering policy and addresses one
    /// channel.  Configuration and enablement still apply.
    /// </summary>
    public async Task<PushChannelResult> SendToChannelAsync(
        DesktopNotificationRequest request,
        PushChannelSettings channel,
        CancellationToken cancellationToken = default)
    {
        using var budget = new CancellationTokenSource(_totalBudget);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            budget.Token);
        return await SendToChannelCoreAsync(request, channel, linked.Token)
            .ConfigureAwait(false);
    }

    private async Task<PushChannelResult> SendToChannelCoreAsync(
        DesktopNotificationRequest request,
        PushChannelSettings channel,
        CancellationToken totalToken)
    {
        if (!channel.Enabled)
        {
            return Skipped(channel);
        }

        if (!PushChannelProviders.IsSupported(channel.Provider))
        {
            return Failed(
                channel,
                null,
                "不支持的推送渠道类型，已跳过发送。");
        }

        using var channelTimeout = CancellationTokenSource.CreateLinkedTokenSource(totalToken);
        channelTimeout.CancelAfter(_channelTimeout);
        try
        {
            var result = string.Equals(
                channel.Provider,
                PushChannelProviders.Ntfy,
                StringComparison.OrdinalIgnoreCase)
                ? await _ntfy.TrySendChannelAsync(
                    request,
                    channel,
                    channelTimeout.Token).ConfigureAwait(false)
                : await _bark.TrySendChannelAsync(
                    request,
                    channel,
                    channelTimeout.Token).ConfigureAwait(false);

            return result.Sent
                ? new PushChannelResult(
                    channel.Id,
                    DisplayName(channel),
                    channel.Provider,
                    PushChannelOutcome.Sent,
                    result.StatusCode,
                    null)
                : Failed(
                    channel,
                    result.StatusCode,
                    string.IsNullOrWhiteSpace(result.ErrorMessage)
                        ? "推送失败。"
                        : DiagnosticsRedactor.Redact(result.ErrorMessage));
        }
        catch (OperationCanceledException)
        {
            return Failed(channel, null, "推送超时或已取消。");
        }
        catch (Exception ex)
        {
            return Failed(
                channel,
                null,
                DiagnosticsRedactor.Redact(ex.Message));
        }
    }

    private static PushChannelResult Skipped(PushChannelSettings channel) =>
        new(
            channel.Id,
            DisplayName(channel),
            channel.Provider,
            PushChannelOutcome.Skipped,
            null,
            null);

    private static PushChannelResult NotAttempted(PushChannelSettings channel) =>
        new(
            channel.Id,
            DisplayName(channel),
            channel.Provider,
            PushChannelOutcome.NotAttempted,
            null,
            null);

    private static PushChannelResult Failed(
        PushChannelSettings channel,
        int? statusCode,
        string error) =>
        new(
            channel.Id,
            DisplayName(channel),
            channel.Provider,
            PushChannelOutcome.Failed,
            statusCode,
            error);

    private static string DisplayName(PushChannelSettings channel) =>
        string.IsNullOrWhiteSpace(channel.Name)
            ? PushChannelPolicy.GetDefaultName(channel.Provider)
            : channel.Name.Trim();
}
