using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

public sealed class SettingsService
{
    public const int CurrentSettingsVersion = SettingsServiceVersion.Current;
    public const string SettingsDirectoryEnvironmentVariable = "EDETECTION_DESKTOP_SETTINGS_DIR";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
    };

    public static readonly string SettingsDirectory = ResolveSettingsDirectory();

    private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "settings.json");

    private string? _lastSerializedSettings;

    public string StorePath => SettingsPath;

    public string StoreStatusText => File.Exists(SettingsPath)
        ? "已保存"
        : "尚未保存";

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(SettingsPath))
            {
                return CreateDefaultSettings();
            }

            var json = File.ReadAllText(SettingsPath);
            using var document = JsonDocument.Parse(json);
            var settings = document.RootElement.Deserialize<AppSettings>() ?? CreateDefaultSettings();
            if (Migrate(settings, document.RootElement))
            {
                Save(settings);
            }

            return settings;
        }
        catch
        {
            return CreateDefaultSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDirectory);
        CleanupStaleTemporaryFiles();
        settings.SettingsVersion = CurrentSettingsVersion;
        var json = JsonSerializer.Serialize(settings, JsonOptions);

        // The preference setters save on every toggle and text commit, and the
        // payload carries the full report history (up to 100 detail rows per
        // report).  Skipping byte-identical writes avoids rewriting tens of
        // kilobytes for changes that did not actually touch persistent state.
        // The file check keeps an externally deleted settings file from being
        // silently left missing.
        if (File.Exists(SettingsPath)
            && string.Equals(json, _lastSerializedSettings, StringComparison.Ordinal))
        {
            return;
        }

        WriteAtomic(SettingsPath, json);
        _lastSerializedSettings = json;
    }

    public AppSettings CreateDefault() => CreateDefaultSettings();

    private static AppSettings CreateDefaultSettings() => new()
    {
        SettingsVersion = CurrentSettingsVersion,
    };

    private static bool Migrate(AppSettings settings, JsonElement root)
    {
        var changed = settings.SettingsVersion != CurrentSettingsVersion;

        if (SettingsLegacyMigration.HasLegacyUpdateSettings(root))
        {
            changed = true;
        }

        if (SettingsLegacyMigration.ApplyLegacyUpdateChecks(settings, root))
        {
            changed = true;
        }

        var normalizedUpdateInterval = Math.Clamp(
            settings.SelectedUpdateCheckIntervalIndex,
            0,
            2);
        if (normalizedUpdateInterval != settings.SelectedUpdateCheckIntervalIndex)
        {
            settings.SelectedUpdateCheckIntervalIndex = normalizedUpdateInterval;
            changed = true;
        }

        if (SettingsLegacyMigration.ApplyBackdropMaterial(settings, root))
        {
            changed = true;
        }

        if (PushChannelSettingsMigration.Apply(settings, root))
        {
            changed = true;
        }

        if (settings.SettingsVersion < 6)
        {
            if (string.IsNullOrWhiteSpace(settings.NtfyServerUrl))
            {
                settings.NtfyServerUrl = "https://ntfy.sh";
            }

            settings.SelectedNtfyPriorityIndex = Math.Clamp(settings.SelectedNtfyPriorityIndex, 0, 4);
        }

        if (settings.SettingsVersion < 8)
        {
            settings.PoetryServiceUrl = "https://poetry.palemoky.com/";
            settings.SelectedPoetryLanguageIndex = 0;
        }

        if (string.IsNullOrWhiteSpace(settings.PoetryServiceUrl))
        {
            settings.PoetryServiceUrl = "https://poetry.palemoky.com/";
        }

        settings.SelectedPoetryLanguageIndex = Math.Clamp(settings.SelectedPoetryLanguageIndex, 0, 1);
        var normalizedMaterial = BackdropSupportPolicy.NormalizeMaterial(settings.SelectedBackdropMaterial);
        if (!string.Equals(normalizedMaterial, settings.SelectedBackdropMaterial, StringComparison.Ordinal))
        {
            settings.SelectedBackdropMaterial = normalizedMaterial;
            changed = true;
        }

        var legacyBackdropIndex = BackdropSupportPolicy.ToLegacyIndex(settings.SelectedBackdropMaterial);
        if (settings.SelectedBackdropIndex != legacyBackdropIndex)
        {
            settings.SelectedBackdropIndex = legacyBackdropIndex;
            changed = true;
        }

        var normalizedReportFileNameTemplate = ReportFileNamePolicy.NormalizeOrDefault(
            settings.ReportFileNameTemplate);
        if (!string.Equals(
                normalizedReportFileNameTemplate,
                settings.ReportFileNameTemplate,
                StringComparison.Ordinal))
        {
            settings.ReportFileNameTemplate = normalizedReportFileNameTemplate;
            changed = true;
        }

        settings.SettingsVersion = CurrentSettingsVersion;
        return changed;
    }

    private static string ResolveSettingsDirectory()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable(SettingsDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            return Path.GetFullPath(overrideDirectory);
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "E-Detection",
            "Desktop");
    }

    private static void CleanupStaleTemporaryFiles()
    {
        if (!Directory.Exists(SettingsDirectory))
        {
            return;
        }

        foreach (var tempFile in Directory.EnumerateFiles(SettingsDirectory, "settings.json.*.tmp"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(tempFile) < DateTime.UtcNow.AddDays(-1))
                {
                    File.Delete(tempFile);
                }
            }
            catch
            {
            }
        }
    }

    private static void WriteAtomic(string path, string contents)
    {
        var tempPath = $"{path}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tempPath, contents);
        try
        {
            if (File.Exists(path))
            {
                File.Replace(tempPath, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(tempPath, path);
            }
        }
        catch
        {
            try
            {
                File.Delete(tempPath);
            }
            catch
            {
            }

            throw;
        }
    }
}
