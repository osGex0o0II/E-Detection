using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Application credential facade.  Every secret is stored in the app-local
/// DPAPI file (<see cref="FileSecretVault"/>); Windows Credential Locker is no
/// longer used, so uninstalling the app removes the only copy of its secrets.
/// Slot and resource names stay unchanged so existing LLM and push-channel
/// semantics survive the move.
/// </summary>
public sealed class SecureCredentialService : IAppCredentialStore
{
    private const string ResourcePrefix = "E-Detection.Desktop";
    private const string NtfyTokenResource = $"{ResourcePrefix}.Ntfy.Token";
    private const string BarkDeviceKeyResource = $"{ResourcePrefix}.Bark.DeviceKey";
    private const string PushChannelResourcePrefix = $"{ResourcePrefix}.PushChannel.";

    private readonly FileSecretVault _vault;
    private readonly LlmCredentialStore _llmCredentials;

    public SecureCredentialService(FileSecretVault? vault = null)
    {
        _vault = vault ?? new FileSecretVault();
        _llmCredentials = new LlmCredentialStore(_vault);
    }

    public FileSecretVault Vault => _vault;

    public string NtfyTokenStatusText => BuildStatusText(NtfyTokenResource, "ntfy 访问密钥");

    public string BarkDeviceKeyStatusText => BuildStatusText(BarkDeviceKeyResource, "Bark 设备密钥");

    public bool HasNtfyToken => HasSecret(NtfyTokenResource);

    public bool HasBarkDeviceKey => HasSecret(BarkDeviceKeyResource);

    public void SaveNtfyToken(string secret) => SaveSecret(NtfyTokenResource, secret);

    public void SaveBarkDeviceKey(string secret) => SaveSecret(BarkDeviceKeyResource, secret);

    public void ClearNtfyToken() => ClearSecret(NtfyTokenResource);

    public void ClearBarkDeviceKey() => ClearSecret(BarkDeviceKeyResource);

    public string GetLlmApiKey(string slot) => _llmCredentials.Get(slot);

    public void SaveLlmApiKey(string slot, string secret) => _llmCredentials.Save(slot, secret);

    public void ClearLlmApiKey(string slot) => _llmCredentials.Clear(slot);

    public bool HasLlmApiKey(string slot) => _llmCredentials.Has(slot);

    public void MigrateLegacyLlmApiKey(string slot) => _llmCredentials.MigrateLegacy(slot);

    /// <summary>
    /// True when any assistant, push-channel or legacy ntfy/Bark resource is
    /// present.  Enumerating the dictionary also catches entries for channels
    /// that were removed by hand from settings.json.
    /// </summary>
    public bool HasAnySavedSecret()
    {
        if (_llmCredentials.HasAnySavedSecret()
            || HasSecret(NtfyTokenResource)
            || HasSecret(BarkDeviceKeyResource))
        {
            return true;
        }

        try
        {
            return _vault.EnumerateResources().Any(IsPushChannelResource);
        }
        catch (SecretVaultException)
        {
            return false;
        }
    }

    /// <summary>
    /// Deletes the entire app-local secrets file, including assistant keys and
    /// the legacy push resources.  The migration marker is intentionally kept.
    /// </summary>
    public void ClearAllSavedSecrets()
    {
        _vault.ClearAll();
    }

    public string GetNtfyToken() => GetSecret(NtfyTokenResource);

    public string GetBarkDeviceKey() => GetSecret(BarkDeviceKeyResource);

    public string GetPushChannelSecret(string channelId, PushCredentialSlot slot) =>
        GetSecret(ResolvePushChannelResource(channelId, slot));

    public void SavePushChannelSecret(
        string channelId,
        PushCredentialSlot slot,
        string secret) =>
        SaveSecret(ResolvePushChannelResource(channelId, slot), secret);

    public void ClearPushChannelSecret(string channelId, PushCredentialSlot slot) =>
        ClearSecret(ResolvePushChannelResource(channelId, slot));

    public bool HasPushChannelSecret(string channelId, PushCredentialSlot slot) =>
        HasSecret(ResolvePushChannelResource(channelId, slot));

    /// <summary>
    /// Removes every push-channel credential, including the legacy ntfy and
    /// Bark resources.  Assistant credentials deliberately survive cleanup.
    /// </summary>
    public void ClearAllPushChannelSecrets()
    {
        foreach (var resource in _vault.EnumerateResources().Where(IsPushChannelResource))
        {
            _vault.Remove(resource);
            if (HasSecret(resource))
            {
                StartupDiagnostics.Write(
                    $"Push-channel credential cleanup could not remove resource '{resource}'.");
            }
        }
    }

    private static bool IsPushChannelResource(string resource) =>
        resource.StartsWith(PushChannelResourcePrefix, StringComparison.Ordinal)
        || string.Equals(resource, NtfyTokenResource, StringComparison.Ordinal)
        || string.Equals(resource, BarkDeviceKeyResource, StringComparison.Ordinal);

    private static string ResolvePushChannelResource(
        string channelId,
        PushCredentialSlot slot)
    {
        // Migrated channels address the original resource names directly, so a
        // user who already saved a token keeps it after upgrading.
        if (string.Equals(channelId, "legacy-ntfy", StringComparison.Ordinal))
        {
            return NtfyTokenResource;
        }

        if (string.Equals(channelId, "legacy-bark", StringComparison.Ordinal))
        {
            return BarkDeviceKeyResource;
        }

        var safeId = new string((channelId ?? "")
            .Where(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            .Take(64)
            .ToArray());
        if (safeId.Length == 0)
        {
            safeId = "unknown";
        }

        return slot == PushCredentialSlot.Primary
            ? $"{PushChannelResourcePrefix}{safeId}"
            : $"{PushChannelResourcePrefix}{safeId}.{(int)slot}";
    }

    private string BuildStatusText(string resource, string label) =>
        HasSecret(resource)
            ? $"{label} 已保存在本应用"
            : $"{label} 尚未保存";

    private bool HasSecret(string resource)
    {
        try
        {
            return _vault.Has(resource);
        }
        catch (SecretVaultException)
        {
            return false;
        }
    }

    private void SaveSecret(string resource, string secret)
    {
        if (string.IsNullOrWhiteSpace(secret))
        {
            return;
        }

        _vault.Save(resource, secret);
    }

    private string GetSecret(string resource)
    {
        try
        {
            return _vault.Get(resource);
        }
        catch (SecretVaultException)
        {
            return "";
        }
    }

    private void ClearSecret(string resource) => _vault.Remove(resource);
}
