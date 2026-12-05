using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class PoetryStatusService : IDisposable
{
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(8);

    // Every status fetch shares one client so the app cannot exhaust sockets
    // when activation, tray and settings triggers arrive close together.  The
    // poem payload carries no credentials, so redirects keep their previous
    // behavior for custom service URLs.
    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        // The linked cancellation token in each request owns the 8s budget so
        // it also covers response-body reads, not just response headers.
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    // A service that was upgraded to the v1 route keeps using it for every
    // language/genre on that base URL.  Entries are written only after a
    // successful, parsed response so a 404 probe cannot poison the cache.
    private readonly HashSet<string> _v1BaseUrls = new(StringComparer.Ordinal);
    private readonly TimeSpan _requestTimeout;
    private bool _disposed;

    public PoetryStatusService()
        : this(RequestTimeout)
    {
    }

    public PoetryStatusService(TimeSpan requestTimeout)
    {
        if (requestTimeout <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(requestTimeout));
        }

        _requestTimeout = requestTimeout;
    }

    public async Task<PoetryFetchOutcome> GetRandomOutcomeAsync(
        string serviceUrl,
        int languageIndex,
        string? type = null,
        HttpMessageHandler? handler = null,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return PoetryFetchOutcome.Failure(null);
        }

        try
        {
            var baseUrl = NormalizeBaseUrl(serviceUrl);
            using var gateCancellation = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                _lifetime.Token);
            await _requestGate.WaitAsync(gateCancellation.Token).ConfigureAwait(false);
            try
            {
                var client = handler is null
                    ? SharedClient
                    : new HttpClient(handler, disposeHandler: false)
                    {
                        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
                    };
                try
                {
                    var cachedV1 = _v1BaseUrls.Contains(baseUrl);
                    var outcome = await FetchAsync(
                        client,
                        baseUrl,
                        useV1: cachedV1,
                        languageIndex,
                        type,
                        cancellationToken).ConfigureAwait(false);

                    // The legacy route is probed first.  Only a 404 means the
                    // service moved to /api/v1; a 403/429/5xx must not trigger
                    // a second request because the backoff owns those states.
                    if (!cachedV1 && outcome.StatusCode == HttpStatusCode.NotFound)
                    {
                        outcome = await FetchAsync(
                            client,
                            baseUrl,
                            useV1: true,
                            languageIndex,
                            type,
                            cancellationToken).ConfigureAwait(false);
                        if (outcome.Succeeded)
                        {
                            _v1BaseUrls.Add(baseUrl);
                        }
                    }

                    return outcome;
                }
                finally
                {
                    if (handler is not null)
                    {
                        client.Dispose();
                    }
                }
            }
            finally
            {
                _requestGate.Release();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or TaskCanceledException
                                   or OperationCanceledException
                                   or InvalidOperationException
                                   or NotSupportedException
                                   or System.Text.Json.JsonException
                                   or UriFormatException)
        {
            return PoetryFetchOutcome.Failure(
                ex is HttpRequestException { StatusCode: { } statusCode } ? statusCode : null);
        }
    }

    private async Task<PoetryFetchOutcome> FetchAsync(
        HttpClient client,
        string baseUrl,
        bool useV1,
        int languageIndex,
        string? type,
        CancellationToken cancellationToken)
    {
        // Each attempt owns a fresh 8s budget so a fast 404 on the legacy
        // route does not consume the time available to the v1 retry.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken,
            _lifetime.Token);
        linked.CancelAfter(_requestTimeout);

        var endpoint = BuildEndpoint(baseUrl, useV1, languageIndex, type);
        EndpointSecurity.RequireHttpsOrLocal(endpoint, "诗词服务地址");
        using var response = await client.GetAsync(
            endpoint,
            HttpCompletionOption.ResponseHeadersRead,
            linked.Token).ConfigureAwait(false);
        if (response.RequestMessage?.RequestUri is { } finalUri)
        {
            // Redirects are allowed for custom service URLs, but the final hop
            // must still be HTTPS or localhost.
            EndpointSecurity.RequireHttpsOrLocal(finalUri, "诗词服务地址");
        }

        if (!response.IsSuccessStatusCode)
        {
            return PoetryFetchOutcome.Failure(response.StatusCode);
        }

        var payload = await response.Content
            .ReadFromJsonAsync<PoetryResponse>(linked.Token)
            .ConfigureAwait(false);
        var snapshot = ToSnapshot(payload);
        return snapshot is null
            ? PoetryFetchOutcome.Failure(null)
            : PoetryFetchOutcome.Success(snapshot);
    }

    // Kept for callers and tooling that only need the displayed snapshot.
    public Task<PoetryStatusSnapshot> GetRandomAsync(
        string serviceUrl,
        int languageIndex,
        HttpMessageHandler? handler,
        CancellationToken cancellationToken = default) =>
        GetRandomAsync(serviceUrl, languageIndex, type: null, handler, cancellationToken);

    public async Task<PoetryStatusSnapshot> GetRandomAsync(
        string serviceUrl,
        int languageIndex,
        string? type = null,
        HttpMessageHandler? handler = null,
        CancellationToken cancellationToken = default)
    {
        var outcome = await GetRandomOutcomeAsync(
            serviceUrl,
            languageIndex,
            type,
            handler,
            cancellationToken).ConfigureAwait(false);
        return outcome.Snapshot;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
        // The request gate is intentionally left undisposed: an in-flight
        // request may still be releasing it while the host tears down.
        // Cancellation stops the network work, and SemaphoreSlim allocates no
        // OS wait handle unless AvailableWaitHandle is used.
    }

    private static PoetryStatusSnapshot? ToSnapshot(PoetryResponse? response)
    {
        var poem = response?.Data;
        var line = poem?.Content?.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value))?.Trim();
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var author = poem?.Author?.Name?.Trim();
        var dynasty = poem?.Dynasty?.Name?.Trim();
        var title = poem?.Title?.Trim();
        var sourceParts = new[] { dynasty, author, title }
            .Where(value => !string.IsNullOrWhiteSpace(value));

        return new PoetryStatusSnapshot(
            TrimLine(line),
            string.Join(" · ", sourceParts),
            false);
    }

    private static Uri BuildEndpoint(
        string baseUrl,
        bool useV1,
        int languageIndex,
        string? type)
    {
        var language = languageIndex == 1 ? "zh-Hant" : "zh-Hans";
        var query = $"lang={Uri.EscapeDataString(language)}";
        foreach (var genre in PoetryGenreCatalog.ExpandForRequest(type))
        {
            query += $"&type={Uri.EscapeDataString(genre)}";
        }

        var path = useV1 ? "api/v1/poems/random" : "api/poems/random";
        return new Uri(new Uri(baseUrl), $"{path}?{query}");
    }

    private static string NormalizeBaseUrl(string serviceUrl)
    {
        var baseUrl = string.IsNullOrWhiteSpace(serviceUrl)
            ? "https://poetry.palemoky.com/"
            : serviceUrl.Trim();
        return baseUrl.EndsWith('/')
            ? baseUrl
            : baseUrl + "/";
    }

    private static string TrimLine(string value)
    {
        var normalized = value
            .Replace("\r", "", StringComparison.Ordinal)
            .Replace("\n", "", StringComparison.Ordinal)
            .Trim();
        return normalized.Length <= 48
            ? normalized
            : $"{normalized[..48]}...";
    }

    private sealed class PoetryResponse
    {
        [JsonPropertyName("data")]
        public PoetryData? Data { get; set; }
    }

    private sealed class PoetryData
    {
        [JsonPropertyName("title")]
        public string? Title { get; set; }

        [JsonPropertyName("content")]
        public List<string>? Content { get; set; }

        [JsonPropertyName("author")]
        public PoetryNamedValue? Author { get; set; }

        [JsonPropertyName("dynasty")]
        public PoetryNamedValue? Dynasty { get; set; }
    }

    private sealed class PoetryNamedValue
    {
        [JsonPropertyName("name")]
        public string? Name { get; set; }
    }
}
