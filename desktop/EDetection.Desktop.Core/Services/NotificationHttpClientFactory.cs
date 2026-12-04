namespace EDetection.Desktop.Services;

// Notification transports share one hardened connection configuration:
// redirects are never followed (a 307/308 could replay a Bark body containing
// the device key), and pooled connections expire so DNS changes are picked up.
public static class NotificationHttpClientFactory
{
    public static TimeSpan DefaultPooledConnectionLifetime { get; } = TimeSpan.FromMinutes(5);

    public static SocketsHttpHandler CreateHandler() => new()
    {
        AllowAutoRedirect = false,
        PooledConnectionLifetime = DefaultPooledConnectionLifetime,
    };
}
