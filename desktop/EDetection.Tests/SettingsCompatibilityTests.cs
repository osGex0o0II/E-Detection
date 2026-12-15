using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class SettingsCompatibilityTests
{
    // The app once had built-in network proxy and assistant features.  They
    // were removed, so the settings model no longer declares those properties,
    // but existing settings.json files still contain them.  System.Text.Json
    // ignores unknown members by default, and SettingsService deserializes
    // without options, so an old file must keep loading instead of failing
    // every launch, and the next serialization must drop the removed members.
    [Fact]
    public void RemovedProxyAndAssistantSettings_AreIgnoredWhenDeserializing()
    {
        const string legacyJson = """
            {
              "SettingsVersion": 10,
              "EnableLlmAssistant": true,
              "LlmEndpoint": "https://api.example.test/v1/chat/completions",
              "LlmModel": "example-model",
              "EnableNtfyNotifications": true,
              "NtfyTopic": "edetection-smoke",
              "UseProxyForNotifications": true,
              "EnableNetworkProxy": true,
              "ProxyAddress": "http://127.0.0.1:7890",
              "ProxyRequiresAuthentication": true,
              "ProxyUserName": "operator",
              "UseProxyForUpdates": true,
              "SelectedUpdateChannelIndex": 1
            }
            """;

        var settings = JsonSerializer.Deserialize<AppSettings>(legacyJson);

        Assert.NotNull(settings);
        Assert.True(settings.EnableNtfyNotifications);
        Assert.Equal("edetection-smoke", settings.NtfyTopic);
        Assert.False(settings.EnableBarkNotifications);
        Assert.Equal("https://api.day.app", settings.BarkServerUrl);
        Assert.Equal("E-Detection", settings.BarkGroup);
        Assert.Equal("", settings.SelectedPoetryGenre);

        var json = JsonSerializer.Serialize(settings);
        Assert.DoesNotContain("EnableLlmAssistant", json, StringComparison.Ordinal);
        Assert.DoesNotContain("LlmEndpoint", json, StringComparison.Ordinal);
        Assert.DoesNotContain("LlmModel", json, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectedPoetryGenre_RoundTripsWithoutChangingSettingsVersion()
    {
        var original = new AppSettings
        {
            SelectedPoetryGenre = "宋词",
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(restored);
        Assert.Equal("宋词", restored.SelectedPoetryGenre);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
        Assert.Contains("\"SelectedPoetryGenre\"", json, StringComparison.Ordinal);
    }

    // The test above depends on the loader keeping System.Text.Json's default
    // unknown-member policy.  A future "strict settings" change would silently
    // break every upgraded install, so pin the absence of the strict switch.
    [Fact]
    public void SettingsService_DoesNotRejectUnknownMembers()
    {
        var source = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsService.cs");

        Assert.DoesNotContain("UnmappedMemberHandling", source, StringComparison.Ordinal);
        Assert.DoesNotContain("JsonUnmappedMemberHandling", source, StringComparison.Ordinal);
        Assert.Contains("document.RootElement.Deserialize<AppSettings>()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void BarkPreferences_RoundTripWithoutPersistingTheDeviceKey()
    {
        var original = new AppSettings
        {
            EnableBarkNotifications = true,
            BarkServerUrl = "https://bark.example.test/bark",
            BarkGroup = "Ops",
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(restored);
        Assert.True(restored.EnableBarkNotifications);
        Assert.Equal("https://bark.example.test/bark", restored.BarkServerUrl);
        Assert.Equal("Ops", restored.BarkGroup);
        Assert.DoesNotContain("device_key", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DeviceKey", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("""{"EnableUpdateChecks":false}""")]
    [InlineData("""{"SelectedUpdateChannelIndex":1}""")]
    [InlineData("""{"UpdateFeedUrl":"https://github.com/example/custom/releases/latest"}""")]
    public void LegacyUpdateMembers_RequestOneRewriteAndAreIgnored(string json)
    {
        using var document = JsonDocument.Parse(json);

        var changed = SettingsLegacyMigration.HasLegacyUpdateSettings(document.RootElement);

        Assert.True(changed);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void SettingsServiceDropsLegacyUpdateMembersWithoutChangingTheVersion()
    {
        var source = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsService.cs");
        var migration = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsLegacyMigration.cs");

        Assert.Contains("SettingsLegacyMigration.HasLegacyUpdateSettings(root)", source);
        Assert.Contains("SelectedUpdateChannelIndex", migration);
        Assert.Contains("UpdateFeedUrl", migration);
        Assert.Contains("EnableUpdateChecks", migration);
        Assert.DoesNotContain("ApplyOfficialUpdateFeed", source);
    }

    [Fact]
    public void LegacyBackdropIndex_MigratesToMaterialAndIsDualWritten()
    {
        using var document = JsonDocument.Parse("""{"SettingsVersion":10,"SelectedBackdropIndex":1}""");
        var settings = new AppSettings();

        var changed = SettingsLegacyMigration.ApplyBackdropMaterial(settings, document.RootElement);

        Assert.True(changed);
        Assert.Equal(BackdropSupportPolicy.Acrylic, settings.SelectedBackdropMaterial);
        Assert.Equal(1, BackdropSupportPolicy.ToLegacyIndex(settings.SelectedBackdropMaterial));
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void MicaAlt_RoundTripsWithoutChangingSettingsVersion()
    {
        var original = new AppSettings
        {
            SelectedBackdropMaterial = BackdropSupportPolicy.MicaAlt,
            SelectedBackdropIndex = BackdropSupportPolicy.ToLegacyIndex(BackdropSupportPolicy.MicaAlt),
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);

        Assert.NotNull(restored);
        Assert.Equal(BackdropSupportPolicy.MicaAlt, restored.SelectedBackdropMaterial);
        Assert.Equal(0, restored.SelectedBackdropIndex);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
        Assert.Contains("\"SelectedBackdropMaterial\"", json, StringComparison.Ordinal);
        Assert.Contains("\"SelectedBackdropIndex\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void MaterialNameWinsOverTheLegacyIndex()
    {
        using var document = JsonDocument.Parse(
            """{"SelectedBackdropMaterial":"Mica Alt","SelectedBackdropIndex":1}""");
        var settings = new AppSettings();

        var changed = SettingsLegacyMigration.ApplyBackdropMaterial(settings, document.RootElement);

        Assert.False(changed);
        Assert.Equal("Mica", settings.SelectedBackdropMaterial);
    }

    [Fact]
    public void SettingsServiceMigratesTheLegacyBackdropIndexOnLoad()
    {
        var source = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsService.cs");
        var migration = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsLegacyMigration.cs");

        Assert.Contains("SettingsLegacyMigration.ApplyBackdropMaterial(settings, root)", source);
        Assert.Contains("SelectedBackdropMaterial = BackdropSupportPolicy.FromLegacyIndex(index)", migration);
        Assert.Contains("BackdropSupportPolicy.ToLegacyIndex(settings.SelectedBackdropMaterial)", source);
    }

    [Fact]
    public void LegacyUpdateMembers_AreNotPersistedByNewSettings()
    {
        var json = JsonSerializer.Serialize(new AppSettings());

        Assert.DoesNotContain("EnableUpdateChecks", json, StringComparison.Ordinal);
        Assert.DoesNotContain("SelectedUpdateChannelIndex", json, StringComparison.Ordinal);
        Assert.DoesNotContain("UpdateFeedUrl", json, StringComparison.Ordinal);
    }

    [Fact]
    public void LegacyDisabledUpdateChecks_MapsToTheAutomaticCheckSwitch()
    {
        using var document = JsonDocument.Parse("""{"EnableUpdateChecks":false}""");
        var settings = new AppSettings();

        var changed = SettingsLegacyMigration.ApplyLegacyUpdateChecks(
            settings,
            document.RootElement);

        Assert.True(changed);
        Assert.False(settings.AutomaticUpdateChecksEnabled);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void AutomaticUpdateChecks_DefaultOnAndRoundTripWithoutChangingSettingsVersion()
    {
        var defaults = new AppSettings();
        Assert.True(defaults.AutomaticUpdateChecksEnabled);
        Assert.Equal(0, defaults.SelectedUpdateCheckIntervalIndex);
        Assert.Equal(0, defaults.WindowPlacementVersion);

        var original = new AppSettings
        {
            AutomaticUpdateChecksEnabled = false,
            SelectedUpdateCheckIntervalIndex = 2,
            LastUpdateCheckUtc = DateTimeOffset.Parse("2026-12-12T08:00:00Z"),
            LastUpdateCheckVersion = "2.0.5",
            LastNotifiedUpdateVersion = "2.0.5",
            LastNotifiedUpdateUtc = DateTimeOffset.Parse("2026-12-12T08:01:00Z"),
            WindowPlacementVersion = 2,
            WindowPlacementDpi = 144,
        };

        var restored = JsonSerializer.Deserialize<AppSettings>(
            JsonSerializer.Serialize(original));

        Assert.NotNull(restored);
        Assert.False(restored.AutomaticUpdateChecksEnabled);
        Assert.Equal(2, restored.SelectedUpdateCheckIntervalIndex);
        Assert.Equal(original.LastUpdateCheckUtc, restored.LastUpdateCheckUtc);
        Assert.Equal("2.0.5", restored.LastUpdateCheckVersion);
        Assert.Equal("2.0.5", restored.LastNotifiedUpdateVersion);
        Assert.Equal(original.LastNotifiedUpdateUtc, restored.LastNotifiedUpdateUtc);
        Assert.Equal(2, restored.WindowPlacementVersion);
        Assert.Equal(144, restored.WindowPlacementDpi);
        Assert.Equal(0, defaults.WindowPlacementDpi);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void NewAutomaticCheckPreferenceWinsOverTheLegacySwitch()
    {
        using var document = JsonDocument.Parse(
            """{"AutomaticUpdateChecksEnabled":true,"EnableUpdateChecks":false}""");
        var settings = new AppSettings { AutomaticUpdateChecksEnabled = true };

        var changed = SettingsLegacyMigration.ApplyLegacyUpdateChecks(
            settings,
            document.RootElement);

        Assert.False(changed);
        Assert.True(settings.AutomaticUpdateChecksEnabled);
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
