using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

// The network services used to take MainViewModel directly, which inverted the
// layering: a service depended on the view model that consumed it, and pulled
// the whole WinUI shell in with it.  These interfaces carry only the settings
// each service actually reads, so the services stay in this WinUI-free assembly
// and can be exercised by the headless test project.

public interface INtfyNotificationSettings
{
    bool EnableNtfyNotifications { get; }

    string NtfyServerUrl { get; }

    string NtfyTopic { get; }

    int SelectedNtfyPriorityIndex { get; }
}

public interface IBarkNotificationSettings
{
    bool EnableBarkNotifications { get; }

    string BarkServerUrl { get; }

    string BarkGroup { get; }
}

public interface ILlmAssistantSettings
{
    bool EnableLlmAssistant { get; }

    string LlmEndpoint { get; }

    string LlmModel { get; }
}

// Secrets live in the app-local DPAPI file store in this assembly.  The shell
// facade and tests see only this read/save/clear contract.
//
// Push channel secrets use one vault resource per channel id.  The legacy
// ntfy/Bark resources stay readable so migrated channels keep working without
// copying a secret during the settings migration.  Assistant secrets use one
// resource per service slot so an endpoint switch cannot read the old key.
public interface IAppCredentialStore
{
    string GetNtfyToken();

    string GetBarkDeviceKey();

    string GetLlmApiKey(string slot) => "";

    void SaveLlmApiKey(string slot, string secret)
    {
    }

    void ClearLlmApiKey(string slot)
    {
    }

    bool HasLlmApiKey(string slot) => false;

    void MigrateLegacyLlmApiKey(string slot)
    {
    }

    bool HasAnySavedSecret() => false;

    void ClearAllSavedSecrets()
    {
    }

    string GetPushChannelSecret(string channelId, PushCredentialSlot slot) =>
        channelId switch
        {
            "legacy-ntfy" => GetNtfyToken(),
            "legacy-bark" => GetBarkDeviceKey(),
            _ => "",
        };

    void SavePushChannelSecret(string channelId, PushCredentialSlot slot, string secret)
    {
    }

    void ClearPushChannelSecret(string channelId, PushCredentialSlot slot)
    {
    }

    bool HasPushChannelSecret(string channelId, PushCredentialSlot slot) =>
        !string.IsNullOrEmpty(GetPushChannelSecret(channelId, slot));

    void ClearAllPushChannelSecrets()
    {
    }
}
