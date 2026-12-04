using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class NotificationHttpClientFactoryTests
{
    [Fact]
    public void CreateHandler_DisablesRedirectsAndBoundsConnectionLifetime()
    {
        using var handler = NotificationHttpClientFactory.CreateHandler();

        Assert.False(handler.AllowAutoRedirect);
        Assert.Equal(TimeSpan.FromMinutes(5), handler.PooledConnectionLifetime);
    }
}
