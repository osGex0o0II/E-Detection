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
    public static void DeleteChannel(
        IAppCredentialStore store,
        PushChannelSettings channel) =>
        store.ClearPushChannelSecret(channel.Id, PushCredentialSlot.Primary);

    public static void ClearAll(IAppCredentialStore store) =>
        store.ClearAllPushChannelSecrets();
}
