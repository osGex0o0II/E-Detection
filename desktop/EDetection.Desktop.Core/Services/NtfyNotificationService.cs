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

    public async Task<PushChannelSendResult> TrySendChannelAsync(
        DesktopNotificationRequest request,
        PushChannelSettings channel,
        CancellationToken cancellationToken = default)
    {
        if (!channel.Enabled)
        {
            return PushChannelSendResult.Failure("渠道未启用。");
        }

        if (!string.Equals(
                channel.Provider,
                PushChannelProviders.Ntfy,
                StringComparison.OrdinalIgnoreCase))
        {
            return PushChannelSendResult.Failure("渠道类型不是 ntfy。");
        }

        if (string.IsNullOrWhiteSpace(channel.ServerUrl)
            || string.IsNullOrWhiteSpace(channel.Topic))
        {
            return PushChannelSendResult.Failure(
                "ntfy 配置不完整：请填写服务地址和主题。");
        }

        if (!PushChannelPolicy.IsValidNtfyTopic(channel.Topic))
        {
            return PushChannelSendResult.Failure(
                "ntfy 主题格式无效：只能使用字母、数字、下划线和短横线。");
        }

        Uri endpoint;
        try
        {
            endpoint = BuildTopicEndpoint(channel.ServerUrl, channel.Topic);
        }
        catch (UriFormatException)
        {
            return PushChannelSendResult.Failure("ntfy 服务地址无效。");
        }

        EndpointSecurity.RequireHttpsOrLocal(endpoint, "ntfy 服务地址");
        var token = _credentials.GetPushChannelSecret(
            channel.Id,
            PushCredentialSlot.Primary);

        for (var attempt = 0; attempt < PushChannelHttpRetry.MaxAttempts; attempt++)
        {
            using var message = BuildChannelMessage(
                request,
                endpoint,
                channel.PriorityIndex,
                token);

            HttpResponseMessage response;
            try
            {
                response = await _client.SendAsync(message, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException ex) when (
                attempt == 0 && PushChannelHttpRetry.IsTransientRequestFailure(ex))
            {
                continue;
            }
            catch (HttpRequestException ex)
            {
                return PushChannelSendResult.Failure(
                    DiagnosticsRedactor.Redact(ex.Message));
            }

            using (response)
            {
                var statusCode = (int)response.StatusCode;
                if (response.IsSuccessStatusCode)
                {
                    return PushChannelSendResult.Success(statusCode);
                }

                if (attempt == 0
                    && PushChannelHttpRetry.TryGetRetryDelay(response, out var retryDelay))
                {
                    await Task.Delay(retryDelay, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                return PushChannelSendResult.Failure(
                    $"ntfy 服务返回 HTTP {statusCode}。",
                    statusCode);
            }
        }

        return PushChannelSendResult.Failure("ntfy 推送在重试后仍然失败。");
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

        message.Headers.TryAddWithoutValidation("Title", BuildTitleHeader(request.Title));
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

    private static HttpRequestMessage BuildChannelMessage(
        DesktopNotificationRequest request,
        Uri endpoint,
        int priorityIndex,
        string token)
    {
        var body = BuildRemoteNotificationBody(request.Kind, request.ActionUrl);
        var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(body, Encoding.UTF8, "text/plain"),
        };

        message.Headers.TryAddWithoutValidation("Title", BuildTitleHeader(request.Title));
        message.Headers.TryAddWithoutValidation("Priority", BuildPriority(priorityIndex));
        message.Headers.TryAddWithoutValidation("Tags", BuildTags(request.Kind));
        if (request.Kind is DesktopNotificationKind.Update
            && !string.IsNullOrWhiteSpace(request.ActionUrl))
        {
            message.Headers.TryAddWithoutValidation("Click", request.ActionUrl);
        }

        if (!string.IsNullOrWhiteSpace(token))
        {
            message.Headers.Authorization = new AuthenticationHeaderValue(
                "Bearer",
                token.Trim());
        }

        return message;
    }

    // HTTP header values are ASCII on the wire.  ntfy documents RFC 2047
    // encoded words for non-ASCII titles; without this the server is never
    // reached because HttpClient rejects the header before sending.
    private static string BuildTitleHeader(string title)
    {
        var redacted = DiagnosticsRedactor.Redact(title);
        if (redacted.All(static character => character <= 0x7F))
        {
            return redacted;
        }

        return $"=?UTF-8?B?{Convert.ToBase64String(Encoding.UTF8.GetBytes(redacted))}?=";
    }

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
