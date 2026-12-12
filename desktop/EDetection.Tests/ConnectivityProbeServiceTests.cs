using System.Net;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class ConnectivityProbeServiceTests
{
    [Fact]
    public async Task Probe_SuccessfulResponseReportsLatency()
    {
        using var service = new ConnectivityProbeService(
            new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));

        var result = await service.ProbeAsync(
            "https://example.test/",
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.NotNull(result.LatencyMilliseconds);
        Assert.True(result.LatencyMilliseconds >= 0);
        Assert.Null(result.Detail);
    }

    [Fact]
    public async Task Probe_UsesGetAndAllowsARedirectStatus()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Redirect)));
        using var service = new ConnectivityProbeService(handler);

        var result = await service.ProbeAsync(
            "https://example.test/repository",
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.True(result.Succeeded);
        Assert.Equal(HttpMethod.Get, handler.LastMethod);
    }

    [Fact]
    public async Task Probe_NonSuccessStatusFailsWithTheStatusCode()
    {
        using var service = new ConnectivityProbeService(
            new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound))));

        var result = await service.ProbeAsync(
            "https://example.test/missing",
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("HTTP 404", result.Detail);
    }

    [Fact]
    public async Task Probe_TimeoutFailsWithoutThrowing()
    {
        using var service = new ConnectivityProbeService(
            new StubHandler(async (_, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return new HttpResponseMessage(HttpStatusCode.OK);
            }));

        var result = await service.ProbeAsync(
            "https://example.test/",
            TimeSpan.FromMilliseconds(50),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("连接超时", result.Detail);
    }

    [Fact]
    public async Task Probe_ExceptionFailsWithSanitizedDetail()
    {
        using var service = new ConnectivityProbeService(
            new StubHandler((_, _) =>
                throw new HttpRequestException("connect failed for https://user:secret@example.test")));

        var result = await service.ProbeAsync(
            "https://user:secret@example.test/",
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("网络不可用", result.Detail);
        Assert.DoesNotContain("secret", result.Detail);
        Assert.DoesNotContain("example.test", result.Detail);
    }

    [Fact]
    public async Task Probe_InvalidUrlFailsBeforeSendingARequest()
    {
        var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)));
        using var service = new ConnectivityProbeService(handler);

        var result = await service.ProbeAsync(
            "not a url",
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("地址无效", result.Detail);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task Probe_AfterDisposeFailsInsteadOfThrowing()
    {
        var service = new ConnectivityProbeService(
            new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))));
        service.Dispose();

        var result = await service.ProbeAsync(
            "https://example.test/",
            TimeSpan.FromSeconds(2),
            CancellationToken.None);

        Assert.False(result.Succeeded);
        Assert.Equal("检测服务已停止", result.Detail);
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> _send;

        public StubHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) =>
            _send = send;

        public int CallCount { get; private set; }

        public HttpMethod? LastMethod { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            LastMethod = request.Method;
            return _send(request, cancellationToken);
        }
    }
}
