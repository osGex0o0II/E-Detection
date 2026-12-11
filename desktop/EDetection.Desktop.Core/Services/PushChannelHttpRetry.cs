using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;

namespace EDetection.Desktop.Services;

/// <summary>
/// Conservative retry policy: only failures that never delivered the request
/// (DNS / connection) and an explicit HTTP 429 with a short Retry-After value
/// are retried, and only once.  Everything else is surfaced immediately.
/// </summary>
public static class PushChannelHttpRetry
{
    public const int MaxAttempts = 2;

    public const int MaxRetryDelaySeconds = 2;

    public static bool IsTransientRequestFailure(HttpRequestException exception)
    {
        if (exception.HttpRequestError is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError)
        {
            return true;
        }

        // Some handlers and older runtimes surface the socket failure as the
        // inner exception without filling HttpRequestError.
        return exception.InnerException is SocketException socket
            && socket.SocketErrorCode is SocketError.HostNotFound
                or SocketError.NoData
                or SocketError.TryAgain
                or SocketError.ConnectionRefused
                or SocketError.NetworkUnreachable
                or SocketError.HostUnreachable;
    }

    public static bool TryGetRetryDelay(
        HttpResponseMessage response,
        out TimeSpan delay)
    {
        delay = TimeSpan.Zero;
        if (response.StatusCode != HttpStatusCode.TooManyRequests)
        {
            return false;
        }

        RetryConditionHeaderValue? retryAfter = response.Headers.RetryAfter;
        if (retryAfter is null)
        {
            delay = TimeSpan.FromSeconds(1);
            return true;
        }

        if (retryAfter.Delta is { } delta)
        {
            if (delta > TimeSpan.FromSeconds(MaxRetryDelaySeconds))
            {
                return false;
            }

            delay = delta < TimeSpan.Zero ? TimeSpan.Zero : delta;
            return true;
        }

        if (retryAfter.Date is { } date)
        {
            var until = date - DateTimeOffset.UtcNow;
            if (until > TimeSpan.FromSeconds(MaxRetryDelaySeconds))
            {
                return false;
            }

            delay = until < TimeSpan.Zero ? TimeSpan.Zero : until;
            return true;
        }

        delay = TimeSpan.FromSeconds(1);
        return true;
    }
}
