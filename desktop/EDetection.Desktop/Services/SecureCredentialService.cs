using EDetection.Desktop.Models;
using Windows.Security.Credentials;

namespace EDetection.Desktop.Services;

public sealed class SecureCredentialService : IAppCredentialStore
{
    private const string ResourcePrefix = "E-Detection.Desktop";
    private const string LlmApiKeyResource = $"{ResourcePrefix}.LLM.ApiKey";
    private const string NtfyTokenResource = $"{ResourcePrefix}.Ntfy.Token";
    private const string BarkDeviceKeyResource = $"{ResourcePrefix}.Bark.DeviceKey";
    private const string PushChannelResourcePrefix = $"{ResourcePrefix}.PushChannel.";
    private const string DefaultUserName = "default";

    private readonly PasswordVault _vault = new();

    public string LlmApiKeyStatusText => BuildStatusText(LlmApiKeyResource, "访问密钥");

    public string NtfyTokenStatusText => BuildStatusText(NtfyTokenResource, "ntfy 访问密钥");

    public string BarkDeviceKeyStatusText => BuildStatusText(BarkDeviceKeyResource, "Bark 设备密钥");

    public bool HasLlmApiKey => HasSecret(LlmApiKeyResource);

    public bool HasNtfyToken => HasSecret(NtfyTokenResource);

    public bool HasBarkDeviceKey => HasSecret(BarkDeviceKeyResource);

    public void SaveLlmApiKey(string secret) => SaveSecret(LlmApiKeyResource, secret);

    public void SaveNtfyToken(string secret) => SaveSecret(NtfyTokenResource, secret);

    public void SaveBarkDeviceKey(string secret) => SaveSecret(BarkDeviceKeyResource, secret);

    public void ClearLlmApiKey() => ClearSecret(LlmApiKeyResource);

    public void ClearNtfyToken() => ClearSecret(NtfyTokenResource);

    public void ClearBarkDeviceKey() => ClearSecret(BarkDeviceKeyResource);

    public string GetLlmApiKey() => GetSecret(LlmApiKeyResource);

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
    /// Bark resources.  The LLM key deliberately survives this cleanup.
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

            try
            {
                _vault.Remove(credential);
            }
            catch
            {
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
            ? $"{label} 已保存到本机安全存储"
            : $"{label} 未保存";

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
        try
        {
            _vault.Remove(_vault.Retrieve(resource, DefaultUserName));
        }
        catch
        {
        }
    }
}
