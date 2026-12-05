using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PoetryStatusServiceTests
{
    [Fact]
    public async Task GetRandomOutcomeAsync_ReturnsTheParsedPoem()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(JsonResponse(
            """{"data":{"title":"Test","content":["Line one"],"author":{"name":"Author"},"dynasty":{"name":"Era"}}}""")));
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.Null(outcome.StatusCode);
        Assert.Equal("Line one", outcome.Snapshot.Text);
        Assert.Equal("Era · Author · Test", outcome.Snapshot.Source);
        Assert.False(outcome.Snapshot.IsFallback);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task GetRandomOutcomeAsync_PreservesRetryableStatusCodes(HttpStatusCode statusCode)
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(statusCode)));
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Equal(statusCode, outcome.StatusCode);
        Assert.Equal(PoetryStatusSnapshot.Fallback.Text, outcome.Snapshot.Text);
    }

    [Fact]
    public async Task GetRandomAsync_KeepsTheLegacyFallbackContract()
    {
        using var handler = new StubHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError)));
        using var service = new PoetryStatusService();

        var snapshot = await service.GetRandomAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(snapshot.IsFallback);
        Assert.Equal(PoetryStatusSnapshot.Fallback.Text, snapshot.Text);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_RejectsInsecureEndpointsWithoutARequest()
    {
        var requests = 0;
        using var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(JsonResponse("""{"data":{"content":["Line"]}}"""));
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "http://example.com/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_SerializesConcurrentRequests()
    {
        var active = 0;
        var maximum = 0;
        var gate = new object();
        using var handler = new StubHandler(async (_, cancellationToken) =>
        {
            var current = Interlocked.Increment(ref active);
            lock (gate)
            {
                maximum = Math.Max(maximum, current);
            }

            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(40), cancellationToken);
                return JsonResponse("""{"data":{"content":["Line"]}}""");
            }
            finally
            {
                Interlocked.Decrement(ref active);
            }
        });
        using var service = new PoetryStatusService();

        var requests = Enumerable.Range(0, 3)
            .Select(_ => service.GetRandomOutcomeAsync(
                "https://poetry.example/",
                0,
                handler: handler,
                cancellationToken: TestContext.Current.CancellationToken))
            .ToArray();
        var outcomes = await Task.WhenAll(requests);

        Assert.All(outcomes, outcome => Assert.True(outcome.Succeeded));
        Assert.Equal(1, maximum);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_TimesOutWhileReadingTheResponseBody()
    {
        using var handler = new StubHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new StallingStream())
            {
                Headers = { ContentType = new MediaTypeHeaderValue("application/json") },
            },
        }));
        using var service = new PoetryStatusService(TimeSpan.FromMilliseconds(150));
        var stopwatch = Stopwatch.StartNew();

        var outcome = await service.GetRandomOutcomeAsync(
                "https://poetry.example/",
                0,
                handler: handler,
                cancellationToken: TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.False(outcome.Succeeded);
        Assert.True(
            stopwatch.Elapsed >= TimeSpan.FromMilliseconds(100),
            $"The body read should run into the configured timeout. Elapsed: {stopwatch.Elapsed}.");
        Assert.True(
            stopwatch.Elapsed < TimeSpan.FromSeconds(4),
            $"The body read should be cancelled by the request timeout, not the test deadline. Elapsed: {stopwatch.Elapsed}.");
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_RejectsAnInsecureFinalUriAfterRedirect()
    {
        using var handler = new StubHandler((_, _) =>
        {
            // A redirect-following handler exposes the final request URI here;
            // a response arriving over HTTP must never be accepted.
            var response = JsonResponse("""{"data":{"content":["Line"]}}""");
            response.RequestMessage = new HttpRequestMessage(
                HttpMethod.Get,
                "http://example.com/api/poems/random");
            return Task.FromResult(response);
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Equal(PoetryStatusSnapshot.Fallback.Text, outcome.Snapshot.Text);
    }

    [Fact]
    public async Task Dispose_CancelsThePendingRequest()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var handler = new StubHandler(async (_, cancellationToken) =>
        {
            started.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            throw new UnreachableException();
        });
        var service = new PoetryStatusService();
        var request = service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: CancellationToken.None);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        service.Dispose();
        var outcome = await request.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_FallsBackToV1AfterLegacy404()
    {
        var requests = new List<Uri>();
        using var handler = new StubHandler((request, _) =>
        {
            requests.Add(request.RequestUri!);
            return Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith(
                "/api/poems/random",
                StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : JsonResponse("""{"data":{"content":["V1 line"]}}"""));
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.Equal("V1 line", outcome.Snapshot.Text);
        Assert.Equal(2, requests.Count);
        Assert.EndsWith("/api/poems/random", requests[0].AbsolutePath, StringComparison.Ordinal);
        Assert.EndsWith("/api/v1/poems/random", requests[1].AbsolutePath, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_TriesEachEndpointOnlyOnceWhenBothFail()
    {
        var requests = 0;
        using var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Equal(HttpStatusCode.NotFound, outcome.StatusCode);
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_CachesTheV1EndpointPerBaseUrl()
    {
        var requests = new List<Uri>();
        using var handler = new StubHandler((request, _) =>
        {
            requests.Add(request.RequestUri!);
            return Task.FromResult(request.RequestUri!.AbsolutePath.EndsWith(
                "/api/poems/random",
                StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.NotFound)
                : JsonResponse("""{"data":{"content":["V1 line"]}}"""));
        });
        using var service = new PoetryStatusService();

        var first = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);
        var second = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            1,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(3, requests.Count);
        Assert.EndsWith("/api/v1/poems/random", requests[2].AbsolutePath, StringComparison.Ordinal);
        Assert.Contains("lang=zh-Hant", requests[2].Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_DoesNotFallbackOnNon404Failure()
    {
        var requests = 0;
        using var handler = new StubHandler((_, _) =>
        {
            Interlocked.Increment(ref requests);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.InternalServerError));
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            handler: handler,
            cancellationToken: TestContext.Current.CancellationToken);

        Assert.False(outcome.Succeeded);
        Assert.Equal(HttpStatusCode.InternalServerError, outcome.StatusCode);
        Assert.Equal(1, requests);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_EscapesThePoetryType()
    {
        Uri? requested = null;
        using var handler = new StubHandler((request, _) =>
        {
            requested = request.RequestUri;
            return Task.FromResult(JsonResponse("""{"data":{"content":["Line"]}}"""));
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            "宋词",
            handler,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.NotNull(requested);
        Assert.Contains("type=%E5%AE%8B%E8%AF%8D", requested.Query, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task GetRandomOutcomeAsync_OmitsAnEmptyPoetryType(string? type)
    {
        Uri? requested = null;
        using var handler = new StubHandler((request, _) =>
        {
            requested = request.RequestUri;
            return Task.FromResult(JsonResponse("""{"data":{"content":["Line"]}}"""));
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            type,
            handler,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.NotNull(requested);
        Assert.DoesNotContain("type=", requested.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GetRandomOutcomeAsync_ExpandsTheTangCategoryToConcreteForms()
    {
        Uri? requested = null;
        using var handler = new StubHandler((request, _) =>
        {
            requested = request.RequestUri;
            return Task.FromResult(JsonResponse("""{"data":{"content":["Line"]}}"""));
        });
        using var service = new PoetryStatusService();

        var outcome = await service.GetRandomOutcomeAsync(
            "https://poetry.example/",
            0,
            "唐诗",
            handler,
            TestContext.Current.CancellationToken);

        Assert.True(outcome.Succeeded);
        Assert.NotNull(requested);
        Assert.Equal(
            PoetryGenreCatalog.ExpandForRequest("唐诗").Count,
            requested.Query.Split("type=", StringSplitOptions.None).Length - 1);
        Assert.Contains("type=%E4%B9%90%E5%BA%9C%E8%AF%97", requested.Query, StringComparison.Ordinal);
    }

    private static HttpResponseMessage JsonResponse(string json) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private sealed class StubHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler)
        : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var response = await handler(request, cancellationToken);
            response.RequestMessage ??= request;
            return response;
        }
    }

    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => 0;
            set => throw new NotSupportedException();
        }

        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();

        public override Task<int> ReadAsync(
            byte[] buffer,
            int offset,
            int count,
            CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override async ValueTask<int> ReadAsync(
            Memory<byte> buffer,
            CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }

        public override long Seek(long offset, SeekOrigin origin) =>
            throw new NotSupportedException();

        public override void SetLength(long value) =>
            throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) =>
            throw new NotSupportedException();
    }
}
