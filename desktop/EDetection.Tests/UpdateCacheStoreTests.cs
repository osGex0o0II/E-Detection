using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdateCacheStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsOfficialMetadataAndEtag()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "update-cache.json");
        var store = new UpdateCacheStore(path);
        var metadata = UpdateTestData.Metadata(
            size: 42,
            digest: "sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA") with
        {
            ReleaseNotes = "修复更新确认流程",
        };

        store.Save(metadata, "\"etag\"", DateTimeOffset.UtcNow);

        Assert.True(store.TryGetRelease(
            UpdateCacheStore.MaxMetadataAge,
            DateTimeOffset.UtcNow,
            out var release,
            out var checkedAt));
        Assert.Equal("v2.0.5", release.ReleaseTag);
        Assert.Equal(42, release.InstallerSize);
        Assert.Equal("修复更新确认流程", release.ReleaseNotes);
        Assert.True(checkedAt > DateTimeOffset.UtcNow.AddMinutes(-1));

        var document = store.Load();
        Assert.Equal("\"etag\"", document.ETag);
    }

    [Fact]
    public void ExpiredOrMalformedCache_IsIgnored()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "update-cache.json");
        File.WriteAllText(path, "{not json");
        var store = new UpdateCacheStore(path);

        Assert.False(store.TryGetRelease(
            UpdateCacheStore.MaxMetadataAge,
            DateTimeOffset.UtcNow,
            out _,
            out _));

        store.Save(
            UpdateTestData.Metadata(
                digest: "sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"),
            "\"etag\"",
            DateTimeOffset.UtcNow.AddHours(-25));
        Assert.False(store.TryGetRelease(
            UpdateCacheStore.MaxMetadataAge,
            DateTimeOffset.UtcNow,
            out _,
            out _));
    }

    [Fact]
    public void CacheContainsNoCredentialOrMirrorMaterial()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "update-cache.json");
        var store = new UpdateCacheStore(path);
        store.Save(UpdateTestData.Metadata(digest: "sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"),
            "\"etag\"",
            DateTimeOffset.UtcNow);

        var json = File.ReadAllText(path);
        Assert.DoesNotContain("gh-proxy", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("user", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DefaultCacheLivesBesideSettings()
    {
        Assert.EndsWith(
            Path.Combine("E-Detection", "Desktop", "update-cache.json"),
            UpdateCacheStore.DefaultCachePath,
            StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void InvalidInstallerMetadata_IsNotWritten()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "update-cache.json");
        var store = new UpdateCacheStore(path);
        var metadata = UpdateTestData.Metadata(
            digest: "sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA") with
        {
            InstallerName = "other.exe",
        };

        store.Save(metadata, "\"etag\"", DateTimeOffset.UtcNow);

        Assert.False(File.Exists(path));
    }
}
