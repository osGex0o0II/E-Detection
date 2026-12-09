using System.Net;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class NtfyNotificationServiceTests
{
    [Fact]
    public async Task TrySendAsync_ReturnsFalseWhenDisabledOrIncomplete()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);

        Assert.False(await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(EnableNtfyNotifications: false),
            TestContext.Current.CancellationToken));
        Assert.False(await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(NtfyTopic: "  "),
            TestContext.Current.CancellationToken));
        Assert.False(await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(NtfyServerUrl: ""),
            TestContext.Current.CancellationToken));
        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task TrySendAsync_PostsExpectedRequest()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(
            new FakeCredentialStore("secret-token"),
            handler);

        var sent = await service.TrySendAsync(
            CreateRequest(),
            new FakeSettings(),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        Assert.Equal("https://ntfy.sh/edetection-smoke", handler.RequestUri?.ToString());
        Assert.True(handler.Title?.StartsWith("=?UTF-8?B?", StringComparison.Ordinal));
        Assert.Equal("E-Detection 测试推送", DecodeRfc2047(handler.Title!));
        Assert.Equal("3", handler.Priority);
        Assert.Equal("white_check_mark", handler.Tags);
        Assert.Equal("Bearer secret-token", handler.Authorization);
        Assert.Contains("检测已完成", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TrySendAsync_UpdateRequestCarriesClickAndBodyUrl()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);
        const string actionUrl = "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.4";
        var request = new DesktopNotificationRequest(
            DesktopNotificationKind.Update,
            "发现新版本",
            "可更新到 2.0.4",
            ActionUrl: actionUrl);

        var sent = await service.TrySendAsync(
            request,
            new FakeSettings(),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        Assert.Equal("arrow_up", handler.Tags);
        Assert.Equal(actionUrl, handler.Click);
        Assert.Contains(actionUrl, handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TrySendAsync_UpdateRequestDoesNotForwardFreeFormMessage()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);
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
        Assert.Contains(actionUrl, handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("access denied", handler.Body, StringComparison.Ordinal);
        Assert.DoesNotContain("settings.json", handler.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TrySendAsync_RejectsRemotePlainHttp()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.TrySendAsync(
                CreateRequest(),
                new FakeSettings(NtfyServerUrl: "http://example.test"),
                TestContext.Current.CancellationToken));

        Assert.Equal(0, handler.CallCount);
    }

    [Fact]
    public async Task TrySendAsync_ThrowsWhenServerReturnsError()
    {
        using var service = new NtfyNotificationService(
            new FakeCredentialStore(),
            new CapturingHandler(HttpStatusCode.ServiceUnavailable));

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            service.TrySendAsync(
                CreateRequest(),
                new FakeSettings(),
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task TrySendAsync_ReusesInjectedHandlerAcrossSends()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);

        await service.TrySendAsync(CreateRequest(), new FakeSettings(), TestContext.Current.CancellationToken);
        await service.TrySendAsync(CreateRequest(), new FakeSettings(), TestContext.Current.CancellationToken);

        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task TrySendAsync_LeavesAsciiTitleReadable()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);

        var sent = await service.TrySendAsync(
            new DesktopNotificationRequest(DesktopNotificationKind.Success, "Build finished", "ok"),
            new FakeSettings(),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        Assert.Equal("Build finished", handler.Title);
    }

    [Fact]
    public async Task TrySendAsync_EncodesNonAsciiTitleAsRfc2047()
    {
        var handler = new CapturingHandler();
        using var service = new NtfyNotificationService(new FakeCredentialStore(), handler);
        const string title = "检测成功 · E-Detection";

        var sent = await service.TrySendAsync(
            new DesktopNotificationRequest(DesktopNotificationKind.Success, title, "ok"),
            new FakeSettings(),
            TestContext.Current.CancellationToken);

        Assert.True(sent);
        Assert.StartsWith("=?UTF-8?B?", handler.Title, StringComparison.Ordinal);
        Assert.EndsWith("?=", handler.Title, StringComparison.Ordinal);
        Assert.Equal(title, DecodeRfc2047(handler.Title!));
    }

    private static string DecodeRfc2047(string value)
    {
        const string prefix = "=?UTF-8?B?";
        const string suffix = "?=";
        Assert.StartsWith(prefix, value, StringComparison.Ordinal);
        Assert.EndsWith(suffix, value, StringComparison.Ordinal);
        var base64 = value[prefix.Length..^suffix.Length];
        return System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(base64));
    }

    private static DesktopNotificationRequest CreateRequest() =>
        new(DesktopNotificationKind.Success, "E-Detection 测试推送", "测试正文");

    private sealed class FakeSettings(
        bool EnableNtfyNotifications = true,
        string NtfyServerUrl = "https://ntfy.sh",
        string NtfyTopic = "edetection-smoke",
        int SelectedNtfyPriorityIndex = 2) : INtfyNotificationSettings
    {
        public bool EnableNtfyNotifications { get; } = EnableNtfyNotifications;

        public string NtfyServerUrl { get; } = NtfyServerUrl;

        public string NtfyTopic { get; } = NtfyTopic;

        public int SelectedNtfyPriorityIndex { get; } = SelectedNtfyPriorityIndex;
    }

    private sealed class FakeCredentialStore(string token = "") : IAppCredentialStore
    {
        public string GetNtfyToken() => token;

        public string GetBarkDeviceKey() => "";

        public string GetLlmApiKey() => "";
    }

    private sealed class CapturingHandler(HttpStatusCode statusCode = HttpStatusCode.OK) : HttpMessageHandler
    {
        public int CallCount { get; private set; }

        public Uri? RequestUri { get; private set; }

        public string? Body { get; private set; }

        public string? Title { get; private set; }

        public string? Priority { get; private set; }

        public string? Tags { get; private set; }

        public string? Click { get; private set; }

        public string? Authorization { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            RequestUri = request.RequestUri;
            Body = request.Content is null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);
            Title = GetHeader(request, "Title");
            Priority = GetHeader(request, "Priority");
            Tags = GetHeader(request, "Tags");
            Click = GetHeader(request, "Click");
            Authorization = request.Headers.Authorization?.ToString();
            return new HttpResponseMessage(statusCode);
        }

        private static string? GetHeader(HttpRequestMessage request, string name) =>
            request.Headers.TryGetValues(name, out var values)
                ? values.FirstOrDefault()
                : null;
    }
}
