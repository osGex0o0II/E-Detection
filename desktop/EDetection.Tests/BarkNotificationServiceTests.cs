using System.Net;
using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class BarkNotificationServiceTests
{
    [Fact]
    public async Task TrySendAsync_ReturnsFalseWhenDisabled()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);
        var settings = new FakeSettings(EnableBarkNotifications: false);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            settings,
            TestContext.Current.CancellationToken);

        Assert.False(sent);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task TrySendAsync_ReturnsFalseWithoutDeviceKey()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore(""), handler);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(),
            TestContext.Current.CancellationToken);

        Assert.False(sent);
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task TrySendAsync_ReturnsFalseForWhitespaceServerUrl()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(BarkServerUrl: "   "),
            TestContext.Current.CancellationToken);

        Assert.False(sent);
        Assert.Equal(0, handler.CallCount);
    }

    [Theory]
    [InlineData("https://api.day.app", "https://api.day.app/push")]
    [InlineData("https://api.day.app/", "https://api.day.app/push")]
    [InlineData("https://api.day.app/push/", "https://api.day.app/push")]
    [InlineData("https://bark.example.test/bark", "https://bark.example.test/bark/push")]
    [InlineData("https://bark.example.test/bark?token=1#fragment", "https://bark.example.test/bark/push")]
    [InlineData("http://127.0.0.1:8080", "http://127.0.0.1:8080/push")]
    public async Task TrySendAsync_BuildsExactlyOnePushSuffix(string serverUrl, string expected)
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(BarkServerUrl: serverUrl),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        Assert.Equal(expected, handler.RequestUri?.ToString());
    }

    [Fact]
    public async Task TrySendAsync_PostsExpectedJsonPayload()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore(" 设备-密钥 "), handler);
        var request = new DesktopNotificationRequest(
            DesktopNotificationKind.Update,
            "发现新版本 ✓",
            "可更新到 2.0.4",
            ActionUrl: "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.4");

        var sent = await service.TrySendAsync(
            request,
            new FakeSettings(BarkGroup: " E-Detection "),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        Assert.Equal("https://api.day.app/push", handler.RequestUri?.ToString());
        Assert.Equal("application/json", handler.MediaType);
        Assert.Equal("utf-8", handler.CharSet);

        using var document = JsonDocument.Parse(handler.Body!);
        var root = document.RootElement;
        Assert.Equal("设备-密钥", root.GetProperty("device_key").GetString());
        Assert.Equal("发现新版本 ✓", root.GetProperty("title").GetString());
        var body = root.GetProperty("body").GetString()!;
        Assert.Contains("发现新版本", body, StringComparison.Ordinal);
        Assert.Contains(
            "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.4",
            body,
            StringComparison.Ordinal);
        Assert.Equal("E-Detection", root.GetProperty("group").GetString());
        Assert.Equal(
            "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.4",
            root.GetProperty("url").GetString());
    }

    [Fact]
    public async Task TrySendAsync_UpdateRequestDoesNotForwardFreeFormMessage()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);
        const string actionUrl = "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.4";
        const string sensitiveMessage = "读取 C:\\Users\\alice\\settings.json 失败: access denied";
        var request = new DesktopNotificationRequest(
            DesktopNotificationKind.Update,
            "发现新版本",
            sensitiveMessage,
            ActionUrl: actionUrl);

        var sent = await service.TrySendAsync(
            request,
            new FakeSettings(),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        using var document = JsonDocument.Parse(handler.Body!);
        var body = document.RootElement.GetProperty("body").GetString()!;
        Assert.Contains(actionUrl, body, StringComparison.Ordinal);
        Assert.DoesNotContain("access denied", body, StringComparison.Ordinal);
        Assert.DoesNotContain("settings.json", body, StringComparison.Ordinal);
        Assert.Equal(actionUrl, document.RootElement.GetProperty("url").GetString());
    }

    [Fact]
    public async Task TrySendChannelAsync_UpdateRequestDoesNotForwardFreeFormMessage()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);
        const string actionUrl = "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.4";
        var request = new DesktopNotificationRequest(
            DesktopNotificationKind.Update,
            "发现新版本",
            "本地路径 C:\\Users\\alice\\settings.json 不可读",
            ActionUrl: actionUrl);
        var channel = new PushChannelSettings
        {
            Id = "legacy-bark",
            Provider = PushChannelProviders.Bark,
            Name = "Bark",
            Enabled = true,
            ServerUrl = "https://api.day.app",
            Group = "E-Detection",
            CredentialSlot = (int)PushCredentialSlot.Primary,
        };

        var result = await service.TrySendChannelAsync(
            request,
            channel,
            TestContext.Current.CancellationToken);

        Assert.True(result.Sent, result.ErrorMessage);
        using var document = JsonDocument.Parse(handler.Body!);
        var body = document.RootElement.GetProperty("body").GetString()!;
        Assert.Contains(actionUrl, body, StringComparison.Ordinal);
        Assert.DoesNotContain("settings.json", body, StringComparison.Ordinal);
        Assert.DoesNotContain("不可读", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TrySendAsync_OmitsEmptyGroupAndActionUrl()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(BarkGroup: "   "),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        using var document = JsonDocument.Parse(handler.Body!);
        Assert.False(document.RootElement.TryGetProperty("group", out _));
        Assert.False(document.RootElement.TryGetProperty("url", out _));
    }

    [Fact]
    public async Task TrySendAsync_RejectsRemotePlainHttp()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.TrySendAsync(
                CreateRequest(),
                new FakeSettings(BarkServerUrl: "http://bark.example.test"),
                TestContext.Current.CancellationToken));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task TrySendAsync_ThrowsWhenServerReturnsError()
    {
        using var service = new BarkNotificationService(
            new FakeCredentialStore("device-key"),
            new CapturingHandler(HttpStatusCode.InternalServerError));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.TrySendAsync(
                CreateRequest(),
                new FakeSettings(),
                TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("api.day.app")]
    [InlineData("not a uri")]
    public async Task TrySendAsync_ReportsMalformedServerUrlAsConfigurationError(string serverUrl)
    {
        using var service = new BarkNotificationService(
            new FakeCredentialStore("device-key"),
            new CapturingHandler());

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.TrySendAsync(
                CreateRequest(),
                new FakeSettings(BarkServerUrl: serverUrl),
                TestContext.Current.CancellationToken));

        Assert.Contains("Bark 服务地址", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TrySendAsync_PropagatesCancellation()
    {
        using var service = new BarkNotificationService(
            new FakeCredentialStore("device-key"),
            new BlockingHandler());
        using var cancellation = new CancellationTokenSource();
        var task = service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(),
            cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
    }

    [Fact]
    public async Task TrySendAsync_ReusesInjectedHandlerAcrossSends()
    {
        var handler = new CapturingHandler();
        using var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        await service.TrySendAsync(CreateRequest(), new FakeSettings(), TestContext.Current.CancellationToken);
        await service.TrySendAsync(CreateRequest(), new FakeSettings(), TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.CallCount);
    }

    private static DesktopNotificationRequest CreateRequest() =>
        new(DesktopNotificationKind.Success, "E-Detection 测试推送", "测试正文");

    private sealed class FakeSettings(
        bool EnableBarkNotifications = true,
        string BarkServerUrl = "https://api.day.app",
        string BarkGroup = "E-Detection") : IBarkNotificationSettings
    {
        public bool EnableBarkNotifications { get; } = EnableBarkNotifications;

        public string BarkServerUrl { get; } = BarkServerUrl;

        public string BarkGroup { get; } = BarkGroup;
    }

    private sealed class FakeCredentialStore(string deviceKey) : IAppCredentialStore
    {
        public string GetNtfyToken() => "";

        public string GetBarkDeviceKey() => deviceKey;

        public string GetLlmApiKey() => "";
    }

    private sealed class CapturingHandler(HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        public Uri? RequestUri { get; private set; }

        public string? Body { get; private set; }

        public string? MediaType { get; private set; }

        public string? CharSet { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            RequestUri = request.RequestUri;
            if (request.Content is not null)
            {
                Body = await request.Content.ReadAsStringAsync(cancellationToken);
                MediaType = request.Content.Headers.ContentType?.MediaType;
                CharSet = request.Content.Headers.ContentType?.CharSet;
            }

            return new HttpResponseMessage(statusCode);
        }
    }

    private sealed class BlockingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }
}
