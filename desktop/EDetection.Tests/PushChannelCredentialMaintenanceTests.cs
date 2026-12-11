using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PushChannelCredentialMaintenanceTests
{
    [Fact]
    public void DeletingOneChannelClearsOnlyItsSecret()
    {
        var store = new RecordingCredentialStore();
        store.SavePushChannelSecret("ntfy-1", PushCredentialSlot.Primary, "one");
        store.SavePushChannelSecret("ntfy-2", PushCredentialSlot.Primary, "two");
        store.SavePushChannelSecret("bark-1", PushCredentialSlot.Primary, "three");
        store.SavePushChannelSecret("bark-2", PushCredentialSlot.Primary, "four");

        PushChannelCredentialMaintenance.DeleteChannel(
            store,
            Channel("ntfy-2", PushChannelProviders.Ntfy));

        Assert.False(store.HasPushChannelSecret("ntfy-2", PushCredentialSlot.Primary));
        Assert.True(store.HasPushChannelSecret("ntfy-1", PushCredentialSlot.Primary));
        Assert.True(store.HasPushChannelSecret("bark-1", PushCredentialSlot.Primary));
        Assert.True(store.HasPushChannelSecret("bark-2", PushCredentialSlot.Primary));
    }

    [Fact]
    public void DeletingOneChannelVerifiesTheSecretIsGone()
    {
        var store = new RecordingCredentialStore();
        store.SavePushChannelSecret("ntfy-1", PushCredentialSlot.Primary, "one");

        var cleared = PushChannelCredentialMaintenance.DeleteChannel(
            store,
            Channel("ntfy-1", PushChannelProviders.Ntfy));

        Assert.True(cleared);
        Assert.False(store.HasPushChannelSecret("ntfy-1", PushCredentialSlot.Primary));
    }

    [Fact]
    public void DeleteRetriesTransientCredentialLockerFailures()
    {
        var store = new RecordingCredentialStore { ClearFailuresRemaining = 2 };
        store.SavePushChannelSecret("ntfy-1", PushCredentialSlot.Primary, "one");

        var cleared = PushChannelCredentialMaintenance.DeleteChannel(
            store,
            Channel("ntfy-1", PushChannelProviders.Ntfy));

        Assert.True(cleared);
        Assert.False(store.HasPushChannelSecret("ntfy-1", PushCredentialSlot.Primary));
        Assert.Equal(3, store.ClearAttempts);
    }

    [Fact]
    public void DeleteReportsFailureWhenTheSecretRemainsAfterRetries()
    {
        var store = new RecordingCredentialStore { ClearFailuresRemaining = 3 };
        store.SavePushChannelSecret("ntfy-1", PushCredentialSlot.Primary, "one");

        var cleared = PushChannelCredentialMaintenance.DeleteChannel(
            store,
            Channel("ntfy-1", PushChannelProviders.Ntfy));

        Assert.False(cleared);
        Assert.True(store.HasPushChannelSecret("ntfy-1", PushCredentialSlot.Primary));
        Assert.Equal(3, store.ClearAttempts);
    }

    [Fact]
    public void ClearAllRemovesEveryPushChannelSecret()
    {
        var store = new RecordingCredentialStore();
        foreach (var id in new[] { "ntfy-1", "ntfy-2", "bark-1", "bark-2" })
        {
            store.SavePushChannelSecret(id, PushCredentialSlot.Primary, id);
        }

        PushChannelCredentialMaintenance.ClearAll(store);

        Assert.Empty(store.Secrets);
    }

    [Fact]
    public void LegacyChannelsResolveToTheOriginalNtfyAndBarkResources()
    {
        var store = new RecordingCredentialStore();
        store.SavePushChannelSecret("legacy-ntfy", PushCredentialSlot.Primary, "legacy-token");
        store.SavePushChannelSecret("legacy-bark", PushCredentialSlot.Primary, "legacy-key");

        Assert.True(store.HasPushChannelSecret("legacy-ntfy", PushCredentialSlot.Primary));
        Assert.True(store.HasPushChannelSecret("legacy-bark", PushCredentialSlot.Primary));

        PushChannelCredentialMaintenance.DeleteChannel(
            store,
            Channel("legacy-ntfy", PushChannelProviders.Ntfy));
        Assert.False(store.HasPushChannelSecret("legacy-ntfy", PushCredentialSlot.Primary));
        Assert.True(store.HasPushChannelSecret("legacy-bark", PushCredentialSlot.Primary));
    }

    [Fact]
    public void TwoNtfyAndTwoBarkChannelsKeepIndependentEnablementAndOrder()
    {
        var channels = new List<PushChannelSettings>
        {
            Channel("ntfy-1", PushChannelProviders.Ntfy),
            Channel("ntfy-2", PushChannelProviders.Ntfy),
            Channel("bark-1", PushChannelProviders.Bark),
            Channel("bark-2", PushChannelProviders.Bark),
        };
        channels[1].Enabled = false;
        channels[3].Enabled = false;

        var sanitized = PushChannelPolicy.Sanitize(channels, out var changed);

        Assert.False(changed);
        Assert.Equal(["ntfy-1", "ntfy-2", "bark-1", "bark-2"], sanitized.Select(channel => channel.Id));
        Assert.True(sanitized[0].Enabled);
        Assert.False(sanitized[1].Enabled);
        Assert.True(sanitized[2].Enabled);
        Assert.False(sanitized[3].Enabled);
    }

    private static PushChannelSettings Channel(string id, string provider) => new()
    {
        Id = id,
        Provider = provider,
        Name = id,
        Enabled = true,
        ServerUrl = PushChannelPolicy.GetDefaultServerUrl(provider),
        Topic = provider == PushChannelProviders.Ntfy ? id : "",
        Group = provider == PushChannelProviders.Bark ? "Ops" : "",
        CredentialSlot = (int)PushCredentialSlot.Primary,
    };

    private sealed class RecordingCredentialStore : IAppCredentialStore
    {
        private readonly Dictionary<string, string> _secrets = new(StringComparer.Ordinal);

        public IReadOnlyCollection<string> Secrets => _secrets.Values;

        public int ClearFailuresRemaining { get; set; }

        public int ClearAttempts { get; private set; }

        public string GetNtfyToken() =>
            GetPushChannelSecret("legacy-ntfy", PushCredentialSlot.Primary);

        public string GetBarkDeviceKey() =>
            GetPushChannelSecret("legacy-bark", PushCredentialSlot.Primary);

        public string GetLlmApiKey() => "";

        public string GetPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            _secrets.TryGetValue(Key(channelId, slot), out var secret) ? secret : "";

        public void SavePushChannelSecret(
            string channelId,
            PushCredentialSlot slot,
            string secret) =>
            _secrets[Key(channelId, slot)] = secret;

        public void ClearPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            ClearPushChannelSecretCore(channelId, slot);

        private void ClearPushChannelSecretCore(string channelId, PushCredentialSlot slot)
        {
            ClearAttempts++;
            if (ClearFailuresRemaining > 0)
            {
                ClearFailuresRemaining--;
                return;
            }

            _secrets.Remove(Key(channelId, slot));
        }

        public bool HasPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            _secrets.ContainsKey(Key(channelId, slot));

        public void ClearAllPushChannelSecrets() => _secrets.Clear();

        private static string Key(string channelId, PushCredentialSlot slot) =>
            $"{channelId}:{(int)slot}";
    }
}
