using System.Net.Http.Headers;
using System.Text;
using EDetection.Desktop.Models;


namespace EDetection.Desktop.Services;

public sealed class NtfyNotificationService : IDisposable
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(8);

    private readonly IAppCredentialStore _credentials;
    private readonly HttpClient _client;

    public NtfyNotificationService(
        IAppCredentialStore credentials,
        HttpMessageHandler? handler = null)
    {
        _credentials = credentials;
        // One client for the service lifetime keeps the connection pool and DNS
        // cache warm; the service is a singleton, so this is one pool per app.
        _client = handler is null
            ? new HttpClient(NotificationHttpClientFactory.CreateHandler(), disposeHandler: true)
            : new HttpClient(handler, disposeHandler: false);
        _client.Timeout = SendTimeout;
    }

    public async Task<bool> TrySendAsync(
        DesktopNotificationRequest request,
        INtfyNotificationSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (!settings.EnableNtfyNotifications
            || string.IsNullOrWhiteSpace(settings.NtfyServerUrl)
            || string.IsNullOrWhiteSpace(settings.NtfyTopic))
        {
            return false;
        }

        var endpoint = BuildTopicEndpoint(settings.NtfyServerUrl, settings.NtfyTopic);
        EndpointSecurity.RequireHttpsOrLocal(endpoint, "ntfy 服务地址");
        var body = BuildRemoteNotificationBody(request.Kind, request.ActionUrl);
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain"),
        };

        message.Headers.TryAddWithoutValidation("Title", DiagnosticsRedactor.Redact(request.Title));
        message.Headers.TryAddWithoutValidation("Priority", BuildPriority(settings.SelectedNtfyPriorityIndex));
        message.Headers.TryAddWithoutValidation("Tags", BuildTags(request.Kind));
        if (request.Kind is DesktopNotificationKind.Update && !string.IsNullOrWhiteSpace(request.ActionUrl))
        {
            message.Headers.TryAddWithoutValidation("Click", request.ActionUrl);
        }

        var token = _credentials.GetNtfyToken();
        if (!string.IsNullOrWhiteSpace(token))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        using var response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return true;
    }

    public void Dispose() => _client.Dispose();

    // Remote bodies are built only from fixed copy and the validated action URL.
    // Free-form local text (including exception details) must never be forwarded
    // to a notification service, even for update notifications.
    private static string BuildRemoteNotificationBody(
        DesktopNotificationKind kind,
        string? actionUrl)
    {
        if (kind is DesktopNotificationKind.Update)
        {
            const string updateMessage = "发现新版本，请打开下载页面获取更新程序。";
            return string.IsNullOrWhiteSpace(actionUrl)
                ? updateMessage
                : $"{updateMessage}{Environment.NewLine}{actionUrl}";
        }

        return kind switch
        {
            DesktopNotificationKind.Success => "检测已完成，请回到本机查看报告和详情。",
            DesktopNotificationKind.Error => "检测未完成，请回到本机查看失败原因。",
            DesktopNotificationKind.Warning => "检测需要处理，请回到本机查看详情。",
            _ => "E-Detection 有新的状态，请回到本机查看详情。",
        };
    }

    private static Uri BuildTopicEndpoint(string serverUrl, string topic)
    {
        var baseUri = serverUrl.EndsWith("/", StringComparison.Ordinal)
            ? new Uri(serverUrl, UriKind.Absolute)
            : new Uri($"{serverUrl}/", UriKind.Absolute);
        return new Uri(baseUri, Uri.EscapeDataString(topic.Trim()));
    }

    private static string BuildPriority(int index) => Math.Clamp(index, 0, 4) switch
    {
        0 => "1",
        1 => "2",
        3 => "4",
        4 => "5",
        _ => "3",
    };

    private static string BuildTags(DesktopNotificationKind kind) => kind switch
    {
        DesktopNotificationKind.Success => "white_check_mark",
        DesktopNotificationKind.Warning => "warning",
        DesktopNotificationKind.Error => "rotating_light",
        DesktopNotificationKind.Update => "arrow_up",
        _ => "information_source",
    };
}
