using EDetection.Desktop.Models;
using Windows.Security.Credentials;

namespace EDetection.Desktop.Services;

public sealed class SecureCredentialService : IAppCredentialStore
{
    private const string ResourcePrefix = "E-Detection.Desktop";
    private const string NtfyTokenResource = $"{ResourcePrefix}.Ntfy.Token";
    private const string BarkDeviceKeyResource = $"{ResourcePrefix}.Bark.DeviceKey";
    private const string PushChannelResourcePrefix = $"{ResourcePrefix}.PushChannel.";
    private const string DefaultUserName = "default";

    private readonly PasswordVault _vault = new();
    private readonly LlmCredentialStore _llmCredentials;

    public SecureCredentialService()
    {
        _llmCredentials = new LlmCredentialStore(new PasswordVaultLlmCredentialVault(_vault));
    }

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

    public bool HasAnySavedSecret() => _llmCredentials.HasAnySavedSecret();

    public void ClearAllSavedSecrets() => _llmCredentials.ClearAllSavedSecrets();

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
        List<PasswordCredential> credentials;
        try
        {
            credentials = _vault.RetrieveAll().ToList();
        }
        catch
        {
            return;
        }

        foreach (var credential in credentials)
        {
            if (!IsPushChannelResource(credential.Resource))
            {
                continue;
            }

            RemoveCredentialWithRetry(credential);
            if (HasSecret(credential.Resource))
            {
                StartupDiagnostics.Write(
                    $"Push-channel credential cleanup could not remove resource '{credential.Resource}'; it may remain in Windows Credential Locker.");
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
        // Migrated channels address the original vault entries directly, so a
        // user who already saved a token keeps it after upgrading.
        if (string.Equals(channelId, "legacy-ntfy", StringComparison.Ordinal))
        {
            return NtfyTokenResource;
        }

        if (string.Equals(channelId, "legacy-bark", StringComparison.Ordinal))
        {
            return BarkDeviceKeyResource;
        }

        // Channel ids come from generated GUIDs or explicit settings values;
        // keep the resource path stable and alphanumeric so PasswordVault
        // cannot reject it.  Primary is the only slot today, but the suffix
        // documents the resource shape if another slot is added.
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
            ? $"{label} 已保存到 Windows 凭据管理器"
            : $"{label} 尚未保存";

    private bool HasSecret(string resource)
    {
        try
        {
            _vault.Retrieve(resource, DefaultUserName);
            return true;
        }
        catch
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

        ClearSecret(resource);
        _vault.Add(new PasswordCredential(resource, DefaultUserName, secret));
    }

    private string GetSecret(string resource)
    {
        try
        {
            var credential = _vault.Retrieve(resource, DefaultUserName);
            credential.RetrievePassword();
            return credential.Password;
        }
        catch
        {
            return "";
        }
    }

    private void ClearSecret(string resource)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (!HasSecret(resource))
            {
                return;
            }

            try
            {
                _vault.Remove(_vault.Retrieve(resource, DefaultUserName));
            }
            catch
            {
                // A missing entry is success; a transient vault failure is
                // retried below.  Never swallow the final failure silently.
            }

            if (!HasSecret(resource))
            {
                return;
            }
        }

        StartupDiagnostics.Write(
            $"Credential cleanup could not remove resource '{resource}'; it may remain in Windows Credential Locker.");
    }

    private void RemoveCredentialWithRetry(PasswordCredential credential)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                _vault.Remove(credential);
                return;
            }
            catch
            {
                if (!HasSecret(credential.Resource))
                {
                    return;
                }

                try
                {
                    credential = _vault.Retrieve(credential.Resource, credential.UserName);
                }
                catch
                {
                    return;
                }
            }
        }
    }

    private sealed class PasswordVaultLlmCredentialVault(PasswordVault vault) : ILlmCredentialVault
    {
        public IReadOnlyList<string> EnumerateResources()
        {
            try
            {
                return vault.RetrieveAll()
                    .Select(credential => credential.Resource)
                    .Distinct(StringComparer.Ordinal)
                    .ToArray();
            }
            catch
            {
                return [];
            }
        }

        public string Get(string resource)
        {
            try
            {
                var credential = vault.Retrieve(resource, DefaultUserName);
                credential.RetrievePassword();
                return credential.Password;
            }
            catch
            {
                return "";
            }
        }

        public bool Has(string resource)
        {
            try
            {
                vault.Retrieve(resource, DefaultUserName);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void Save(string resource, string secret)
        {
            Remove(resource);
            vault.Add(new PasswordCredential(resource, DefaultUserName, secret));
        }

        public void Remove(string resource)
        {
            try
            {
                vault.Remove(vault.Retrieve(resource, DefaultUserName));
            }
            catch
            {
                // Missing entries are already removed; core retries verified
                // failures with the readable-state check.
            }
        }
    }
}
