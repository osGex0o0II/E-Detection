using System.Text.Json;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Migrates the pre-multi-channel ntfy/Bark preferences once.  The presence of
/// the PushChannels member is authoritative: an explicit empty array is the
/// user's final answer and must not be re-migrated.
/// </summary>
public static class PushChannelSettingsMigration
{
    public const string LegacyNtfyId = "legacy-ntfy";

    public const string LegacyBarkId = "legacy-bark";

    public static bool Apply(AppSettings settings, JsonElement root)
    {
        var changed = false;
        if (!root.TryGetProperty(nameof(AppSettings.PushChannels), out _))
        {
            var migrated = BuildLegacyChannels(settings);
            settings.PushChannels = migrated;
            changed = true;
        }
        else
        {
            var sanitized = PushChannelPolicy.Sanitize(settings.PushChannels, out var listChanged);
            if (listChanged
                || !PushChannelPolicy.AreEqual(settings.PushChannels, sanitized))
            {
                changed = true;
            }

            settings.PushChannels = sanitized;
        }

        var policy = PushChannelPolicy.NormalizePolicy(settings.PushPolicy);
        if (!string.Equals(policy, settings.PushPolicy, StringComparison.Ordinal))
        {
            settings.PushPolicy = policy;
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Only non-default legacy values become channels.  A user who never
    /// configured ntfy/Bark gets an empty list instead of two disabled cards.
    /// </summary>
    public static List<PushChannelSettings> BuildLegacyChannels(AppSettings settings)
    {
        var channels = new List<PushChannelSettings>();

        if (IsNtfyConfigured(settings))
        {
            channels.Add(new PushChannelSettings
            {
                Id = LegacyNtfyId,
                Provider = PushChannelProviders.Ntfy,
                Name = PushChannelPolicy.GetDefaultName(PushChannelProviders.Ntfy),
                Enabled = settings.EnableNtfyNotifications,
                ServerUrl = string.IsNullOrWhiteSpace(settings.NtfyServerUrl)
                    ? PushChannelPolicy.GetDefaultServerUrl(PushChannelProviders.Ntfy)
                    : settings.NtfyServerUrl.Trim(),
                Topic = (settings.NtfyTopic ?? "").Trim(),
                PriorityIndex = Math.Clamp(settings.SelectedNtfyPriorityIndex, 0, 4),
                Group = "",
                CredentialSlot = (int)PushCredentialSlot.Primary,
            });
        }

        if (IsBarkConfigured(settings))
        {
            channels.Add(new PushChannelSettings
            {
                Id = LegacyBarkId,
                Provider = PushChannelProviders.Bark,
                Name = PushChannelPolicy.GetDefaultName(PushChannelProviders.Bark),
                Enabled = settings.EnableBarkNotifications,
                ServerUrl = string.IsNullOrWhiteSpace(settings.BarkServerUrl)
                    ? PushChannelPolicy.GetDefaultServerUrl(PushChannelProviders.Bark)
                    : settings.BarkServerUrl.Trim(),
                Topic = "",
                PriorityIndex = 2,
                Group = string.IsNullOrWhiteSpace(settings.BarkGroup)
                    ? "E-Detection"
                    : settings.BarkGroup.Trim(),
                CredentialSlot = (int)PushCredentialSlot.Primary,
            });
        }

        return channels;
    }

    private static bool IsNtfyConfigured(AppSettings settings) =>
        settings.EnableNtfyNotifications
        || !string.IsNullOrWhiteSpace(settings.NtfyTopic)
        || Math.Clamp(settings.SelectedNtfyPriorityIndex, 0, 4) != 2
        || IsNonDefaultServer(
            settings.NtfyServerUrl,
            PushChannelPolicy.GetDefaultServerUrl(PushChannelProviders.Ntfy));

    private static bool IsBarkConfigured(AppSettings settings) =>
        settings.EnableBarkNotifications
        || (!string.IsNullOrWhiteSpace(settings.BarkGroup)
            && !string.Equals(settings.BarkGroup.Trim(), "E-Detection", StringComparison.Ordinal))
        || IsNonDefaultServer(
            settings.BarkServerUrl,
            PushChannelPolicy.GetDefaultServerUrl(PushChannelProviders.Bark));

    private static bool IsNonDefaultServer(string? value, string defaultUrl)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        return !string.Equals(
            value.Trim().TrimEnd('/'),
            defaultUrl.TrimEnd('/'),
            StringComparison.OrdinalIgnoreCase);
    }
}
