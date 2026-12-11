using System.Net;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdateSourceSelectorTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-11T00:00:00Z");

    [Fact]
    public async Task SelectDownloadSources_PutsHealthyMirrorsBeforeOfficial()
    {
        var time = new ManualTimeProvider(Now);
        var selector = new UpdateSourceSelector(time);
        var handler = new StubHttpMessageHandler(request =>
        {
            var host = request.RequestUri!.Host;
            return host is "gh-proxy.com" or "ghfast.top"
                ? HealthyHead()
                : TestResponses.Status(HttpStatusCode.NotFound);
        });

        var sources = await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            ["gh-proxy-com", "ghfast-top", "github"],
            sources.Select(source => source.Id));
        Assert.DoesNotContain(sources, source => source.Id == "ghproxy-net");
        Assert.True(sources[^1].IsOfficial);
    }

    [Fact]
    public async Task SelectDownloadSources_FallsBackWhenTheFirstMirrorFails()
    {
        var selector = new UpdateSourceSelector(new ManualTimeProvider(Now));
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "ghfast.top"
                ? HealthyHead()
                : TestResponses.Status(HttpStatusCode.ServiceUnavailable));

        var sources = await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal(["ghfast-top", "github"], sources.Select(source => source.Id));
    }

    [Fact]
    public async Task SelectDownloadSources_RejectsHtmlAndSizeMismatch()
    {
        var selector = new UpdateSourceSelector(new ManualTimeProvider(Now));
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host switch
            {
                "gh-proxy.com" => TestResponses.Html("<html>proxy</html>"),
                "gh-proxy.org" => TestResponses.Binary([], contentLength: 17),
                _ => TestResponses.Status(HttpStatusCode.NotFound),
            });

        var sources = await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal(["github"], sources.Select(source => source.Id));
    }

    [Fact]
    public async Task SelectDownloadSources_SkipsANetworkOutageButKeepsOtherMirrors()
    {
        var selector = new UpdateSourceSelector(new ManualTimeProvider(Now));
        var handler = new StubHttpMessageHandler(request =>
        {
            if (request.RequestUri!.Host == "ghproxy.net")
            {
                throw new HttpRequestException("offline");
            }

            return HealthyHead();
        });

        var sources = await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            ["gh-proxy-com", "gh-proxy-org", "ghfast-top", "github"],
            sources.Select(source => source.Id));
    }

    [Fact]
    public async Task SelectDownloadSources_SkipsMirrorsWithMalformedRedirects()
    {
        var selector = new UpdateSourceSelector(new ManualTimeProvider(Now));
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.MalformedRedirect("https://[invalid")
                : HealthyHead());

        var sources = await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            ["gh-proxy-org", "ghfast-top", "ghproxy-net", "github"],
            sources.Select(source => source.Id));
    }

    [Fact]
    public async Task SelectDownloadSources_RejectsMissingOrOversizedContentLength()
    {
        var selector = new UpdateSourceSelector(new ManualTimeProvider(Now));
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host switch
            {
                "gh-proxy.com" => TestResponses.BinaryWithoutContentLength([]),
                "gh-proxy.org" => TestResponses.Binary([], contentLength: 1_000_000_000),
                _ => TestResponses.Status(HttpStatusCode.NotFound),
            });

        var sources = await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);

        Assert.Equal(["github"], sources.Select(source => source.Id));
    }

    [Fact]
    public async Task SelectDownloadSources_CachesHealthyMirrorsForTenMinutes()
    {
        var time = new ManualTimeProvider(Now);
        var selector = new UpdateSourceSelector(time);
        var handler = new StubHttpMessageHandler(_ => HealthyHead());

        await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);
        Assert.Equal(4, handler.Requests.Count);

        time.Advance(TimeSpan.FromMinutes(9));
        await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);
        Assert.Equal(4, handler.Requests.Count);

        time.Advance(TimeSpan.FromMinutes(2));
        await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);
        Assert.Equal(8, handler.Requests.Count);
    }

    [Fact]
    public async Task SelectDownloadSources_CachesFailedMirrorsForTwoMinutes()
    {
        var time = new ManualTimeProvider(Now);
        var selector = new UpdateSourceSelector(time);
        var handler = new StubHttpMessageHandler(request =>
            request.RequestUri!.Host == "gh-proxy.com"
                ? TestResponses.Status(HttpStatusCode.NotFound)
                : HealthyHead());

        await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);
        Assert.Equal(4, handler.Requests.Count);

        time.Advance(TimeSpan.FromMinutes(1));
        var cached = await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);
        Assert.Equal(4, handler.Requests.Count);
        Assert.DoesNotContain(cached, source => source.Id == "gh-proxy-com");

        time.Advance(TimeSpan.FromMinutes(2));
        await selector.SelectDownloadSourcesAsync(
            UpdateTestData.Metadata(size: 16),
            handler,
            TestContext.Current.CancellationToken);
        Assert.Equal(5, handler.Requests.Count);
    }

    private static HttpResponseMessage HealthyHead() =>
        TestResponses.Binary([], contentLength: 16);
}
