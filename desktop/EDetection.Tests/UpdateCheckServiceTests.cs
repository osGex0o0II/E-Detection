using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdateCheckServiceTests
{
    private const string ManifestUrl = "https://raw.githubusercontent.com/osGex0o0II/E-Detection/main/updates/latest.json";
    private const string ApiUrl = "https://api.github.com/repos/osGex0o0II/E-Detection/releases/latest";
    private const string LatestPageUrl = "https://github.com/osGex0o0II/E-Detection/releases/latest";
    private const string AtomUrl = "https://github.com/osGex0o0II/E-Detection/releases.atom";
    private const string InstallerName = "E-Detection-Setup.exe";
    private const string InstallerUrl =
        "https://github.com/osGex0o0II/E-Detection/releases/download/v2.0.5/E-Detection-Setup.exe";

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task PublishedManifestSupportsRateLimitedClients(HttpStatusCode status)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "../../../../../updates/latest.json");
        var json = File.ReadAllText(path);
        using var manifest = JsonDocument.Parse(json);
        var tag = Environment.GetEnvironmentVariable("OTA_EXPECTED_TAG")
            ?? manifest.RootElement.GetProperty("tag_name").GetString()!;
        var asset = manifest.RootElement.GetProperty("assets").EnumerateArray().Single();
        using var directory = new TemporaryDirectory();
        foreach (var current in new[] { "2.5.1", tag[1..] })
        {
            var handler = new StubHttpMessageHandler(request =>
            {
                if (request.RequestUri!.AbsoluteUri == ApiUrl)
                {
                    return TestResponses.Status(status);
                }

                Assert.Equal(ManifestUrl, request.RequestUri.AbsoluteUri);
                return TestResponses.Json(json);
            });
            var result = await CreateService(directory).CheckLatestAsync(
                current, handler, TestContext.Current.CancellationToken);

            Assert.Equal("github-manifest", result.SourceId);
            Assert.Equal(tag, result.ReleaseTag);
            Assert.Equal(current == "2.5.1", result.IsUpdateAvailable);
            Assert.True(UpdateTrustPolicy.IsVerifiedRelease(result));
            Assert.Equal(asset.GetProperty("size").GetInt64(), result.InstallerSize);
            Assert.Equal(asset.GetProperty("digest").GetString(), result.InstallerDigest);
            Assert.Equal(asset.GetProperty("browser_download_url").GetString(), result.InstallerDownloadUrl);
            Assert.Equal(2, handler.Requests.Count);
        }
    }

    [Fact]
    public async Task CheckLatest_ReadsOfficialMetadataAndCachesEtag()
    {
        using var directory = new TemporaryDirectory();
        var bytes = "setup"u8.ToArray();
        var digest = $"sha256:{Convert.ToHexString(SHA256.HashData(bytes))}";
        var service = CreateService(directory);
        var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal(ApiUrl, request.RequestUri!.AbsoluteUri);
            return TestResponses.Json(BuildReleaseJson(bytes.LongLength, digest), "\"etag-1\"");
        });

        var result = await service.CheckLatestAsync(
            "2.0.4",
            handler,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("2.0.5", result.LatestVersion);
        Assert.Equal("v2.0.5", result.ReleaseTag);
        Assert.Equal(InstallerName, result.InstallerName);
        Assert.Equal(InstallerUrl, result.InstallerDownloadUrl);
        Assert.Equal(digest, result.InstallerDigest);
        Assert.Equal(bytes.LongLength, result.InstallerSize);
        Assert.True(result.IsImmutable);
        Assert.Equal(UpdateTrustPolicy.OfficialApiTrust, result.MetadataTrust);
        Assert.Equal("github-api", result.SourceId);
        Assert.True(result.HasChecksumAsset);
        Assert.Contains("自动检查更新", result.ReleaseNotes, StringComparison.Ordinal);
        Assert.DoesNotContain("#", result.ReleaseNotes, StringComparison.Ordinal);

        var request = Assert.Single(handler.Requests);
        Assert.Contains("application/vnd.github+json", request.Accept, StringComparison.Ordinal);
        Assert.StartsWith("EDetection-Desktop/", request.UserAgent, StringComparison.Ordinal);
        Assert.Equal("2022-11-28", request.GitHubApiVersion);

        var cache = new UpdateCacheStore(Path.Combine(directory.Path, "update-cache.json")).Load();
        Assert.Equal("\"etag-1\"", cache.ETag);
        Assert.Equal("v2.0.5", cache.Release?.ReleaseTag);
        Assert.Contains("自动检查更新", cache.Release?.ReleaseNotes ?? "", StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckLatest_UsesConditionalRequestAndAcceptsNotModified()
    {
        using var directory = new TemporaryDirectory();
        var bytes = "setup"u8.ToArray();
        var digest = $"sha256:{Convert.ToHexString(SHA256.HashData(bytes))}";
        var service = CreateService(directory);
        var callCount = 0;
        var handler = new StubHttpMessageHandler(request =>
        {
            callCount++;
            if (callCount == 1)
            {
                return TestResponses.Json(BuildReleaseJson(bytes.LongLength, digest), "\"etag-1\"");
            }

            Assert.Equal("\"etag-1\"", request.Headers.TryGetValues("If-None-Match", out var values)
                ? string.Join(",", values)
                : "");
            return TestResponses.Status(HttpStatusCode.NotModified);
        });

        var first = await service.CheckLatestAsync(
            "2.0.5",
            handler,
            TestContext.Current.CancellationToken);
        var second = await service.CheckLatestAsync(
            "2.0.5",
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal(first.InstallerDownloadUrl, second.InstallerDownloadUrl);
        Assert.Equal(first.ReleaseNotes, second.ReleaseNotes);
        Assert.Contains("自动检查更新", second.ReleaseNotes, StringComparison.Ordinal);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task RateLimitUsesVerifiedManifestWithoutRedirect(HttpStatusCode status)
    {
        using var directory = new TemporaryDirectory();
        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri == ApiUrl)
            {
                return TestResponses.Status(status);
            }

            Assert.Equal(ManifestUrl, request.RequestUri.AbsoluteUri);
            return TestResponses.Json(BuildReleaseJson(71085412, "sha256:" + new string('a', 64)));
        });
        var result = await CreateService(directory).CheckLatestAsync(
            "2.0.4", handler, TestContext.Current.CancellationToken);

        Assert.True(UpdateTrustPolicy.IsVerifiedRelease(result));
        Assert.Equal(71085412, result.InstallerSize);
        Assert.NotNull(result.PublishedAt);
        Assert.Contains("自动检查更新", result.ReleaseNotes);
        Assert.Empty(result.Notice);
        Assert.Equal(2, handler.Requests.Count);
        Assert.False(UpdateTrustPolicy.IsVerifiedRelease(result with { IsImmutable = false }));
        Assert.False(UpdateTrustPolicy.IsVerifiedRelease(result with { InstallerDigest = "" }));
        Assert.False(UpdateTrustPolicy.IsVerifiedRelease(result with { ReleaseTag = "v2.0.6" }));
        Assert.False(UpdateTrustPolicy.IsVerifiedRelease(result with { InstallerDownloadUrl = InstallerUrl + "?other" }));
        Assert.False(UpdateTrustPolicy.IsVerifiedRelease(result with { MetadataTrust = UpdateTrustPolicy.OfficialCacheTrust }));
    }

    [Fact]
    public async Task CheckLatest_RateLimitFallsBackToOfficialPageOnceAndDoesNotLoop()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri == ApiUrl)
            {
                var response = TestResponses.Status(HttpStatusCode.Forbidden);
                response.Headers.TryAddWithoutValidation("x-ratelimit-remaining", "0");
                response.Headers.TryAddWithoutValidation(
                    "x-ratelimit-reset",
                    DateTimeOffset.UtcNow.AddMinutes(2).ToUnixTimeSeconds().ToString());
                return response;
            }

            if (request.RequestUri.AbsoluteUri == ManifestUrl)
            {
                return TestResponses.Json(BuildReleaseJson(12, "malformed"));
            }

            Assert.Equal(LatestPageUrl, request.RequestUri.AbsoluteUri);
            return TestResponses.Redirect(
                "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.5");
        });

        var result = await service.CheckLatestAsync(
            "2.0.4",
            handler,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("v2.0.5", result.ReleaseTag);
        Assert.False(result.HasInstallerDownload);
        Assert.Equal(UpdateTrustPolicy.OfficialPageTrust, result.MetadataTrust);
        Assert.Equal("github-page", result.SourceId);
        Assert.Contains("限流", result.Notice, StringComparison.Ordinal);
        Assert.Equal(1, handler.Requests.Count(request => request.Uri.AbsoluteUri == ApiUrl));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task CheckLatest_ApiFailureFallsBackToOfficialAtomFeed()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri == ApiUrl)
            {
                throw new HttpRequestException("blocked");
            }

            if (request.RequestUri.AbsoluteUri is LatestPageUrl or ManifestUrl)
            {
                return TestResponses.Html("<html>release</html>");
            }

            Assert.Equal(AtomUrl, request.RequestUri.AbsoluteUri);
            return TestResponses.Text(
                """
                <feed xmlns="http://www.w3.org/2005/Atom">
                  <entry>
                    <title>v2.0.5</title>
                    <link rel="alternate" href="https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.5" />
                    <updated>2026-12-01T08:00:00Z</updated>
                  </entry>
                </feed>
                """,
                "application/atom+xml");
        });

        var result = await service.CheckLatestAsync(
            "2.0.4",
            handler,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsUpdateAvailable);
        Assert.Equal("v2.0.5", result.ReleaseTag);
        Assert.Equal(UpdateTrustPolicy.OfficialPageTrust, result.MetadataTrust);
        Assert.NotNull(result.PublishedAt);
    }

    [Fact]
    public async Task CheckLatest_WhenAllOfficialEndpointsFailUsesFreshOfficialCache()
    {
        using var directory = new TemporaryDirectory();
        var bytes = "setup"u8.ToArray();
        var service = CreateService(directory);
        var initial = new StubHttpMessageHandler(_ =>
            TestResponses.Json(
                BuildReleaseJson(bytes.LongLength, $"sha256:{Convert.ToHexString(SHA256.HashData(bytes))}"),
                "\"etag-1\""));
        await service.CheckLatestAsync("2.0.4", initial, TestContext.Current.CancellationToken);

        var failing = new StubHttpMessageHandler(_ => throw new HttpRequestException("offline"));
        var result = await service.CheckLatestAsync(
            "2.0.4",
            failing,
            TestContext.Current.CancellationToken);

        Assert.Equal(UpdateTrustPolicy.OfficialCacheTrust, result.MetadataTrust);
        Assert.Equal("github-cache", result.SourceId);
        Assert.Equal(InstallerUrl, result.InstallerDownloadUrl);
        Assert.Contains("官方缓存", result.Notice, StringComparison.Ordinal);
        Assert.True(UpdateTrustPolicy.CanAutoDownload(result));
    }

    [Fact]
    public async Task CheckLatest_ExpiredCacheIsNotUsedAsATrustRoot()
    {
        using var directory = new TemporaryDirectory();
        var cachePath = Path.Combine(directory.Path, "update-cache.json");
        var bytes = "setup"u8.ToArray();
        var service = CreateService(directory);
        var initial = new StubHttpMessageHandler(_ =>
            TestResponses.Json(
                BuildReleaseJson(bytes.LongLength, $"sha256:{Convert.ToHexString(SHA256.HashData(bytes))}"),
                "\"etag-1\""));
        await service.CheckLatestAsync("2.0.4", initial, TestContext.Current.CancellationToken);

        var node = JsonNode.Parse(File.ReadAllText(cachePath))!.AsObject();
        node["lastCheckedUtc"] = DateTimeOffset.UtcNow.AddHours(-25);
        File.WriteAllText(cachePath, node.ToJsonString());

        var failing = new StubHttpMessageHandler(_ => throw new HttpRequestException("offline"));
        var exception = await Assert.ThrowsAsync<UpdateCheckException>(
            () => service.CheckLatestAsync(
                "2.0.4",
                failing,
                TestContext.Current.CancellationToken));

        Assert.False(string.IsNullOrWhiteSpace(exception.Message));
    }

    [Fact]
    public async Task CheckLatest_RequiresTheExactInstallerAssetName()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        var json = """
            {
              "tag_name": "v2.0.5",
              "name": "v2.0.5",
              "html_url": "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.5",
              "immutable": false,
              "assets": [
                {
                  "name": "E-Detection-Setup-portable.exe",
                  "browser_download_url": "https://github.com/osGex0o0II/E-Detection/releases/download/v2.0.5/E-Detection-Setup-portable.exe",
                  "size": 100,
                  "digest": "sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA"
                }
              ]
            }
            """;
        var handler = new StubHttpMessageHandler(_ => TestResponses.Json(json));

        var result = await service.CheckLatestAsync(
            "2.0.4",
            handler,
            TestContext.Current.CancellationToken);

        Assert.True(result.IsUpdateAvailable);
        Assert.False(result.HasInstallerDownload);
        Assert.False(UpdateTrustPolicy.CanAutoDownload(result));
    }

    [Fact]
    public async Task CheckLatest_FallsBackToMarkdownBodyWhenBodyTextIsMissing()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        var json = """
            {
              "tag_name": "v2.0.5",
              "name": "v2.0.5",
              "html_url": "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.5",
              "body": "## 更新\n- **确认后**再下载",
              "assets": []
            }
            """;
        var handler = new StubHttpMessageHandler(_ => TestResponses.Json(json));

        var result = await service.CheckLatestAsync(
            "2.0.4",
            handler,
            TestContext.Current.CancellationToken);

        Assert.Contains("确认后再下载", result.ReleaseNotes, StringComparison.Ordinal);
        Assert.DoesNotContain("#", result.ReleaseNotes, StringComparison.Ordinal);
        Assert.DoesNotContain("**", result.ReleaseNotes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckLatest_PageFallbackLeavesReleaseNotesEmpty()
    {
        using var directory = new TemporaryDirectory();
        var service = CreateService(directory);
        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsoluteUri == ApiUrl)
            {
                throw new HttpRequestException("blocked");
            }

            if (request.RequestUri.AbsoluteUri == ManifestUrl)
            {
                return TestResponses.Status(HttpStatusCode.NotFound);
            }

            if (request.RequestUri.AbsoluteUri == LatestPageUrl)
            {
                return TestResponses.Redirect(
                    "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.5");
            }

            Assert.Fail($"Unexpected request: {request.RequestUri}");
            return TestResponses.Status(HttpStatusCode.NotFound);
        });

        var result = await service.CheckLatestAsync(
            "2.0.4",
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal("github-page", result.SourceId);
        Assert.Equal("", result.ReleaseNotes);
    }

    private static UpdateCheckService CreateService(TemporaryDirectory directory) =>
        new(new UpdateCacheStore(Path.Combine(directory.Path, "update-cache.json")));

    private static string BuildReleaseJson(long size, string digest) =>
        $$"""
          {
            "tag_name": "v2.0.5",
            "name": "E-Detection 2.0.5",
            "html_url": "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.5",
            "published_at": "2026-12-01T08:00:00Z",
            "immutable": true,
            "body_text": "### 修复\n- 自动检查更新\n\n- 更新前先确认下载",
            "assets": [
              {
                "name": "{{InstallerName}}",
                "browser_download_url": "{{InstallerUrl}}",
                "size": {{size}},
                "digest": "{{digest}}"
              },
              {
                "name": "{{InstallerName}}.sha256.txt",
                "browser_download_url": "{{InstallerUrl}}.sha256.txt",
                "size": 128
              }
            ]
          }
          """;
}

internal sealed class TemporaryDirectory : IDisposable
{
    public TemporaryDirectory()
    {
        Path = System.IO.Path.Combine(
            System.IO.Path.GetTempPath(),
            "EDetectionTests",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
