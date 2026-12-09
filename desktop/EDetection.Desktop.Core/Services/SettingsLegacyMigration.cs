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
}
