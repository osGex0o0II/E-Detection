using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class LlmAssistantServiceTests
{
    [Theory]
    [InlineData("https://api.openai.com/v1", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://api.openai.com/v1/", "https://api.openai.com/v1/chat/completions")]
    [InlineData("https://gateway.example.com/openai", "https://gateway.example.com/openai/chat/completions")]
    [InlineData("https://gateway.example.com", "https://gateway.example.com/chat/completions")]
    [InlineData("https://open.bigmodel.cn/api/paas/v4", "https://open.bigmodel.cn/api/paas/v4/chat/completions")]
    [InlineData("http://localhost:11434/v1", "http://localhost:11434/v1/chat/completions")]
    [InlineData("http://127.0.0.1:11434", "http://127.0.0.1:11434/chat/completions")]
    [InlineData("https://gateway.example.com/chat/completions", "https://gateway.example.com/chat/completions")]
    public void BuildEndpoint_AppendsTheChatCompletionsRoute(
        string input,
        string expected)
    {
        Assert.Equal(expected, LlmAssistantService.BuildEndpoint(input).AbsoluteUri.TrimEnd('/'));
    }

    [Fact]
    public void BuildEndpoint_KeepsACompleteRouteAndItsQuery()
    {
        var endpoint = LlmAssistantService.BuildEndpoint(
            "https://gateway.example.com/v1/chat/completions?api-version=2026-01-01");

        Assert.Equal("/v1/chat/completions", endpoint.AbsolutePath);
        Assert.Equal("?api-version=2026-01-01", endpoint.Query);
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("ftp://gateway.example.com/v1")]
    [InlineData("C:\\temp\\chat")]
    public void BuildEndpoint_RejectsMalformedOrUnsupportedAddressesWithAReadableError(string input)
    {
        var exception = Assert.Throws<InvalidOperationException>(
            () => LlmAssistantService.BuildEndpoint(input));

        Assert.Contains("OpenAI 兼容", exception.Message);
    }

    [Fact]
    public async Task LocalServiceWithoutAKey_SendsNoAuthorizationHeader()
    {
        var handler = CreateHandler();
        var service = new LlmAssistantService(new SlotCredentialStore(), handler);
        var settings = new TestSettings(
            "http://localhost:11434/v1",
            "qwen3:8b");

        var response = await service.TestConnectionAsync(
            settings,
            TestContext.Current.CancellationToken);

        Assert.Equal("OK", response);
        Assert.NotNull(handler.LastRequest);
        Assert.Null(handler.LastRequest!.Headers.Authorization);
        Assert.Equal("http://localhost:11434/v1/chat/completions", handler.LastRequest.RequestUri!.AbsoluteUri);
    }

    [Fact]
    public async Task RemoteServiceWithoutAKey_FailsBeforeSendingTheRequest()
    {
        var handler = CreateHandler();
        var service = new LlmAssistantService(new SlotCredentialStore(), handler);
        var settings = new TestSettings(
            "https://api.openai.com/v1",
            "gpt-4.1-mini");

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.TestConnectionAsync(
                settings,
                TestContext.Current.CancellationToken));

        Assert.Contains("访问密钥", exception.Message);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task RemoteService_UsesOnlyTheKeySavedForItsOwnSlot()
    {
        var credentials = new SlotCredentialStore();
        credentials.SaveLlmApiKey("deepseek", "deepseek-secret");
        var handler = CreateHandler();
        var service = new LlmAssistantService(credentials, handler);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.TestConnectionAsync(
                new TestSettings(
                    "https://api.openai.com/v1",
                    "gpt-4.1-mini"),
                TestContext.Current.CancellationToken));

        Assert.Contains("访问密钥", exception.Message);
        Assert.Null(handler.LastRequest);

        await service.TestConnectionAsync(
            new TestSettings(
                "https://api.deepseek.com/v1",
                "deepseek-chat"),
            TestContext.Current.CancellationToken);

        Assert.NotNull(handler.LastRequest);
        Assert.Equal(
            new AuthenticationHeaderValue("Bearer", "deepseek-secret"),
            handler.LastRequest!.Headers.Authorization);
    }

    [Fact]
    public async Task SwitchingEndpoint_NeverSendsThePreviousServicesKey()
    {
        var credentials = new SlotCredentialStore();
        credentials.SaveLlmApiKey("openai", "openai-secret");
        var handler = CreateHandler();
        var service = new LlmAssistantService(credentials, handler);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.TestConnectionAsync(
                new TestSettings(
                    "https://gateway.example.com/v1",
                    "custom-model"),
                TestContext.Current.CancellationToken));

        Assert.Contains("访问密钥", exception.Message);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task CompleteChatCompletionsAddress_IsUsedAsProvided()
    {
        var credentials = new SlotCredentialStore();
        credentials.SaveLlmApiKey(
            LlmPresetCatalog.ResolveSlot("https://api.openai.com/v1/chat/completions"),
            "openai-secret");
        var handler = CreateHandler();
        var service = new LlmAssistantService(credentials, handler);

        await service.TestConnectionAsync(
            new TestSettings(
                "https://api.openai.com/v1/chat/completions",
                "gpt-4.1-mini"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            "https://api.openai.com/v1/chat/completions",
            handler.LastRequest!.RequestUri!.AbsoluteUri);
        Assert.Equal("Bearer", handler.LastRequest.Headers.Authorization?.Scheme);
        Assert.Equal("openai-secret", handler.LastRequest.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task RemoteHttpEndpoint_IsRejectedEvenWithAKey()
    {
        var credentials = new SlotCredentialStore();
        credentials.SaveLlmApiKey(LlmPresetCatalog.ResolveSlot("http://api.example.com/v1"), "secret");
        var handler = CreateHandler();
        var service = new LlmAssistantService(credentials, handler);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.TestConnectionAsync(
                new TestSettings(
                    "http://api.example.com/v1",
                    "example-model"),
                TestContext.Current.CancellationToken));

        Assert.Contains("HTTPS", exception.Message);
        Assert.Null(handler.LastRequest);
    }

    [Fact]
    public async Task Payload_ContainsTheTrimmedModelAndPrompt()
    {
        var handler = CreateHandler();
        var service = new LlmAssistantService(new SlotCredentialStore(), handler);

        await service.ExplainDetailAsync(
            new TestSettings("http://localhost:11434/v1", " qwen3:8b "),
            "voltage anomaly",
            TestContext.Current.CancellationToken);

        Assert.NotNull(handler.LastBody);
        using var document = JsonDocument.Parse(handler.LastBody!);
        Assert.Equal("qwen3:8b", document.RootElement.GetProperty("model").GetString());
        var content = document.RootElement.GetProperty("messages")[0].GetProperty("content").GetString();
        Assert.Contains("voltage anomaly", content);
    }

    private static StubHttpMessageHandler CreateHandler() =>
        new(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"choices":[{"message":{"content":"OK"}}]}""",
                Encoding.UTF8,
                "application/json"),
        });

    private sealed class TestSettings(string endpoint, string model) : ILlmAssistantSettings
    {
        public bool EnableLlmAssistant => true;

        public string LlmEndpoint => endpoint;

        public string LlmModel => model;
    }

    private sealed class SlotCredentialStore : IAppCredentialStore
    {
        private readonly Dictionary<string, string> _secrets = new(StringComparer.Ordinal);

        public string GetNtfyToken() => "";

        public string GetBarkDeviceKey() => "";

        public string GetLlmApiKey(string slot) =>
            _secrets.TryGetValue(slot, out var secret) ? secret : "";

        public void SaveLlmApiKey(string slot, string secret) => _secrets[slot] = secret;

        public void ClearLlmApiKey(string slot) => _secrets.Remove(slot);

        public bool HasLlmApiKey(string slot) => _secrets.ContainsKey(slot);

        public bool HasAnySavedLlmApiKey() => _secrets.Count > 0;
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, HttpResponseMessage> responseFactory) : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest { get; private set; }

        public string? LastBody { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            LastRequest = request;
            if (request.Content is not null)
            {
                LastBody = await request.Content.ReadAsStringAsync(cancellationToken);
            }

            return responseFactory(request);
        }
    }
}
