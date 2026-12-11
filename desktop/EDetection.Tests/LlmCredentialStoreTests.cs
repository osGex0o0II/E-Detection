using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class LlmCredentialStoreTests
{
    [Fact]
    public void SaveGetClear_IsolatesEachServiceSlot()
    {
        var vault = new FakeLlmCredentialVault();
        var store = new LlmCredentialStore(vault);

        store.Save("deepseek", "deepseek-secret");
        store.Save("openai", "openai-secret");

        Assert.Equal("deepseek-secret", store.Get("deepseek"));
        Assert.Equal("openai-secret", store.Get("openai"));
        Assert.True(store.Has("deepseek"));
        Assert.True(store.Has("openai"));
        Assert.Equal(2, vault.Entries.Count);

        store.Clear("deepseek");

        Assert.False(store.Has("deepseek"));
        Assert.Equal("", store.Get("deepseek"));
        Assert.Equal("openai-secret", store.Get("openai"));
    }

    [Fact]
    public void Slots_UseSuffixedResourcesWhileLegacyResourceStaysUnsuffixed()
    {
        Assert.Equal("E-Detection.Desktop.LLM.ApiKey", LlmCredentialStore.LegacyResource);
        Assert.Equal(
            "E-Detection.Desktop.LLM.ApiKey.openai",
            LlmCredentialStore.ResolveResource("openai"));
        Assert.Equal(
            "E-Detection.Desktop.LLM.ApiKey.0123456789ab",
            LlmCredentialStore.ResolveResource("0123456789ab"));
    }

    [Fact]
    public void Migration_MovesLegacySecretIntoEmptyCurrentSlotAndDeletesTheOldResource()
    {
        var vault = new FakeLlmCredentialVault();
        vault.Entries[LlmCredentialStore.LegacyResource] = "legacy-secret";
        var store = new LlmCredentialStore(vault);

        store.MigrateLegacy("openai");

        Assert.Equal("legacy-secret", store.Get("openai"));
        Assert.False(vault.Entries.ContainsKey(LlmCredentialStore.LegacyResource));
    }

    [Fact]
    public void Get_NeverAssignsTheLegacySecretToAnUnrelatedServiceSlot()
    {
        var vault = new FakeLlmCredentialVault();
        vault.Entries[LlmCredentialStore.LegacyResource] = "legacy-secret";
        var store = new LlmCredentialStore(vault);

        Assert.Equal("", store.Get("deepseek"));
        Assert.Equal("legacy-secret", vault.Entries[LlmCredentialStore.LegacyResource]);
    }

    [Fact]
    public void Migration_DoesNotOverwriteAnExistingSlotOrRemoveTheLegacyResource()
    {
        var vault = new FakeLlmCredentialVault();
        vault.Entries[LlmCredentialStore.LegacyResource] = "legacy-secret";
        vault.Entries[LlmCredentialStore.ResolveResource("openai")] = "saved-secret";
        var store = new LlmCredentialStore(vault);

        store.MigrateLegacy("openai");

        Assert.Equal("saved-secret", store.Get("openai"));
        Assert.Equal("legacy-secret", vault.Entries[LlmCredentialStore.LegacyResource]);
    }

    [Fact]
    public void Migration_KeepsTheLegacyResourceWhenTheSlotWriteFails()
    {
        var vault = new FakeLlmCredentialVault
        {
            SaveException = new InvalidOperationException("vault unavailable"),
        };
        vault.Entries[LlmCredentialStore.LegacyResource] = "legacy-secret";
        var store = new LlmCredentialStore(vault);

        store.MigrateLegacy("openai");

        Assert.Equal("legacy-secret", vault.Entries[LlmCredentialStore.LegacyResource]);
        Assert.False(vault.Entries.ContainsKey(LlmCredentialStore.ResolveResource("openai")));
    }

    [Fact]
    public void HasAnySavedSecret_CoversPresetSlotsCustomSlotsAndTheLegacyResource()
    {
        var vault = new FakeLlmCredentialVault();
        var store = new LlmCredentialStore(vault);
        Assert.False(store.HasAnySavedSecret());

        store.Save("deepseek", "deepseek-secret");
        Assert.True(store.HasAnySavedSecret());

        store.Clear("deepseek");
        Assert.False(store.HasAnySavedSecret());

        store.Save(LlmPresetCatalog.ResolveSlot("https://gateway.example.com/v1"), "custom-secret");
        Assert.True(store.HasAnySavedSecret());

        store.ClearAllSavedSecrets();
        vault.Entries[LlmCredentialStore.LegacyResource] = "legacy-secret";
        Assert.True(store.HasAnySavedSecret());
    }

    [Fact]
    public void ClearAllSavedSecrets_RemovesEveryAssistantSlotAndKeepsUnrelatedResources()
    {
        var vault = new FakeLlmCredentialVault();
        vault.Entries["E-Detection.Desktop.Ntfy.Token"] = "ntfy-secret";
        var store = new LlmCredentialStore(vault);
        store.Save("openai", "openai-secret");
        store.Save("deepseek", "deepseek-secret");
        store.Save(LlmPresetCatalog.ResolveSlot("https://gateway.example.com/v1"), "custom-secret");
        vault.Entries[LlmCredentialStore.LegacyResource] = "legacy-secret";

        store.ClearAllSavedSecrets();

        Assert.DoesNotContain(vault.Entries.Keys, LlmCredentialStore.IsLlmResource);
        Assert.Equal("ntfy-secret", vault.Entries["E-Detection.Desktop.Ntfy.Token"]);
        Assert.False(store.HasAnySavedSecret());
    }

    [Fact]
    public void ClearAllSavedSecrets_UsesRememberedSlotsWhenVaultEnumerationIsUnavailable()
    {
        var vault = new FakeLlmCredentialVault();
        var store = new LlmCredentialStore(vault);
        var customSlot = LlmPresetCatalog.ResolveSlot("https://gateway.example.com/v1");
        store.Save(customSlot, "custom-secret");
        vault.EnumerateException = new InvalidOperationException("enumeration unavailable");

        store.ClearAllSavedSecrets();

        Assert.False(vault.Entries.ContainsKey(LlmCredentialStore.ResolveResource(customSlot)));
        Assert.False(store.HasAnySavedSecret());
    }

    private sealed class FakeLlmCredentialVault : ILlmCredentialVault
    {
        public Dictionary<string, string> Entries { get; } = new(StringComparer.Ordinal);

        public Exception? SaveException { get; init; }

        public Exception? EnumerateException { get; set; }

        public IReadOnlyList<string> EnumerateResources()
        {
            if (EnumerateException is not null)
            {
                throw EnumerateException;
            }

            return Entries.Keys.ToArray();
        }

        public string Get(string resource) =>
            Entries.TryGetValue(resource, out var secret) ? secret : "";

        public bool Has(string resource) => Entries.ContainsKey(resource);

        public void Save(string resource, string secret)
        {
            if (SaveException is not null)
            {
                throw SaveException;
            }

            Entries[resource] = secret;
        }

        public void Remove(string resource) => Entries.Remove(resource);
    }
}
