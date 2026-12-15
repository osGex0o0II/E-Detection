using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class LegacySecretMigrationTests : IDisposable
{
    private readonly string _root = Path.Combine(
        Path.GetTempPath(),
        "edetection-secret-migration-tests",
        Guid.NewGuid().ToString("N"));

    public LegacySecretMigrationTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void SuccessfulMigrationWritesVerifiesRemovesAndMarks()
    {
        var vault = new FileSecretVault(_root);
        var source = new FakeSource(
            new FakeCredential("E-Detection.Desktop.PushChannel.channel-1", "push-old"),
            new FakeCredential("E-Detection.Desktop.Ntfy.Token", "ntfy-old"));

        Assert.True(LegacySecretMigration.Migrate(vault, source));

        Assert.Equal("push-old", vault.Get("E-Detection.Desktop.PushChannel.channel-1"));
        Assert.Equal("ntfy-old", vault.Get("E-Detection.Desktop.Ntfy.Token"));
        Assert.All(source.Credentials, credential => Assert.True(credential.Removed));
        Assert.True(vault.MarkerExists);
    }

    [Fact]
    public void SecondRunIsIdempotentAndDoesNotReadTheLockerAgain()
    {
        var vault = new FileSecretVault(_root);
        var source = new FakeSource(
            new FakeCredential("E-Detection.Desktop.Ntfy.Token", "ntfy-old"));

        Assert.True(LegacySecretMigration.Migrate(vault, source));
        Assert.False(LegacySecretMigration.Migrate(vault, source));

        Assert.Equal(1, source.EnumerateCount);
        Assert.Equal("ntfy-old", vault.Get("E-Detection.Desktop.Ntfy.Token"));
    }

    [Fact]
    public void MarkerWithoutStoreNeverReimportsOldCredentials()
    {
        var vault = new FileSecretVault(_root);
        File.WriteAllText(vault.MarkerPath, "migrated");
        var source = new FakeSource(
            new FakeCredential("E-Detection.Desktop.Ntfy.Token", "must-not-return"));

        Assert.False(LegacySecretMigration.Migrate(vault, source));

        Assert.Equal(0, source.EnumerateCount);
        Assert.False(vault.StoreExists);
        Assert.False(source.Credentials[0].Removed);
    }

    [Fact]
    public void ReadFailureKeepsEveryOldCredentialAndWritesNoMarker()
    {
        var vault = new FileSecretVault(_root);
        var failing = new FakeCredential("E-Detection.Desktop.Ntfy.Token", "old")
        {
            ReadException = new InvalidOperationException("locked"),
        };
        var source = new FakeSource(
            new FakeCredential("E-Detection.Desktop.Bark.DeviceKey", "bark-old"),
            failing);

        Assert.False(LegacySecretMigration.Migrate(vault, source));

        Assert.False(vault.MarkerExists);
        Assert.All(source.Credentials, credential => Assert.False(credential.Removed));
    }

    [Fact]
    public void ImportFailureKeepsOldCredentialsAndWritesNoMarker()
    {
        var vault = new FileSecretVault(
            _root,
            protect: _ => throw new PlatformNotSupportedException("no dpapi"));
        var source = new FakeSource(
            new FakeCredential("E-Detection.Desktop.Ntfy.Token", "old"));

        Assert.False(LegacySecretMigration.Migrate(vault, source));

        Assert.False(vault.MarkerExists);
        Assert.False(source.Credentials[0].Removed);
    }

    [Fact]
    public void ExistingStoreWinsAndIsMarkedWithoutMergingTheLocker()
    {
        var vault = new FileSecretVault(_root);
        vault.Save("E-Detection.Desktop.Ntfy.Token", "current");
        var source = new FakeSource(
            new FakeCredential("E-Detection.Desktop.Ntfy.Token", "old"));

        Assert.False(LegacySecretMigration.Migrate(vault, source));

        Assert.Equal("current", vault.Get("E-Detection.Desktop.Ntfy.Token"));
        Assert.Equal(0, source.EnumerateCount);
        Assert.True(vault.MarkerExists);
    }

    [Fact]
    public void LegacyLlmOnlyLockerEntriesAreRemovedWithoutMigration()
    {
        var vault = new FileSecretVault(_root);
        var llm = new FakeCredential("E-Detection.Desktop.LLM.ApiKey.default", "old-llm");
        var source = new FakeSource(llm);

        Assert.True(LegacySecretMigration.Migrate(vault, source));

        Assert.True(llm.Removed);
        Assert.True(vault.MarkerExists);
        Assert.False(vault.StoreExists);
        Assert.Equal("", vault.Get("E-Detection.Desktop.LLM.ApiKey.default"));
    }

    [Fact]
    public void LegacyLlmEntriesAreRemovedWhilePushEntriesStillMigrate()
    {
        var vault = new FileSecretVault(_root);
        var llm = new FakeCredential("E-Detection.Desktop.LLM.ApiKey.default", "old-llm");
        var ntfy = new FakeCredential("E-Detection.Desktop.Ntfy.Token", "ntfy-old");
        var push = new FakeCredential("E-Detection.Desktop.PushChannel.channel-1", "push-old");
        var source = new FakeSource(llm, ntfy, push);

        Assert.True(LegacySecretMigration.Migrate(vault, source));

        Assert.True(llm.Removed);
        Assert.True(ntfy.Removed);
        Assert.True(push.Removed);
        Assert.Equal("", vault.Get("E-Detection.Desktop.LLM.ApiKey.default"));
        Assert.Equal("ntfy-old", vault.Get("E-Detection.Desktop.Ntfy.Token"));
        Assert.Equal("push-old", vault.Get("E-Detection.Desktop.PushChannel.channel-1"));
        Assert.Equal(
            ["E-Detection.Desktop.Ntfy.Token", "E-Detection.Desktop.PushChannel.channel-1"],
            vault.EnumerateResources());
        Assert.True(vault.MarkerExists);
    }

    [Fact]
    public void EmptyLockerIsMarkedOnce()
    {
        var vault = new FileSecretVault(_root);
        var source = new FakeSource();

        Assert.True(LegacySecretMigration.Migrate(vault, source));

        Assert.True(vault.MarkerExists);
        Assert.False(vault.StoreExists);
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

    private sealed class FakeSource(params FakeCredential[] credentials) : ILegacyCredentialSource
    {
        public List<FakeCredential> Credentials { get; } = [.. credentials];

        public int EnumerateCount { get; private set; }

        public IReadOnlyList<ILegacyCredential> Enumerate()
        {
            EnumerateCount++;
            return Credentials;
        }
    }

    private sealed class FakeCredential(string resource, string secret) : ILegacyCredential
    {
        public string Resource => resource;

        public Exception? ReadException { get; init; }

        public bool Removed { get; private set; }

        public string ReadSecret() =>
            ReadException is null ? secret : throw ReadException;

        public void Remove() => Removed = true;
    }
}
