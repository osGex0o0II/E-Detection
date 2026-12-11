using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Small, testable credential-maintenance boundary for push channels.  The
/// shell calls this when a channel is deleted, settings are reset or the user
/// clears all secrets, so the "channel gone but vault entry remains" case has
/// one explicit implementation.
/// </summary>
public static class PushChannelCredentialMaintenance
{
    public const int DeleteAttempts = 3;

    /// <summary>
    /// Removes the channel's credential and verifies the vault entry is gone.
    /// A transient Credential Locker failure is retried; the caller gets
    /// <see langword="false"/> when the secret is still readable so it can log
    /// and warn the user instead of claiming a clean deletion.
    /// </summary>
    public static bool DeleteChannel(
        IAppCredentialStore store,
        PushChannelSettings channel)
    {
        for (var attempt = 0; attempt < DeleteAttempts; attempt++)
        {
            store.ClearPushChannelSecret(channel.Id, PushCredentialSlot.Primary);
            if (!store.HasPushChannelSecret(channel.Id, PushCredentialSlot.Primary))
            {
                return true;
            }
        }

        return false;
    }

    public static void ClearAll(IAppCredentialStore store) =>
        store.ClearAllPushChannelSecrets();
}
