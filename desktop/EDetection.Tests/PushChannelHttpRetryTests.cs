using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PushChannelHttpRetryTests
{
    [Fact]
    public async Task NtfyRetriesAConnectionFailureOnceAndThenSucceeds()
    {
        var handler = new SequenceHandler(
            () => throw new HttpRequestException(
                "connection refused",
                new SocketException((int)SocketError.ConnectionRefused)),
            () => new HttpResponseMessage(HttpStatusCode.OK));
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);

        var result = await service.TrySendChannelAsync(
            Request(),
            Channel(PushChannelProviders.Ntfy, topic: "retry"),
            TestContext.Current.CancellationToken);

        Assert.True(result.Sent);
        Assert.Equal(200, result.StatusCode);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task NtfyDoesNotRetryAnHttpServerError()
    {
        var handler = new SequenceHandler(
            () => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);

        var result = await service.TrySendChannelAsync(
            Request(),
            Channel(PushChannelProviders.Ntfy, topic: "no-retry"),
            TestContext.Current.CancellationToken);

        Assert.False(result.Sent);
        Assert.Equal(503, result.StatusCode);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task BarkRetriesAShortRetryAfter429Once()
    {
        var handler = new SequenceHandler(
            () =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                return response;
            },
            () => new HttpResponseMessage(HttpStatusCode.OK));
        using var service = new BarkNotificationService(
            new FakeCredentialStore(deviceKey: "device-key"),
            handler);

        var result = await service.TrySendChannelAsync(
            Request(),
            Channel(PushChannelProviders.Bark),
            TestContext.Current.CancellationToken);

        Assert.True(result.Sent);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task BarkDoesNotRetryALongRetryAfter429()
    {
        var handler = new SequenceHandler(
            () =>
            {
                var response = new HttpResponseMessage(HttpStatusCode.TooManyRequests);
                response.Headers.RetryAfter = new RetryConditionHeaderValue(
                    TimeSpan.FromSeconds(10));
                return response;
            });
        using var service = new BarkNotificationService(
            new FakeCredentialStore(deviceKey: "device-key"),
            handler);

        var result = await service.TrySendChannelAsync(
            Request(),
            Channel(PushChannelProviders.Bark),
            TestContext.Current.CancellationToken);

        Assert.False(result.Sent);
        Assert.Equal(429, result.StatusCode);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task BarkRetriesADnsFailureOnce()
    {
        var handler = new SequenceHandler(
            () => throw new HttpRequestException(
                "dns",
                new SocketException((int)SocketError.HostNotFound)),
            () => new HttpResponseMessage(HttpStatusCode.OK));
        using var service = new BarkNotificationService(
            new FakeCredentialStore(deviceKey: "device-key"),
            handler);

        var result = await service.TrySendChannelAsync(
            Request(),
            Channel(PushChannelProviders.Bark),
            TestContext.Current.CancellationToken);

        Assert.True(result.Sent);
        Assert.Equal(2, handler.CallCount);
    }

    private static DesktopNotificationRequest Request() =>
        new(DesktopNotificationKind.Success, "E-Detection 测试推送", "测试正文");

    private static PushChannelSettings Channel(string provider, string topic = "") =>
        new()
        {
            Id = $"channel-{provider}",
            Provider = provider,
            Name = provider,
            Enabled = true,
            ServerUrl = provider == PushChannelProviders.Bark
                ? "https://api.day.app"
                : "https://ntfy.sh",
            Topic = topic,
            Group = "E-Detection",
            CredentialSlot = (int)PushCredentialSlot.Primary,
            PriorityIndex = 2,
        };

    private sealed class FakeCredentialStore(string deviceKey = "") : IAppCredentialStore
    {
        public string GetNtfyToken() => "";

        public string GetBarkDeviceKey() => deviceKey;

        public string GetLlmApiKey() => "";

        public string GetPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            deviceKey;

        public bool HasPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            !string.IsNullOrEmpty(deviceKey);
    }

    private sealed class SequenceHandler(params Func<HttpResponseMessage>[] responses)
        : HttpMessageHandler
    {
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var index = Math.Min(
                Interlocked.Increment(ref _callCount) - 1,
                responses.Length - 1);
            return Task.FromResult(responses[index]());
        }
    }
}
