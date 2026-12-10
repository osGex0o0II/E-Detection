using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class SettingsCompatibilityTests
{
    // The app once had a built-in network proxy feature.  It was removed, so the
    // settings model no longer declares those properties, but existing
    // settings.json files still contain them.  System.Text.Json ignores unknown
    // members by default, and SettingsService deserializes without options, so
    // an old file must keep loading instead of failing every launch.
    [Fact]
    public void RemovedProxySettings_AreIgnoredWhenDeserializing()
    {
        const string legacyJson = """
            {
              "SettingsVersion": 10,
              "EnableLlmAssistant": true,
              "LlmEndpoint": "https://api.example.test/v1/chat/completions",
              "LlmModel": "example-model",
              "UseProxyForLlm": true,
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
        Assert.True(settings.EnableLlmAssistant);
        Assert.Equal("https://api.example.test/v1/chat/completions", settings.LlmEndpoint);
        Assert.Equal("example-model", settings.LlmModel);
        Assert.True(settings.EnableNtfyNotifications);
        Assert.Equal("edetection-smoke", settings.NtfyTopic);
        Assert.Equal(1, settings.SelectedUpdateChannelIndex);
        Assert.False(settings.EnableBarkNotifications);
        Assert.Equal("https://api.day.app", settings.BarkServerUrl);
        Assert.Equal("E-Detection", settings.BarkGroup);
        Assert.Equal("", settings.SelectedPoetryGenre);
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

    [Fact]
    public void LegacyEnableUpdateChecksFalse_MigratesToManualOnly()
    {
        using var document = JsonDocument.Parse("""{"EnableUpdateChecks":false}""");
        var settings = new AppSettings();

        var changed = SettingsLegacyMigration.ApplyUpdateChecks(settings, document.RootElement);

        Assert.True(changed);
        Assert.Equal(1, settings.SelectedUpdateChannelIndex);
    }

    [Fact]
    public void LegacyEnableUpdateChecksTrue_StillRequestsARewrite()
    {
        using var document = JsonDocument.Parse("""{"EnableUpdateChecks":true}""");
        var settings = new AppSettings();

        var changed = SettingsLegacyMigration.ApplyUpdateChecks(settings, document.RootElement);

        Assert.True(changed);
        Assert.Equal(0, settings.SelectedUpdateChannelIndex);
    }

    [Fact]
    public void SelectedUpdateChannelWinsOverTheLegacyFlag()
    {
        using var document = JsonDocument.Parse(
            """{"EnableUpdateChecks":false,"SelectedUpdateChannelIndex":0}""");
        var settings = new AppSettings();

        var changed = SettingsLegacyMigration.ApplyUpdateChecks(settings, document.RootElement);

        Assert.False(changed);
        Assert.Equal(0, settings.SelectedUpdateChannelIndex);
    }

    [Fact]
    public void LegacyCommunityFeed_MigratesOnceToTheOfficialReleaseFeed()
    {
        using var document = JsonDocument.Parse(
            $$"""{"UpdateFeedUrl":"{{SettingsLegacyMigration.LegacyUpdateFeedUrl}}"}""");
        var settings = new AppSettings();

        var changed = SettingsLegacyMigration.ApplyOfficialUpdateFeed(settings, document.RootElement);

        Assert.True(changed);
        Assert.Equal(SettingsLegacyMigration.OfficialUpdateFeedUrl, settings.UpdateFeedUrl);
        Assert.Equal("https://github.com/osGex0o0II/E-Detection/releases/latest", settings.UpdateFeedUrl);
    }

    [Theory]
    [InlineData("https://github.com/example/custom/releases/latest")]
    [InlineData("https://github.com/osGex0o0II/E-Detection/releases/latest")]
    [InlineData("")]
    public void CustomOrOfficialFeed_IsNotRewritten(string feed)
    {
        using var document = JsonDocument.Parse(
            $$"""{"UpdateFeedUrl":"{{feed}}"}""");
        var settings = new AppSettings { UpdateFeedUrl = feed };

        var changed = SettingsLegacyMigration.ApplyOfficialUpdateFeed(settings, document.RootElement);

        Assert.False(changed);
        Assert.Equal(feed, settings.UpdateFeedUrl);
    }

    [Fact]
    public void SettingsServiceMigratesTheLegacyFeedOnLoad()
    {
        var source = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsService.cs");
        var migration = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsLegacyMigration.cs");

        Assert.Contains("SettingsLegacyMigration.ApplyOfficialUpdateFeed(settings, root)", source);
        Assert.Contains("E-Detection-OSS/releases/latest", migration);
        Assert.Contains("E-Detection/releases/latest", migration);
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
    public void EnableUpdateChecks_IsNotPersistedByNewSettings()
    {
        var json = JsonSerializer.Serialize(new AppSettings());

        Assert.DoesNotContain("EnableUpdateChecks", json, StringComparison.Ordinal);
        Assert.Contains("\"SelectedUpdateChannelIndex\"", json, StringComparison.Ordinal);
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
