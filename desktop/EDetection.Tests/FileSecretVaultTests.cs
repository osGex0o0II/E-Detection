using System.Text;
using System.Text.Json;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class FileSecretVaultTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "edetection-secret-vault-tests",
        Guid.NewGuid().ToString("N"));

    public FileSecretVaultTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void RoundTripKeepsOuterEnvelopeAndNeverStoresPlaintext()
    {
        var vault = new FileSecretVault(_root);
        const string resource = "E-Detection.Desktop.PushChannel.test-channel";
        const string secret = "sk-test-only-secret";

        vault.Save(resource, secret);

        Assert.Equal(secret, vault.Get(resource));
        Assert.True(vault.Has(resource));
        Assert.Equal([resource], vault.EnumerateResources());
        Assert.True(File.Exists(vault.StorePath));
        Assert.Empty(Directory.EnumerateFiles(_root, "secrets.dat.*.tmp"));

        var raw = File.ReadAllText(vault.StorePath);
        Assert.DoesNotContain(secret, raw, StringComparison.Ordinal);
        Assert.DoesNotContain(resource, raw, StringComparison.Ordinal);

        using var envelope = JsonDocument.Parse(raw);
        Assert.Equal(1, envelope.RootElement.GetProperty("v").GetInt32());
        Assert.Equal("dpapi-currentuser", envelope.RootElement.GetProperty("alg").GetString());
        Assert.False(string.IsNullOrWhiteSpace(envelope.RootElement.GetProperty("data").GetString()));

        vault.Remove(resource);
        Assert.False(vault.Has(resource));
        Assert.Equal("", vault.Get(resource));
    }

    [Fact]
    public void RemovingAMissingResourceDoesNotCreateAnEmptyStore()
    {
        var vault = new FileSecretVault(_root);

        vault.Remove("E-Detection.Desktop.Ntfy.Token");

        Assert.False(File.Exists(vault.StorePath));
    }

    [Fact]
    public void DamagedEnvelopeIsRenamedToCorruptAndTheStoreStartsEmpty()
    {
        var vault = new FileSecretVault(_root);
        File.WriteAllText(vault.StorePath, "{not valid json");

        Assert.Equal("", vault.Get("E-Detection.Desktop.Ntfy.Token"));
        Assert.False(File.Exists(vault.StorePath));
        Assert.Single(Directory.EnumerateFiles(_root, "secrets.dat.corrupt-*"));
    }

    [Fact]
    public void UnsupportedVersionIsQuarantinedInsteadOfInterpreted()
    {
        var vault = new FileSecretVault(_root);
        File.WriteAllText(
            vault.StorePath,
            """{"v":2,"alg":"dpapi-currentuser","data":"AAAA"}""");

        Assert.Empty(vault.EnumerateResources());
        Assert.False(File.Exists(vault.StorePath));
        Assert.Single(Directory.EnumerateFiles(_root, "secrets.dat.corrupt-*"));
    }

    [Fact]
    public void OversizedSecretIsRejectedBeforeWriting()
    {
        var vault = new FileSecretVault(_root);
        var oversized = new string('a', FileSecretVault.MaxSecretBytes + 1);

        var exception = Assert.Throws<SecretVaultException>(
            () => vault.Save("E-Detection.Desktop.PushChannel.test", oversized));

        Assert.Equal("secret-too-large", exception.Code);
        Assert.False(File.Exists(vault.StorePath));
    }

    [Fact]
    public void OversizedFileIsQuarantined()
    {
        var vault = new FileSecretVault(_root);
        File.WriteAllBytes(vault.StorePath, new byte[FileSecretVault.MaxFileBytes + 1]);

        Assert.Empty(vault.EnumerateResources());
        Assert.False(File.Exists(vault.StorePath));
        Assert.Single(Directory.EnumerateFiles(_root, "secrets.dat.corrupt-*"));
    }

    [Fact]
    public void DpapiProtectFailureReportsReadableCodeAndDoesNotWrite()
    {
        var vault = new FileSecretVault(
            _root,
            protect: _ => throw new PlatformNotSupportedException("no dpapi"));

        var exception = Assert.Throws<SecretVaultException>(
            () => vault.Save("E-Detection.Desktop.Ntfy.Token", "secret"));

        Assert.Equal("dpapi-unavailable", exception.Code);
        Assert.Contains("系统数据保护不可用", exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(vault.StorePath));
    }

    [Fact]
    public void DpapiUnprotectFailureIsReadableAndKeepsTheFile()
    {
        var writer = new FileSecretVault(_root);
        writer.Save("E-Detection.Desktop.Ntfy.Token", "secret");
        var reader = new FileSecretVault(
            _root,
            unprotect: _ => throw new System.Security.Cryptography.CryptographicException(
                "different user"));

        var exception = Assert.Throws<SecretVaultException>(
            () => reader.Get("E-Detection.Desktop.Ntfy.Token"));

        Assert.Equal("dpapi-unavailable", exception.Code);
        Assert.Contains("其他 Windows 用户", exception.Message, StringComparison.Ordinal);
        Assert.True(File.Exists(reader.StorePath));
    }

    [Fact]
    public void ClearAllDeletesTheFileButLeavesTheMigrationMarker()
    {
        var vault = new FileSecretVault(_root);
        vault.Save("E-Detection.Desktop.Bark.DeviceKey", "secret");
        File.WriteAllText(vault.MarkerPath, "migrated");

        vault.ClearAll();

        Assert.False(File.Exists(vault.StorePath));
        Assert.True(File.Exists(vault.MarkerPath));
        Assert.Empty(vault.EnumerateResources());
    }

    [Fact]
    public void LegacyLlmOnlyStoreIsCleanedOnFirstLoadAndLeavesNoStore()
    {
        var writer = new FileSecretVault(_root);
        writer.Save("E-Detection.Desktop.LLM.ApiKey.default", "old-llm-secret");
        File.WriteAllText(writer.MarkerPath, "migrated");

        var reader = new FileSecretVault(_root);

        Assert.Empty(reader.EnumerateResources());
        Assert.False(reader.Has("E-Detection.Desktop.LLM.ApiKey.default"));
        Assert.Equal("", reader.Get("E-Detection.Desktop.LLM.ApiKey.default"));
        Assert.False(File.Exists(reader.StorePath));
        Assert.True(File.Exists(reader.MarkerPath));
    }

    [Fact]
    public void LegacyLlmMixedStoreCleanupKeepsPushSecretsAndLeavesNoLlmResidue()
    {
        const string ntfy = "E-Detection.Desktop.Ntfy.Token";
        const string push = "E-Detection.Desktop.PushChannel.channel-1";
        var writer = new FileSecretVault(_root);
        writer.Save("E-Detection.Desktop.LLM.ApiKey.default", "old-llm-secret");
        writer.Save(ntfy, "ntfy-secret");
        writer.Save(push, "push-secret");

        var reader = new FileSecretVault(_root);
        var source = new EmptyLegacySource();
        Assert.False(LegacySecretMigration.Migrate(reader, source));

        // Startup migration marks the existing store without touching it; the
        // first read cleans only legacy LLM keys and keeps push credentials.
        Assert.True(reader.MarkerExists);
        Assert.Equal([ntfy, push], reader.EnumerateResources());
        Assert.Equal("ntfy-secret", reader.Get(ntfy));
        Assert.Equal("push-secret", reader.Get(push));
        Assert.False(reader.Has("E-Detection.Desktop.LLM.ApiKey.default"));

        reader.Remove(ntfy);
        reader.Remove(push);
        var fresh = new FileSecretVault(_root);
        Assert.Empty(fresh.EnumerateResources());
    }

    [Fact]
    public void SerializedStoreStaysUnderTheFileBudgetForManySmallSecrets()
    {
        var vault = new FileSecretVault(_root);
        for (var index = 0; index < 40; index++)
        {
            vault.Save(
                $"E-Detection.Desktop.PushChannel.channel-{index}",
                Convert.ToBase64String(Encoding.UTF8.GetBytes(new string('x', 64))));
        }

        Assert.True(new FileInfo(vault.StorePath).Length <= FileSecretVault.MaxFileBytes);
        Assert.Equal(40, vault.EnumerateResources().Count);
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

    private sealed class EmptyLegacySource : ILegacyCredentialSource
    {
        public IReadOnlyList<ILegacyCredential> Enumerate() => [];
    }
}
