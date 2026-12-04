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

    private static string BuildRemoteNotificationBody(DesktopNotificationRequest request)
    {
        if (request.Kind is DesktopNotificationKind.Update)
        {
            return DiagnosticsRedactor.Redact(request.Message);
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
