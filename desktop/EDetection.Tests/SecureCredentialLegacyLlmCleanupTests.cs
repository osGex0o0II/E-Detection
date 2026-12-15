using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class SecureCredentialLegacyLlmCleanupTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "edetection-secure-credential-legacy-tests",
        Guid.NewGuid().ToString("N"));

    public SecureCredentialLegacyLlmCleanupTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void LlmOnlyLegacyVaultHasNoSavedSecretAndResetLeavesNoResidue()
    {
        var writer = new FileSecretVault(_root);
        writer.Save("E-Detection.Desktop.LLM.ApiKey.default", "old-llm-secret");
        var service = new SecureCredentialService(new FileSecretVault(_root));

        Assert.False(service.HasAnySavedSecret());
        PushChannelCredentialMaintenance.ClearAll(service);
        Assert.False(service.HasAnySavedSecret());
        Assert.Empty(service.Vault.EnumerateResources());
        Assert.False(File.Exists(service.Vault.StorePath));
    }

    [Fact]
    public void MixedVaultClearingPushChannelsAlsoLeavesNoLlmResidue()
    {
        var writer = new FileSecretVault(_root);
        writer.Save("E-Detection.Desktop.LLM.ApiKey.default", "old-llm-secret");
        writer.Save("E-Detection.Desktop.Ntfy.Token", "ntfy-secret");
        writer.Save("E-Detection.Desktop.PushChannel.channel-1", "push-secret");
        var service = new SecureCredentialService(new FileSecretVault(_root));

        Assert.True(service.HasAnySavedSecret());
        PushChannelCredentialMaintenance.ClearAll(service);
        Assert.False(service.HasAnySavedSecret());
        Assert.Empty(service.Vault.EnumerateResources());
        Assert.Equal("", service.GetNtfyToken());
        Assert.Equal("", service.GetPushChannelSecret("channel-1", PushCredentialSlot.Primary));
        Assert.False(service.Vault.Has("E-Detection.Desktop.LLM.ApiKey.default"));
    }

    [Fact]
    public void ClearAllSavedSecretsDeletesEverythingButKeepsMarker()
    {
        var writer = new FileSecretVault(_root);
        writer.Save("E-Detection.Desktop.LLM.ApiKey.default", "old-llm-secret");
        writer.Save("E-Detection.Desktop.PushChannel.channel-1", "push-secret");
        File.WriteAllText(writer.MarkerPath, "migrated");
        var service = new SecureCredentialService(new FileSecretVault(_root));

        Assert.True(service.HasAnySavedSecret());
        service.ClearAllSavedSecrets();

        Assert.False(service.HasAnySavedSecret());
        Assert.Empty(service.Vault.EnumerateResources());
        Assert.True(File.Exists(service.Vault.MarkerPath));
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
            {
                Directory.Delete(_root, recursive: true);
            }
        }
        catch
        {
        }
    }
}
