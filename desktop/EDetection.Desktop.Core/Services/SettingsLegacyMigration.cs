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
    public const string LegacyUpdateFeedUrl =
        "https://github.com/osGex0o0II/E-Detection-OSS/releases/latest";

    public const string OfficialUpdateFeedUrl =
        "https://github.com/osGex0o0II/E-Detection/releases/latest";

    /// <summary>
    /// Early builds pointed at the old E-Detection-OSS repository.  Rewrite
    /// only that exact persisted value once; a custom feed the user typed is
    /// never touched.
    /// </summary>
    public static bool ApplyOfficialUpdateFeed(AppSettings settings, JsonElement root)
    {
        if (!root.TryGetProperty(nameof(AppSettings.UpdateFeedUrl), out var feed)
            || feed.ValueKind is not JsonValueKind.String)
        {
            return false;
        }

        if (!string.Equals(
                feed.GetString()?.Trim(),
                LegacyUpdateFeedUrl,
                StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        settings.UpdateFeedUrl = OfficialUpdateFeedUrl;
        return true;
    }

    public static bool ApplyUpdateChecks(AppSettings settings, JsonElement root)
    {
        if (root.TryGetProperty(nameof(AppSettings.SelectedUpdateChannelIndex), out _)
            || !root.TryGetProperty("EnableUpdateChecks", out var legacyUpdateChecks)
            || legacyUpdateChecks.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            return false;
        }

        var legacyIndex = legacyUpdateChecks.GetBoolean() ? 0 : 1;
        settings.SelectedUpdateChannelIndex = legacyIndex;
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
