using System.Diagnostics;
using System.Net;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PushChannelDispatcherTests
{
    [Fact]
    public async Task AllPolicy_SendsTwoNtfyAndTwoBarkChannelsIndependently()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(request =>
        {
            if (request.RequestUri!.Host.StartsWith("fail", StringComparison.Ordinal))
            {
                return new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }

            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);
        var channels = new[]
        {
            Channel(PushChannelProviders.Ntfy, "ntfy-1", "https://ntfy-one.test", topic: "one"),
            Channel(PushChannelProviders.Ntfy, "ntfy-2", "https://fail-ntfy.test", topic: "two"),
            Channel(PushChannelProviders.Bark, "bark-1", "https://bark-one.test", group: "Ops"),
            Channel(PushChannelProviders.Bark, "bark-2", "https://bark-two.test", group: "Ops"),
        };

        var result = await dispatcher.SendAsync(
            Request(),
            channels,
            PushChannelPolicy.All,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            ["ntfy-1", "ntfy-2", "bark-1", "bark-2"],
            result.Channels.Select(channel => channel.Id));
        Assert.Equal(PushChannelOutcome.Sent, result.Channels[0].Outcome);
        Assert.Equal(200, result.Channels[0].StatusCode);
        Assert.Equal(PushChannelOutcome.Failed, result.Channels[1].Outcome);
        Assert.Equal(500, result.Channels[1].StatusCode);
        Assert.Equal(PushChannelOutcome.Sent, result.Channels[2].Outcome);
        Assert.Equal(PushChannelOutcome.Sent, result.Channels[3].Outcome);
        Assert.Equal(4, handler.CallCount);

        // A normal HTTP error is not retried; only DNS/connection failures and
        // short 429 responses can be attempted twice.
        Assert.Equal(4, handler.CallCount);
    }

    [Fact]
    public async Task AllPolicy_StartsEveryChannelBeforeAwaitingCompletion()
    {
        using var rendezvous = new RendezvousHandler(expectedCalls: 4, TimeSpan.FromSeconds(5));
        var store = CreateStore();
        using var ntfy = new NtfyNotificationService(store, rendezvous);
        using var bark = new BarkNotificationService(store, rendezvous);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            Request(),
            [
                Channel(PushChannelProviders.Ntfy, "ntfy-1", "https://ntfy.test", topic: "one"),
                Channel(PushChannelProviders.Ntfy, "ntfy-2", "https://ntfy.test", topic: "two"),
                Channel(PushChannelProviders.Bark, "bark-1", "https://bark.test"),
                Channel(PushChannelProviders.Bark, "bark-2", "https://bark.test"),
            ],
            PushChannelPolicy.All,
            TestContext.Current.CancellationToken)
            .WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.All(result.Channels, channel => Assert.Equal(PushChannelOutcome.Sent, channel.Outcome));
        Assert.Equal(4, rendezvous.CallCount);
    }

    [Fact]
    public async Task StopOnSuccess_StopsAfterTheFirstSentChannel()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            Request(),
            [
                Channel(PushChannelProviders.Ntfy, "first", "https://ntfy.test", topic: "first"),
                Channel(PushChannelProviders.Ntfy, "second", "https://ntfy.test", topic: "second"),
            ],
            PushChannelPolicy.StopOnSuccess,
            TestContext.Current.CancellationToken);

        Assert.Equal(PushChannelOutcome.Sent, result.Channels[0].Outcome);
        Assert.Equal(PushChannelOutcome.NotAttempted, result.Channels[1].Outcome);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task StopOnSuccess_ContinuesAfterFailureOrIncompleteConfiguration()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            Request(),
            [
                Channel(PushChannelProviders.Ntfy, "broken", "https://ntfy.test", topic: ""),
                Channel(PushChannelProviders.Ntfy, "down", "https://ntfy.test", topic: "down"),
                Channel(PushChannelProviders.Bark, "ok", "https://bark.test"),
                Channel(PushChannelProviders.Bark, "later", "https://bark.test"),
            ],
            PushChannelPolicy.StopOnSuccess,
            TestContext.Current.CancellationToken);

        Assert.Equal(PushChannelOutcome.Failed, result.Channels[0].Outcome);
        Assert.Contains("配置不完整", result.Channels[0].Error, StringComparison.Ordinal);
        Assert.Equal(PushChannelOutcome.Failed, result.Channels[1].Outcome);
        Assert.Equal(503, result.Channels[1].StatusCode);
        // The Bark channels are configured but their handler also fails, so the
        // policy continues until the list is exhausted; no channel is skipped
        // just because a previous one failed.
        Assert.Equal(PushChannelOutcome.Failed, result.Channels[2].Outcome);
        Assert.Equal(PushChannelOutcome.Failed, result.Channels[3].Outcome);
        Assert.Equal(3, handler.CallCount);
    }

    [Fact]
    public async Task StopOnFailure_StopsAfterTheFirstFailedChannel()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.BadGateway));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            Request(),
            [
                Channel(PushChannelProviders.Ntfy, "first", "https://ntfy.test", topic: "first"),
                Channel(PushChannelProviders.Ntfy, "second", "https://ntfy.test", topic: "second"),
            ],
            PushChannelPolicy.StopOnFailure,
            TestContext.Current.CancellationToken);

        Assert.Equal(PushChannelOutcome.Failed, result.Channels[0].Outcome);
        Assert.Equal(502, result.Channels[0].StatusCode);
        Assert.Equal(PushChannelOutcome.NotAttempted, result.Channels[1].Outcome);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task StopOnFailure_ContinuesAfterSentChannels()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(request =>
            request.RequestUri!.Host.StartsWith("fail", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.BadRequest)
                : new HttpResponseMessage(HttpStatusCode.OK));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            Request(),
            [
                Channel(PushChannelProviders.Ntfy, "first", "https://ntfy.test", topic: "first"),
                Channel(PushChannelProviders.Bark, "second", "https://fail-bark.test"),
                Channel(PushChannelProviders.Bark, "third", "https://bark.test"),
            ],
            PushChannelPolicy.StopOnFailure,
            TestContext.Current.CancellationToken);

        Assert.Equal(PushChannelOutcome.Sent, result.Channels[0].Outcome);
        Assert.Equal(PushChannelOutcome.Failed, result.Channels[1].Outcome);
        Assert.Equal(PushChannelOutcome.NotAttempted, result.Channels[2].Outcome);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task DisabledChannelsAreSkippedWithoutStoppingEitherPolicy()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);
        var disabled = Channel(
            PushChannelProviders.Ntfy,
            "disabled",
            "https://ntfy.test",
            topic: "disabled");
        disabled.Enabled = false;

        var successResult = await dispatcher.SendAsync(
            Request(),
            [disabled, Channel(PushChannelProviders.Ntfy, "enabled", "https://ntfy.test", topic: "enabled")],
            PushChannelPolicy.StopOnSuccess,
            TestContext.Current.CancellationToken);
        Assert.Equal(PushChannelOutcome.Skipped, successResult.Channels[0].Outcome);
        Assert.Equal(PushChannelOutcome.Sent, successResult.Channels[1].Outcome);

        var failureResult = await dispatcher.SendAsync(
            Request(),
            [disabled, Channel(PushChannelProviders.Ntfy, "enabled", "https://ntfy.test", topic: "enabled")],
            PushChannelPolicy.StopOnFailure,
            TestContext.Current.CancellationToken);
        Assert.Equal(PushChannelOutcome.Skipped, failureResult.Channels[0].Outcome);
        Assert.Equal(PushChannelOutcome.Sent, failureResult.Channels[1].Outcome);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task UnknownProviderIsPreservedButNeverSent()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            Request(),
            [Channel("webhook", "unknown", "https://example.test")],
            PushChannelPolicy.All,
            TestContext.Current.CancellationToken);

        Assert.Equal("webhook", result.Channels[0].Provider);
        Assert.Equal(PushChannelOutcome.Failed, result.Channels[0].Outcome);
        Assert.Contains("不支持", result.Channels[0].Error, StringComparison.Ordinal);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task ChannelTimeoutFailsTheSlowChannelWithoutBlockingOthers()
    {
        var store = CreateStore();
        using var ntfy = new NtfyNotificationService(
            store,
            new BlockingHandler(TimeSpan.FromSeconds(10)));
        using var bark = new BarkNotificationService(
            store,
            new ImmediateHandler(new HttpResponseMessage(HttpStatusCode.OK)));
        var dispatcher = new PushChannelDispatcher(
            ntfy,
            bark,
            channelTimeout: TimeSpan.FromMilliseconds(120),
            totalBudget: TimeSpan.FromSeconds(5));

        var stopwatch = Stopwatch.StartNew();
        var result = await dispatcher.SendAsync(
            Request(),
            [
                Channel(PushChannelProviders.Ntfy, "slow", "https://ntfy.test", topic: "slow"),
                Channel(PushChannelProviders.Bark, "fast", "https://bark.test"),
            ],
            PushChannelPolicy.All,
            TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.Equal(PushChannelOutcome.Failed, result.Channels[0].Outcome);
        Assert.Contains("超时", result.Channels[0].Error, StringComparison.Ordinal);
        Assert.Equal(PushChannelOutcome.Sent, result.Channels[1].Outcome);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task TotalBudgetCapsSequentialPolicies()
    {
        var store = CreateStore();
        using var ntfy = new NtfyNotificationService(
            store,
            new BlockingHandler(TimeSpan.FromSeconds(10)));
        using var bark = new BarkNotificationService(
            store,
            new ImmediateHandler(new HttpResponseMessage(HttpStatusCode.OK)));
        var dispatcher = new PushChannelDispatcher(
            ntfy,
            bark,
            channelTimeout: TimeSpan.FromSeconds(1),
            totalBudget: TimeSpan.FromMilliseconds(150));

        var stopwatch = Stopwatch.StartNew();
        var result = await dispatcher.SendAsync(
            Request(),
            [
                Channel(PushChannelProviders.Ntfy, "one", "https://ntfy.test", topic: "one"),
                Channel(PushChannelProviders.Ntfy, "two", "https://ntfy.test", topic: "two"),
                Channel(PushChannelProviders.Ntfy, "three", "https://ntfy.test", topic: "three"),
            ],
            PushChannelPolicy.StopOnSuccess,
            TestContext.Current.CancellationToken);
        stopwatch.Stop();

        Assert.Equal(3, result.Channels.Count);
        Assert.All(result.Channels, channel => Assert.NotEqual(PushChannelOutcome.Sent, channel.Outcome));
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(2));
    }

    [Fact]
    public async Task TestSendBypassesTheOrderingPolicyAndTargetsOneChannel()
    {
        var store = CreateStore();
        var handler = new RoutingHandler(request =>
            request.RequestUri!.Host.StartsWith("fail", StringComparison.Ordinal)
                ? new HttpResponseMessage(HttpStatusCode.InternalServerError)
                : new HttpResponseMessage(HttpStatusCode.OK));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendToChannelAsync(
            Request(),
            Channel(PushChannelProviders.Bark, "target", "https://bark.test"),
            TestContext.Current.CancellationToken);

        Assert.Equal("target", result.Id);
        Assert.Equal(PushChannelOutcome.Sent, result.Outcome);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task ResultsAndErrorsNeverExposeSecrets()
    {
        const string secret = "top-secret-device-key";
        var store = CreateStore();
        store.SavePushChannelSecret("bark-1", PushCredentialSlot.Primary, secret);
        var handler = new RoutingHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        using var ntfy = new NtfyNotificationService(store, handler);
        using var bark = new BarkNotificationService(store, handler);
        var dispatcher = new PushChannelDispatcher(ntfy, bark);

        var result = await dispatcher.SendAsync(
            Request(),
            [Channel(PushChannelProviders.Bark, "bark-1", "https://bark.test")],
            PushChannelPolicy.All,
            TestContext.Current.CancellationToken);

        Assert.Equal(PushChannelOutcome.Failed, result.Channels[0].Outcome);
        Assert.Equal(401, result.Channels[0].StatusCode);
        Assert.DoesNotContain(secret, result.Channels[0].Error, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, result.Channels[0].ToString(), StringComparison.Ordinal);
    }

    private static FakeCredentialStore CreateStore()
    {
        var store = new FakeCredentialStore();
        store.SavePushChannelSecret("bark-1", PushCredentialSlot.Primary, "device-key-1");
        store.SavePushChannelSecret("bark-2", PushCredentialSlot.Primary, "device-key-2");
        store.SavePushChannelSecret("ok", PushCredentialSlot.Primary, "device-key-ok");
        store.SavePushChannelSecret("later", PushCredentialSlot.Primary, "device-key-later");
        store.SavePushChannelSecret("second", PushCredentialSlot.Primary, "device-key-second");
        store.SavePushChannelSecret("third", PushCredentialSlot.Primary, "device-key-third");
        store.SavePushChannelSecret("fast", PushCredentialSlot.Primary, "device-key-fast");
        store.SavePushChannelSecret("target", PushCredentialSlot.Primary, "device-key-target");
        return store;
    }

    private static PushChannelSettings Channel(
        string provider,
        string id,
        string serverUrl,
        string topic = "",
        string group = "",
        bool enabled = true) =>
        new()
        {
            Id = id,
            Provider = provider,
            Name = id,
            Enabled = enabled,
            ServerUrl = serverUrl,
            Topic = topic,
            PriorityIndex = 2,
            Group = group,
            CredentialSlot = (int)PushCredentialSlot.Primary,
        };

    private static DesktopNotificationRequest Request() =>
        new(DesktopNotificationKind.Success, "E-Detection 测试推送", "测试正文");

    private sealed class FakeCredentialStore : IAppCredentialStore
    {
        private readonly Dictionary<string, string> _pushSecrets = new(StringComparer.Ordinal);

        public string GetNtfyToken() => "";

        public string GetBarkDeviceKey() => "";

        public string GetLlmApiKey() => "";

        public string GetPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            _pushSecrets.TryGetValue($"{channelId}:{(int)slot}", out var secret) ? secret : "";

        public void SavePushChannelSecret(
            string channelId,
            PushCredentialSlot slot,
            string secret) =>
            _pushSecrets[$"{channelId}:{(int)slot}"] = secret;

        public void ClearPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            _pushSecrets.Remove($"{channelId}:{(int)slot}");

        public bool HasPushChannelSecret(string channelId, PushCredentialSlot slot) =>
            _pushSecrets.ContainsKey($"{channelId}:{(int)slot}");

        public void ClearAllPushChannelSecrets() => _pushSecrets.Clear();
    }

    private sealed class RoutingHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(responder(request));
        }
    }

    private sealed class ImmediateHandler(HttpResponseMessage response) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(response);
    }

    private sealed class BlockingHandler(TimeSpan delay) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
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
