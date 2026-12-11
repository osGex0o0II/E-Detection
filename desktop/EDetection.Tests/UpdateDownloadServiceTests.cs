using System.Net;
using System.Net.Http.Headers;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdateDownloadServiceTests
{
    [Fact]
    public async Task Download_VerifiesDigestAndMovesTheTemporaryFile()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal("gh-proxy.com", request.RequestUri!.Host);
            return TestResponses.Binary(payload);
        });

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.True(result.IntegrityVerified);
        Assert.False(result.PublisherVerified);
        Assert.Equal("gh-proxy-com", result.SourceId);
        Assert.Equal(payload, await File.ReadAllBytesAsync(result.FilePath, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(result.FilePath + ".download"));
    }

    [Fact]
    public async Task Download_FallsBackToTheOfficialUrlAfterMirrorFailure()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.Status(HttpStatusCode.ServiceUnavailable)
                : TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror(), UpdateTestData.Official()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal("github", result.SourceId);
    }

    [Fact]
    public async Task Download_RejectsHtmlFromAMirrorAndUsesTheNextSource()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.Html("<html>not an installer</html>")
                : TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror(), UpdateTestData.Official()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal("github", result.SourceId);
    }

    [Fact]
    public async Task Download_RejectsContentLengthThatDiffersFromOfficialSize()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.Binary(payload, contentLength: payload.Length + 1)
                : TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror(), UpdateTestData.Official()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal("github", result.SourceId);
    }

    [Fact]
    public async Task Download_FallsBackToTheOfficialUrlAfterMalformedRedirect()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.MalformedRedirect("https://[invalid")
                : TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror(), UpdateTestData.Official()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal("github", result.SourceId);
    }

    [Fact]
    public async Task Download_RejectsMissingContentLengthAndUsesTheNextSource()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.BinaryWithoutContentLength(payload)
                : TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror(), UpdateTestData.Official()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal("github", result.SourceId);
    }

    [Fact]
    public async Task Download_WithoutDigestOrOfficialChecksumStopsBeforeAnyRequest()
    {
        using var directory = new TemporaryDirectory();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(_ => throw new InvalidOperationException("must not download"));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(16),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(UpdateDownloadFailureKind.DigestUnavailable, result.FailureKind);
        Assert.Empty(handler.Requests);
        Assert.Empty(Directory.GetFiles(directory.Path));
    }

    [Fact]
    public async Task Download_UsesTheOfficialChecksumAssetWhenTheApiHasNoDigest()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith(".sha256.txt", StringComparison.Ordinal))
            {
                return TestResponses.Text(
                    $"{UpdateTestData.Sha256(payload)["sha256:".Length..]}  {UpdateTestData.InstallerName}");
            }

            return TestResponses.Binary(payload);
        });

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(
                payload.Length,
                digest: "",
                checksumUrl: UpdateTestData.ChecksumUrl),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Download_StopsWhenTheOfficialChecksumAssetHasNoUsableDigest()
    {
        using var directory = new TemporaryDirectory();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(_ => TestResponses.Text("not a checksum"));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(16, digest: "", checksumUrl: UpdateTestData.ChecksumUrl),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(UpdateDownloadFailureKind.ChecksumUnavailable, result.FailureKind);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Download_RetriesTheOfficialSourceAfterMirrorDigestMismatch()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var wrong = Payload().Reverse().ToArray();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.Binary(wrong)
                : TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror(), UpdateTestData.Official()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal("github", result.SourceId);
        Assert.False(File.Exists(result.FilePath + ".download"));
    }

    [Fact]
    public async Task Download_FollowsUpToFiveHttpsRedirects()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.Redirect("https://cdn.example.test/installer")
                : TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Contains(
            handler.Requests,
            request => request.Uri.Host == "cdn.example.test");
    }

    [Fact]
    public async Task Download_RejectsMoreThanFiveRedirects()
    {
        using var directory = new TemporaryDirectory();
        var service = new UpdateDownloadService();
        var redirects = 0;
        var handler = new StubHttpMessageHandler(_ =>
            TestResponses.Redirect($"https://cdn.example.test/{++redirects}"));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(16, UpdateTestData.Sha256(Payload())),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Contains("重定向", result.Message, StringComparison.Ordinal);
        Assert.Equal(6, handler.Requests.Count);
    }

    [Fact]
    public async Task Download_RejectsNonHttpsRedirectTargetsAndUserInfo()
    {
        using var directory = new TemporaryDirectory();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(_ =>
            TestResponses.Redirect("http://cdn.example.test/installer"));

        var redirectResult = await service.DownloadAsync(
            UpdateTestData.Metadata(16, UpdateTestData.Sha256(Payload())),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(redirectResult.Success);

        var userInfoSource = new UpdateDownloadSource(
            "userinfo",
            "userinfo",
            new Uri("https://user:pass@gh-proxy.com/" + UpdateTestData.InstallerUrl),
            IsOfficial: false);
        var userInfoResult = await service.DownloadAsync(
            UpdateTestData.Metadata(16, UpdateTestData.Sha256(Payload())),
            [userInfoSource],
            directory.Path,
            new StubHttpMessageHandler(_ => throw new InvalidOperationException("must not download")),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.False(userInfoResult.Success);
    }

    [Fact]
    public async Task Download_ResumesAPartialTemporaryFileWithRange()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var finalPath = Path.Combine(directory.Path, UpdateTestData.InstallerName);
        var tempPath = finalPath + ".download";
        await File.WriteAllBytesAsync(tempPath, payload[..12], TestContext.Current.CancellationToken);
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(request =>
        {
            Assert.Equal("bytes=12-", request.Headers.Range?.ToString());
            var response = TestResponses.Binary(
                payload[12..],
                statusCode: HttpStatusCode.PartialContent);
            response.Content.Headers.ContentRange = new ContentRangeHeaderValue(12, 15, 16);
            return response;
        });

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.Equal(payload, await File.ReadAllBytesAsync(finalPath, TestContext.Current.CancellationToken));
        Assert.False(File.Exists(tempPath));
    }

    [Fact]
    public async Task Download_DoesNotLeaveTemporaryOrFinalFilesAfterIntegrityFailure()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var wrong = Payload().Reverse().ToArray();
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(_ => TestResponses.Binary(wrong));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload)),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.False(File.Exists(Path.Combine(directory.Path, UpdateTestData.InstallerName)));
        Assert.False(File.Exists(Path.Combine(directory.Path, UpdateTestData.InstallerName + ".download")));
    }

    [Fact]
    public async Task Download_AtomicallyReplacesAnExistingInstaller()
    {
        using var directory = new TemporaryDirectory();
        var payload = Payload();
        var finalPath = Path.Combine(directory.Path, UpdateTestData.InstallerName);
        await File.WriteAllTextAsync(finalPath, "old", TestContext.Current.CancellationToken);
        var service = new UpdateDownloadService();
        var handler = new StubHttpMessageHandler(_ => TestResponses.Binary(payload));

        var result = await service.DownloadAsync(
            UpdateTestData.Metadata(payload.Length, UpdateTestData.Sha256(payload), immutable: false),
            [UpdateTestData.Mirror()],
            directory.Path,
            handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(result.Success, result.Message);
        Assert.False(result.IsImmutable);
        Assert.Equal(payload, await File.ReadAllBytesAsync(finalPath, TestContext.Current.CancellationToken));
    }

    private static byte[] Payload() =>
        Enumerable.Range(0, 16).Select(index => (byte)index).ToArray();
}
