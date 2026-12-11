using System.Net.Http.Headers;
using System.Text.Json;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class BarkNotificationService : IDisposable
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(8);

    private readonly IAppCredentialStore _credentials;
    private readonly HttpClient _client;

    public BarkNotificationService(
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
                PushChannelProviders.Bark,
                StringComparison.OrdinalIgnoreCase))
        {
            return PushChannelSendResult.Failure("渠道类型不是 Bark。");
        }

        if (string.IsNullOrWhiteSpace(channel.ServerUrl))
        {
            return PushChannelSendResult.Failure(
                "Bark 配置不完整：请填写服务地址。");
        }

        var deviceKey = _credentials.GetPushChannelSecret(
            channel.Id,
            PushCredentialSlot.Primary);
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return PushChannelSendResult.Failure(
                "Bark 配置不完整：请保存设备密钥。");
        }

        var endpoint = BuildPushEndpoint(channel.ServerUrl);
        EndpointSecurity.RequireHttpsOrLocal(endpoint, "Bark 服务地址");

        for (var attempt = 0; attempt < PushChannelHttpRetry.MaxAttempts; attempt++)
        {
            using var message = BuildChannelMessage(
                request,
                endpoint,
                channel.Group,
                deviceKey.Trim());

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
                    $"Bark 服务返回 HTTP {statusCode}。",
                    statusCode);
            }
        }

        return PushChannelSendResult.Failure("Bark 推送在重试后仍然失败。");
    }

    public async Task<bool> TrySendAsync(
        DesktopNotificationRequest request,
        IBarkNotificationSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (!settings.EnableBarkNotifications
            || string.IsNullOrWhiteSpace(settings.BarkServerUrl))
        {
            return false;
        }

        var deviceKey = _credentials.GetBarkDeviceKey();
        if (string.IsNullOrWhiteSpace(deviceKey))
        {
            return false;
        }

        var endpoint = BuildPushEndpoint(settings.BarkServerUrl);
        EndpointSecurity.RequireHttpsOrLocal(endpoint, "Bark 服务地址");

        var payload = new Dictionary<string, object?>
        {
            ["device_key"] = deviceKey.Trim(),
            ["title"] = DiagnosticsRedactor.Redact(request.Title),
            ["body"] = BuildRemoteNotificationBody(request),
        };
        if (!string.IsNullOrWhiteSpace(settings.BarkGroup))
        {
            payload["group"] = settings.BarkGroup.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.ActionUrl))
        {
            payload["url"] = request.ActionUrl;
        }

        using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8",
        };

        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = content,
        };

        using var response = await _client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return true;
    }

    public void Dispose() => _client.Dispose();

    private static HttpRequestMessage BuildChannelMessage(
        DesktopNotificationRequest request,
        Uri endpoint,
        string group,
        string deviceKey)
    {
        var payload = new Dictionary<string, object?>
        {
            ["device_key"] = deviceKey,
            ["title"] = DiagnosticsRedactor.Redact(request.Title),
            ["body"] = BuildRemoteNotificationBody(request),
        };
        if (!string.IsNullOrWhiteSpace(group))
        {
            payload["group"] = group.Trim();
        }

        if (!string.IsNullOrWhiteSpace(request.ActionUrl))
        {
            payload["url"] = request.ActionUrl;
        }

        var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json")
        {
            CharSet = "utf-8",
        };

        return new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = content,
        };
    }

    private static string BuildRemoteNotificationBody(DesktopNotificationRequest request)
    {
        if (request.Kind is DesktopNotificationKind.Update)
        {
            // Update notifications carry only fixed copy and the already
            // validated action URL.  Local free-form text (for example an
            // exception message) must never reach a remote service.
            const string updateMessage = "发现新版本，请打开下载页面获取更新程序。";
            return string.IsNullOrWhiteSpace(request.ActionUrl)
                ? updateMessage
                : $"{updateMessage}{Environment.NewLine}{request.ActionUrl}";
        }

        return request.Kind switch
        {
            DesktopNotificationKind.Success => "检测已完成，请回到本机查看报告和详情。",
            DesktopNotificationKind.Error => "检测未完成，请回到本机查看失败原因。",
            DesktopNotificationKind.Warning => "检测需要处理，请回到本机查看详情。",
            _ => "E-Detection 有新的状态，请回到本机查看详情。",
        };
    }

    private static Uri BuildPushEndpoint(string serverUrl)
    {
        Uri uri;
        try
        {
            uri = new Uri(serverUrl.Trim(), UriKind.Absolute);
        }
        catch (UriFormatException)
        {
            throw new InvalidOperationException("请填写有效的 Bark 服务地址。");
        }

        var path = uri.AbsolutePath.TrimEnd('/');
        if (!path.EndsWith("/push", StringComparison.OrdinalIgnoreCase))
        {
            path += "/push";
        }

        return new UriBuilder(uri)
        {
            Path = path,
            Query = "",
            Fragment = "",
        }.Uri;
    }
}
