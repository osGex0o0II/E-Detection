using System.Diagnostics;
using System.Net;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class RemoteNotificationDispatcherTests
{
    private static readonly TimeSpan ChannelDelay = TimeSpan.FromMilliseconds(400);

    [Fact]
    public async Task SendAsync_WaitsForTheSlowerChannelNotTheSumOfBoth()
    {
        var ntfyHandler = new DelayedHandler(ChannelDelay);
        var barkHandler = new DelayedHandler(ChannelDelay);
        using var ntfy = new NtfyNotificationService(new FakeCredentialStore(), ntfyHandler);
        using var bark = new BarkNotificationService(new FakeCredentialStore("device-key"), barkHandler);
        var dispatcher = new RemoteNotificationDispatcher(ntfy, bark);
        var request = CreateRequest();
        var ntfySettings = new NtfySettings(EnableNtfyNotifications: true);
        var barkSettings = new BarkSettings(EnableBarkNotifications: true);

        var sequential = Stopwatch.StartNew();
        await ntfy.TrySendAsync(request, ntfySettings, TestContext.Current.CancellationToken);
        await bark.TrySendAsync(request, barkSettings, TestContext.Current.CancellationToken);
        sequential.Stop();

        var parallel = Stopwatch.StartNew();
        var result = await dispatcher.SendAsync(
            request,
            ntfySettings,
            barkSettings,
            TestContext.Current.CancellationToken);
        parallel.Stop();

        Assert.True(result.Ntfy.Sent);
        Assert.True(result.Bark.Sent);
        Assert.Null(result.Ntfy.ErrorMessage);
        Assert.Null(result.Bark.ErrorMessage);

        TestContext.Current.TestOutputHelper?.WriteLine(
            $"notification path: sequential={sequential.Elapsed.TotalMilliseconds:F0}ms, " +
            $"parallel={parallel.Elapsed.TotalMilliseconds:F0}ms, channel delay={ChannelDelay.TotalMilliseconds:F0}ms");

        // Sequential takes two channel delays (~800 ms); parallel takes one
        // (~400 ms).  The generous threshold still fails a sequential
        // implementation while absorbing scheduler noise on a busy runner.
        Assert.True(
            parallel.Elapsed < sequential.Elapsed * 0.9,
            $"Expected parallel {parallel.Elapsed.TotalMilliseconds:F0}ms to be " +
            $"well below sequential {sequential.Elapsed.TotalMilliseconds:F0}ms.");
    }

    [Fact]
    public async Task SendAsync_StartsBothChannelsBeforeAwaitingEither()
    {
        // Each request blocks until the other channel has entered its handler.
        // A sequential implementation therefore times out; a concurrent one
        // completes immediately.
        using var rendezvous = new RendezvousHandler(expectedCalls: 2, TimeSpan.FromSeconds(2));
        using var ntfy = new NtfyNotificationService(new FakeCredentialStore(), rendezvous);
        using var bark = new BarkNotificationService(new FakeCredentialStore("device-key"), rendezvous);
        var dispatcher = new RemoteNotificationDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            CreateRequest(),
            new NtfySettings(EnableNtfyNotifications: true),
            new BarkSettings(EnableBarkNotifications: true),
            TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.True(result.Ntfy.Sent);
        Assert.True(result.Bark.Sent);
        Assert.Equal(2, rendezvous.CallCount);
    }

    [Fact]
    public async Task SendAsync_IsolatesChannelFailures()
    {
        using var ntfy = new NtfyNotificationService(
            new FakeCredentialStore(),
            new ThrowingHandler("ntfy down"));
        using var bark = new BarkNotificationService(
            new FakeCredentialStore("device-key"),
            new DelayedHandler(TimeSpan.Zero));
        var dispatcher = new RemoteNotificationDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            CreateRequest(),
            new NtfySettings(EnableNtfyNotifications: true),
            new BarkSettings(EnableBarkNotifications: true),
            TestContext.Current.CancellationToken);

        Assert.False(result.Ntfy.Sent);
        Assert.Equal("ntfy down", result.Ntfy.ErrorMessage);
        Assert.True(result.Bark.Sent);
        Assert.Null(result.Bark.ErrorMessage);
    }

    [Fact]
    public async Task SendAsync_ReportsBothFailuresWithoutThrowing()
    {
        using var ntfy = new NtfyNotificationService(
            new FakeCredentialStore(),
            new ThrowingHandler("ntfy down"));
        using var bark = new BarkNotificationService(
            new FakeCredentialStore("device-key"),
            new ThrowingHandler("bark down"));
        var dispatcher = new RemoteNotificationDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            CreateRequest(),
            new NtfySettings(EnableNtfyNotifications: true),
            new BarkSettings(EnableBarkNotifications: true),
            TestContext.Current.CancellationToken);

        Assert.Equal("ntfy down", result.Ntfy.ErrorMessage);
        Assert.Equal("bark down", result.Bark.ErrorMessage);
    }

    [Fact]
    public async Task SendAsync_SkipsDisabledChannels()
    {
        var ntfyHandler = new DelayedHandler(TimeSpan.Zero);
        var barkHandler = new DelayedHandler(TimeSpan.Zero);
        using var ntfy = new NtfyNotificationService(new FakeCredentialStore(), ntfyHandler);
        using var bark = new BarkNotificationService(new FakeCredentialStore("device-key"), barkHandler);
        var dispatcher = new RemoteNotificationDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            CreateRequest(),
            new NtfySettings(EnableNtfyNotifications: false),
            new BarkSettings(EnableBarkNotifications: false),
            TestContext.Current.CancellationToken);

        Assert.False(result.Ntfy.Sent);
        Assert.False(result.Bark.Sent);
        Assert.Null(result.Ntfy.ErrorMessage);
        Assert.Null(result.Bark.ErrorMessage);
        Assert.Equal(0, ntfyHandler.CallCount);
        Assert.Equal(0, barkHandler.CallCount);
    }

    [Fact]
    public async Task SendAsync_DoesNotLetOneDisabledChannelBlockTheOther()
    {
        var ntfyHandler = new DelayedHandler(TimeSpan.Zero);
        var barkHandler = new DelayedHandler(TimeSpan.Zero);
        using var ntfy = new NtfyNotificationService(new FakeCredentialStore(), ntfyHandler);
        using var bark = new BarkNotificationService(new FakeCredentialStore("device-key"), barkHandler);
        var dispatcher = new RemoteNotificationDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            CreateRequest(),
            new NtfySettings(EnableNtfyNotifications: false),
            new BarkSettings(EnableBarkNotifications: true),
            TestContext.Current.CancellationToken);

        Assert.False(result.Ntfy.Sent);
        Assert.True(result.Bark.Sent);
        Assert.Equal(0, ntfyHandler.CallCount);
        Assert.Equal(1, barkHandler.CallCount);
    }

    private static DesktopNotificationRequest CreateRequest() =>
        new(DesktopNotificationKind.Success, "E-Detection 测试推送", "测试正文");

    private sealed record NtfySettings(
        bool EnableNtfyNotifications,
        string NtfyServerUrl = "https://ntfy.sh",
        string NtfyTopic = "edetection-smoke",
        int SelectedNtfyPriorityIndex = 2) : INtfyNotificationSettings;

    private sealed record BarkSettings(
        bool EnableBarkNotifications,
        string BarkServerUrl = "https://api.day.app",
        string BarkGroup = "E-Detection") : IBarkNotificationSettings;

    private sealed class FakeCredentialStore(string deviceKey = "") : IAppCredentialStore
    {
        public string GetNtfyToken() => "";

        public string GetBarkDeviceKey() => deviceKey;

        public string GetLlmApiKey() => "";
    }

    private sealed class DelayedHandler(TimeSpan delay) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            if (delay > TimeSpan.Zero)
            {
                await Task.Delay(delay, cancellationToken);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class ThrowingHandler(string message) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            throw new HttpRequestException(message);
    }

    private sealed class RendezvousHandler(int expectedCalls, TimeSpan timeout) : HttpMessageHandler
    {
        private readonly TaskCompletionSource<bool> _allEntered =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _callCount;

        public int CallCount => Volatile.Read(ref _callCount);

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _callCount) >= expectedCalls)
            {
                _allEntered.TrySetResult(true);
            }

            await _allEntered.Task.WaitAsync(timeout, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
