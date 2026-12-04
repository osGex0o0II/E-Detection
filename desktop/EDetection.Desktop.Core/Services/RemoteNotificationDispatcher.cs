using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed record RemoteNotificationChannelResult(bool Sent, string? ErrorMessage);

public sealed record RemoteNotificationDispatchResult(
    RemoteNotificationChannelResult Ntfy,
    RemoteNotificationChannelResult Bark);

/// <summary>
/// Sends the same notification to every enabled remote channel at once.  A
/// channel that is slow, failing or disabled can neither delay nor abort the
/// other one, and the caller receives one deterministic result per channel.
/// </summary>
public sealed class RemoteNotificationDispatcher(
    NtfyNotificationService ntfy,
    BarkNotificationService bark)
{
    public async Task<RemoteNotificationDispatchResult> SendAsync(
        DesktopNotificationRequest request,
        INtfyNotificationSettings ntfySettings,
        IBarkNotificationSettings barkSettings,
        CancellationToken cancellationToken = default)
    {
        // Both sends start before the first await, so the total wait is the
        // slower channel instead of the sum of both channel timeouts.
        var ntfyTask = TrySendChannelAsync(
            () => ntfy.TrySendAsync(request, ntfySettings, cancellationToken));
        var barkTask = TrySendChannelAsync(
            () => bark.TrySendAsync(request, barkSettings, cancellationToken));
        var results = await Task.WhenAll(ntfyTask, barkTask).ConfigureAwait(false);
        return new RemoteNotificationDispatchResult(results[0], results[1]);
    }

    private static async Task<RemoteNotificationChannelResult> TrySendChannelAsync(
        Func<Task<bool>> send)
    {
        try
        {
            return new RemoteNotificationChannelResult(
                await send().ConfigureAwait(false),
                null);
        }
        catch (Exception ex)
        {
            return new RemoteNotificationChannelResult(false, ex.Message);
        }
    }
}
