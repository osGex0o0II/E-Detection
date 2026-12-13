using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PushChannelSettingsTests
{
    [Fact]
    public void TwoNtfyAndTwoBarkChannelsKeepIndependentConfiguration()
    {
        var channels = new List<PushChannelSettings>
        {
            Channel("ntfy-a", PushChannelProviders.Ntfy, "https://ntfy-a.test", "topic-a", 0, ""),
            Channel("ntfy-b", PushChannelProviders.Ntfy, "https://ntfy-b.test", "topic-b", 4, ""),
            Channel("bark-a", PushChannelProviders.Bark, "https://bark-a.test", "", 2, "Ops A"),
            Channel("bark-b", PushChannelProviders.Bark, "https://bark-b.test", "", 2, "Ops B"),
        };
        var original = new AppSettings
        {
            PushPolicy = PushChannelPolicy.StopOnFailure,
            PushChannels = channels,
        };

        var json = JsonSerializer.Serialize(original);
        var restored = JsonSerializer.Deserialize<AppSettings>(json);
        Assert.NotNull(restored);
        using var document = JsonDocument.Parse(json);
        PushChannelSettingsMigration.Apply(restored, document.RootElement);

        Assert.Equal(PushChannelPolicy.StopOnFailure, restored.PushPolicy);
        Assert.NotNull(restored.PushChannels);
        Assert.Equal(4, restored.PushChannels.Count);
        Assert.Equal("topic-a", restored.PushChannels[0].Topic);
        Assert.Equal("topic-b", restored.PushChannels[1].Topic);
        Assert.Equal(0, restored.PushChannels[0].PriorityIndex);
        Assert.Equal(4, restored.PushChannels[1].PriorityIndex);
        Assert.Equal("Ops A", restored.PushChannels[2].Group);
        Assert.Equal("Ops B", restored.PushChannels[3].Group);
        Assert.Equal("https://bark-a.test", restored.PushChannels[2].ServerUrl);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void LegacyNtfyAndBarkBecomeChannelsAndKeepTheirValues()
    {
        const string json = """
            {
              "SettingsVersion": 10,
              "EnableNtfyNotifications": true,
              "NtfyServerUrl": "https://ntfy.example.test",
              "NtfyTopic": "legacy-topic",
              "SelectedNtfyPriorityIndex": 4,
              "EnableBarkNotifications": false,
              "BarkServerUrl": "https://bark.example.test",
              "BarkGroup": "Legacy Ops"
            }
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
        using var document = JsonDocument.Parse(json);

        var changed = PushChannelSettingsMigration.Apply(settings, document.RootElement);

        Assert.True(changed);
        Assert.NotNull(settings.PushChannels);
        Assert.Equal(2, settings.PushChannels.Count);

        var ntfy = settings.PushChannels.Single(channel => channel.Id == "legacy-ntfy");
        Assert.True(ntfy.Enabled);
        Assert.Equal("https://ntfy.example.test", ntfy.ServerUrl);
        Assert.Equal("legacy-topic", ntfy.Topic);
        Assert.Equal(4, ntfy.PriorityIndex);

        var bark = settings.PushChannels.Single(channel => channel.Id == "legacy-bark");
        Assert.False(bark.Enabled);
        Assert.Equal("https://bark.example.test", bark.ServerUrl);
        Assert.Equal("Legacy Ops", bark.Group);
        Assert.Equal(PushChannelPolicy.All, settings.PushPolicy);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void LegacyAllDefaultsMigrateToAnEmptyExplicitList()
    {
        const string json = """
            {
              "SettingsVersion": 10,
              "EnableNtfyNotifications": false,
              "NtfyServerUrl": "https://ntfy.sh",
              "NtfyTopic": "",
              "SelectedNtfyPriorityIndex": 2,
              "EnableBarkNotifications": false,
              "BarkServerUrl": "https://api.day.app",
              "BarkGroup": "E-Detection"
            }
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
        using var document = JsonDocument.Parse(json);

        var changed = PushChannelSettingsMigration.Apply(settings, document.RootElement);

        Assert.True(changed);
        Assert.NotNull(settings.PushChannels);
        Assert.Empty(settings.PushChannels);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void AnExplicitEmptyListIsRespectedAndIsNotRemigrated()
    {
        const string json = """
            {
              "SettingsVersion": 10,
              "EnableNtfyNotifications": true,
              "NtfyTopic": "must-not-return",
              "PushPolicy": "stopOnSuccess",
              "PushChannels": []
            }
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
        using var document = JsonDocument.Parse(json);

        var changed = PushChannelSettingsMigration.Apply(settings, document.RootElement);

        Assert.False(changed);
        Assert.NotNull(settings.PushChannels);
        Assert.Empty(settings.PushChannels);
        Assert.Equal(PushChannelPolicy.StopOnSuccess, settings.PushPolicy);
    }

    [Fact]
    public void UnknownProvidersArePreservedButDisabled()
    {
        var channels = PushChannelPolicy.Sanitize(
            [Channel("webhook", "webhook", "https://example.test", "", 2, "")],
            out var changed);

        Assert.True(changed);
        var channel = Assert.Single(channels);
        Assert.Equal("webhook", channel.Provider);
        Assert.False(channel.Enabled);
    }

    [Fact]
    public void EmptyAndInvalidEntriesAreSkippedWithoutResettingTheRemainingList()
    {
        var channels = PushChannelPolicy.Sanitize(
            [
                Channel("", PushChannelProviders.Ntfy, "https://ntfy.test", "valid", 2, ""),
                Channel("no-provider", "", "https://ntfy.test", "valid", 2, ""),
                Channel("bad-topic", PushChannelProviders.Ntfy, "https://ntfy.test", "bad topic!", 2, ""),
                Channel("valid", PushChannelProviders.Ntfy, "https://ntfy.test", "valid-topic", 2, ""),
            ],
            out var changed);

        Assert.True(changed);
        Assert.Single(channels);
        Assert.Equal("valid", channels[0].Id);
    }

    [Fact]
    public void BadPolicyDefaultsToAll()
    {
        const string json = """
            {
              "SettingsVersion": 10,
              "PushPolicy": "first-single-success",
              "PushChannels": []
            }
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
        using var document = JsonDocument.Parse(json);

        var changed = PushChannelSettingsMigration.Apply(settings, document.RootElement);

        Assert.True(changed);
        Assert.Equal(PushChannelPolicy.All, settings.PushPolicy);
    }

    [Fact]
    public void MissingPolicyUsesAll()
    {
        const string json = """{"SettingsVersion":10,"PushChannels":[]}""";
        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
        using var document = JsonDocument.Parse(json);

        PushChannelSettingsMigration.Apply(settings, document.RootElement);

        Assert.Equal(PushChannelPolicy.All, settings.PushPolicy);
    }

    [Fact]
    public void DuplicateConfigurationsArePreservedWhenIdsDiffer()
    {
        var channels = PushChannelPolicy.Sanitize(
            [
                Channel("first", PushChannelProviders.Ntfy, "https://ntfy.test", "same", 2, ""),
                Channel("second", PushChannelProviders.Ntfy, "https://ntfy.test", "same", 2, ""),
            ],
            out var changed);

        Assert.False(changed);
        Assert.Equal(2, channels.Count);
        Assert.Equal("first", channels[0].Id);
        Assert.Equal("second", channels[1].Id);
    }

    [Fact]
    public void ChannelListIsCappedAtTwelveAndDuplicateIdsAreDropped()
    {
        var channels = Enumerable.Range(0, 14)
            .Select(index => Channel(
                $"channel-{index}",
                PushChannelProviders.Ntfy,
                "https://ntfy.test",
                $"topic-{index % 2}",
                2,
                ""))
            .ToList();
        channels.Add(Channel(
            "channel-0",
            PushChannelProviders.Ntfy,
            "https://ntfy.test",
            "duplicate-id",
            2,
            ""));

        var sanitized = PushChannelPolicy.Sanitize(channels, out var changed);

        Assert.True(changed);
        Assert.Equal(PushChannelPolicy.MaxChannels, sanitized.Count);
        Assert.Equal(12, sanitized.Select(channel => channel.Id).Distinct().Count());
    }

    [Fact]
    public void NtfyTopicCharactersAndPriorityAreNormalized()
    {
        Assert.True(PushChannelPolicy.IsValidNtfyTopic("edetection_smoke-1"));
        Assert.False(PushChannelPolicy.IsValidNtfyTopic("with space"));
        Assert.False(PushChannelPolicy.IsValidNtfyTopic(""));
        Assert.False(PushChannelPolicy.IsValidNtfyTopic(new string('a', 65)));

        var sanitized = PushChannelPolicy.Sanitize(
            [Channel("p", PushChannelProviders.Ntfy, "https://ntfy.test", "topic", 99, "")],
            out _);
        Assert.Equal(4, sanitized[0].PriorityIndex);
    }

    [Fact]
    public void UniqueNamesCollapseWhitespaceAndUseTheSmallestFreeSuffix()
    {
        Assert.Equal("ntfy 4", PushChannelPolicy.GetUniqueName(
            "  ntfy   2  ",
            ["ntfy 2", "ntfy 3"]));
        Assert.Equal("ntfy 3", PushChannelPolicy.GetUniqueName("ntfy", ["ntfy", "ntfy 2"]));
        Assert.Equal("NTFY 2", PushChannelPolicy.GetUniqueName("NTFY", ["ntfy"]));
        Assert.Equal("ntfy 3", PushChannelPolicy.GetUniqueName("ntfy 1", ["ntfy 1", "ntfy 2"]));
        Assert.Equal("推送渠道", PushChannelPolicy.GetUniqueName("   ", []));
        Assert.Equal("推送渠道 2", PushChannelPolicy.GetUniqueName("", ["推送渠道"]));
        Assert.Equal("Bark", PushChannelPolicy.GetUniqueName(
            "",
            [],
            PushChannelPolicy.GetDefaultName(PushChannelProviders.Bark)));
    }

    [Fact]
    public void UniqueNamesTruncateTheStemSoTheSuffixStillFits()
    {
        var existing = new[] { new string('a', PushChannelPolicy.MaxNameLength) };
        var unique = PushChannelPolicy.GetUniqueName(existing[0], existing);

        Assert.True(unique.Length <= PushChannelPolicy.MaxNameLength);
        Assert.EndsWith(" 2", unique, StringComparison.Ordinal);
        Assert.NotEqual(existing[0], unique);
    }

    [Fact]
    public void SanitizeEnsuresUniqueNamesWithoutChangingIdsOrCredentialSlots()
    {
        var channels = PushChannelPolicy.Sanitize(
            [
                Channel("first", PushChannelProviders.Ntfy, "https://ntfy.test", "same", 2, ""),
                Channel("second", PushChannelProviders.Ntfy, "https://ntfy.test", "same", 2, ""),
            ],
            out var changed);

        // Both names are "first" and "second", so this list is already unique;
        // force the interesting case with a hand-edited duplicate name.
        channels[1].Name = channels[0].Name;
        Assert.True(PushChannelPolicy.EnsureUniqueNames(channels));
        Assert.NotEqual(channels[0].Name, channels[1].Name);
        Assert.Equal("first", channels[0].Id);
        Assert.Equal("second", channels[1].Id);
        Assert.All(channels, channel =>
            Assert.Equal((int)PushCredentialSlot.Primary, channel.CredentialSlot));

        var sanitized = PushChannelPolicy.Sanitize(
            [
                new PushChannelSettings
                {
                    Id = "a",
                    Provider = PushChannelProviders.Ntfy,
                    Name = "Same",
                    ServerUrl = "https://ntfy.test",
                    Topic = "one",
                },
                new PushChannelSettings
                {
                    Id = "b",
                    Provider = PushChannelProviders.Bark,
                    Name = "same",
                    ServerUrl = "https://api.day.app",
                    Group = "E-Detection",
                },
            ],
            out var sanitizeChanged);

        Assert.True(sanitizeChanged);
        Assert.Equal(2, sanitized.Select(channel => channel.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Count());
        Assert.Equal("a", sanitized[0].Id);
        Assert.Equal("b", sanitized[1].Id);
    }

    [Fact]
    public void SettingsVersionStaysAtTenAndOldMembersStillDeserialize()
    {
        var settings = JsonSerializer.Deserialize<AppSettings>(
            """{"SettingsVersion":10,"EnableNtfyNotifications":true,"NtfyTopic":"old"}""");

        Assert.NotNull(settings);
        Assert.True(settings.EnableNtfyNotifications);
        Assert.Equal("old", settings.NtfyTopic);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
    }

    [Fact]
    public void TolerantConvertersSkipBadShapesWithoutLosingOtherSettings()
    {
        const string json = """
            {
              "SettingsVersion": 10,
              "InputDirectory": "keep-this-directory",
              "PushPolicy": 42,
              "PushChannels": "not-an-array"
            }
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
        using var document = JsonDocument.Parse(json);

        PushChannelSettingsMigration.Apply(settings, document.RootElement);

        Assert.Equal("keep-this-directory", settings.InputDirectory);
        Assert.NotNull(settings.PushChannels);
        Assert.Empty(settings.PushChannels);
        Assert.Equal(PushChannelPolicy.All, settings.PushPolicy);
    }

    [Fact]
    public void TolerantPushChannelListSkipsMalformedEntries()
    {
        const string json = """
            {
              "SettingsVersion": 10,
              "PushChannels": [
                "not-an-object",
                {
                  "Id": "valid",
                  "Provider": "ntfy",
                  "Name": "Valid",
                  "Enabled": true,
                  "ServerUrl": "https://ntfy.sh",
                  "Topic": "valid-topic",
                  "PriorityIndex": 2,
                  "Group": "",
                  "CredentialSlot": 0
                }
              ]
            }
            """;
        var settings = JsonSerializer.Deserialize<AppSettings>(json)!;
        using var document = JsonDocument.Parse(json);

        PushChannelSettingsMigration.Apply(settings, document.RootElement);

        var channel = Assert.Single(settings.PushChannels!);
        Assert.Equal("valid", channel.Id);
    }

    private static PushChannelSettings Channel(
        string id,
        string provider,
        string serverUrl,
        string topic,
        int priorityIndex,
        string group) =>
        new()
        {
            Id = id,
            Provider = provider,
            Name = id,
            Enabled = true,
            ServerUrl = serverUrl,
            Topic = topic,
            PriorityIndex = priorityIndex,
            Group = group,
            CredentialSlot = (int)PushCredentialSlot.Primary,
        };
}
