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
        var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);
        var settings = new FakeSettings(EnableBarkNotifications: false);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            settings,
            TestContext.Current.CancellationToken);

        Assert.False(sent);
        Assert.False(handler.WasCalled);
    }

    [Fact]
    public async Task TrySendAsync_ReturnsFalseWithoutDeviceKey()
    {
        var handler = new CapturingHandler();
        var service = new BarkNotificationService(new FakeCredentialStore(""), handler);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(),
            TestContext.Current.CancellationToken);

        Assert.False(sent);
        Assert.False(handler.WasCalled);
    }

    [Fact]
    public async Task TrySendAsync_PostsExpectedJsonPayload()
    {
        var handler = new CapturingHandler();
        var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(BarkGroup: "E-Detection"),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        Assert.Equal("https://api.day.app/push", handler.RequestUri?.ToString());

        using var document = JsonDocument.Parse(handler.Body!);
        var root = document.RootElement;
        Assert.Equal("device-key", root.GetProperty("device_key").GetString());
        Assert.Equal("E-Detection 测试推送", root.GetProperty("title").GetString());
        Assert.Equal("E-Detection", root.GetProperty("group").GetString());
        Assert.Contains("检测已完成", root.GetProperty("body").GetString());
    }

    [Fact]
    public async Task TrySendAsync_DoesNotDuplicatePushSuffix()
    {
        var handler = new CapturingHandler();
        var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(BarkServerUrl: "https://api.day.app/push/"),
            TestContext.Current.CancellationToken);

        Assert.Equal("https://api.day.app/push", handler.RequestUri?.ToString());
    }

    [Fact]
    public async Task TrySendAsync_ThrowsWhenServerReturnsError()
    {
        var handler = new CapturingHandler(HttpStatusCode.InternalServerError);
        var service = new BarkNotificationService(new FakeCredentialStore("device-key"), handler);

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.TrySendAsync(
                CreateRequest(),
                new FakeSettings(),
                TestContext.Current.CancellationToken));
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
        public bool WasCalled { get; private set; }

        public Uri? RequestUri { get; private set; }

        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            WasCalled = true;
            RequestUri = request.RequestUri;
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(statusCode);
        }
    }
}
