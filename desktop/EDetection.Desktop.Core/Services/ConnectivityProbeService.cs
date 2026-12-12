using System.Diagnostics;

namespace EDetection.Desktop.Services;

/// <summary>
/// Result of one lightweight connectivity probe.  The detail is deliberately
/// coarse: it may name an HTTP status code or a timeout, but never the
/// requested URL, credentials or response body.
/// </summary>
public sealed record ConnectivityProbeResult(
    bool Succeeded,
    int? LatencyMilliseconds,
    string? Detail = null);

/// <summary>
/// One-request reachability probe for an absolute HTTP(S) URL.  A probe only
/// reads response headers, follows redirects and never throws into the UI: a
/// timeout, DNS/TLS failure or non-success status is reported as a plain
/// failed result so the status row can stay on its stable copy.
/// </summary>
public sealed class ConnectivityProbeService : IDisposable
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    // One shared client for the whole process; a probe cannot exhaust sockets
    // or leave a per-check client behind.  Redirects stay allowed (GitHub is
    // the primary target) and the linked timeout owns the whole request.
    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        AllowAutoRedirect = true,
    })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    private readonly HttpClient _client;
    private readonly bool _ownsClient;
    private bool _disposed;

    public ConnectivityProbeService()
        : this(handler: null)
    {
    }

    /// <summary>
    /// Test/seam constructor.  The handler is not disposed by this service;
    /// the caller owns it.
    /// </summary>
    public ConnectivityProbeService(HttpMessageHandler? handler)
    {
        _ownsClient = handler is not null;
        _client = handler is null
            ? SharedClient
            : new HttpClient(handler, disposeHandler: false)
            {
                Timeout = System.Threading.Timeout.InfiniteTimeSpan,
            };
    }

    public async Task<ConnectivityProbeResult> ProbeAsync(
        string url,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        if (_disposed)
        {
            return new ConnectivityProbeResult(false, null, "检测服务已停止");
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return new ConnectivityProbeResult(false, null, "地址无效");
        }

        var effectiveTimeout = timeout > TimeSpan.Zero ? timeout : DefaultTimeout;
        var stopwatch = Stopwatch.StartNew();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        linked.CancelAfter(effectiveTimeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _client.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                linked.Token).ConfigureAwait(false);
            stopwatch.Stop();

            var status = (int)response.StatusCode;
            if (status is >= 200 and < 400)
            {
                return new ConnectivityProbeResult(true, ElapsedMilliseconds(stopwatch));
            }

            return new ConnectivityProbeResult(
                false,
                ElapsedMilliseconds(stopwatch),
                $"HTTP {status}");
        }
        catch (OperationCanceledException)
        {
            stopwatch.Stop();
            var detail = cancellationToken.IsCancellationRequested
                ? "检测已取消"
                : "连接超时";
            return new ConnectivityProbeResult(false, ElapsedMilliseconds(stopwatch), detail);
        }
        catch (HttpRequestException exception)
        {
            stopwatch.Stop();
            var detail = exception.StatusCode is { } statusCode
                ? $"HTTP {(int)statusCode}"
                : "网络不可用";
            return new ConnectivityProbeResult(false, ElapsedMilliseconds(stopwatch), detail);
        }
        catch (Exception exception) when (exception is InvalidOperationException
                                          or NotSupportedException
                                          or UriFormatException)
        {
            stopwatch.Stop();
            return new ConnectivityProbeResult(false, ElapsedMilliseconds(stopwatch), "请求无法完成");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_ownsClient)
        {
            _client.Dispose();
        }
    }

    private static int ElapsedMilliseconds(Stopwatch stopwatch) =>
        (int)Math.Clamp(stopwatch.ElapsedMilliseconds, 0, int.MaxValue);
}
