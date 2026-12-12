using System.Text.Json;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Reads preferences that older settings files wrote but current releases no
/// longer persist.  Migration stays separate from JSON serialization so the
/// legacy members can be ignored on write without losing the one-time upgrade.
/// </summary>
public static class SettingsLegacyMigration
{
    /// <summary>
    /// The update surface now has a single manual action.  Older files may
    /// still contain a custom feed, a channel index or the pre-channel
    /// <c>EnableUpdateChecks</c> flag.  The feed and channel values no longer
    /// influence a check or download; <c>EnableUpdateChecks=false</c> is
    /// migrated once to disable the new automatic-check preference.  Their
    /// presence requests one rewrite so the next save drops them without
    /// changing <see cref="SettingsService.CurrentSettingsVersion"/>.
    /// </summary>
    public static bool HasLegacyUpdateSettings(JsonElement root) =>
        root.TryGetProperty("EnableUpdateChecks", out _)
        || root.TryGetProperty("SelectedUpdateChannelIndex", out _)
        || root.TryGetProperty("UpdateFeedUrl", out _);

    /// <summary>
    /// The old background check switch is replaced by an explicit automatic
    /// check preference.  A stored <c>false</c> must stay off; <c>true</c> is
    /// the new default.  A file that already has the new property keeps it.
    /// </summary>
    public static bool ApplyLegacyUpdateChecks(AppSettings settings, JsonElement root)
    {
        if (root.TryGetProperty(nameof(AppSettings.AutomaticUpdateChecksEnabled), out _)
            || !root.TryGetProperty("EnableUpdateChecks", out var legacy)
            || legacy.ValueKind is not JsonValueKind.True and not JsonValueKind.False)
        {
            return false;
        }

        if (legacy.ValueKind == JsonValueKind.False)
        {
            settings.AutomaticUpdateChecksEnabled = false;
        }

        return true;
    }

    /// <summary>
    /// Settings files written before the material name existed only carry the
    /// three-value index.  Rewrite it once; a file that already has the
    /// material name keeps that authoritative value.
    /// </summary>
    public static bool ApplyBackdropMaterial(AppSettings settings, JsonElement root)
    {
        if (root.TryGetProperty(nameof(AppSettings.SelectedBackdropMaterial), out _)
            || !root.TryGetProperty(nameof(AppSettings.SelectedBackdropIndex), out var legacyIndex)
            || !legacyIndex.TryGetInt32(out var index))
        {
            return false;
        }

        settings.SelectedBackdropMaterial = BackdropSupportPolicy.FromLegacyIndex(index);
        return true;
    }
}
