using System.Text;
using System.Text.Json;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class BarkNotificationService(
    IAppCredentialStore credentials,
    HttpMessageHandler? handler = null)
{
    private static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(8);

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

        var deviceKey = credentials.GetBarkDeviceKey();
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

        using var client = handler is null
            ? new HttpClient { Timeout = SendTimeout }
            : new HttpClient(handler, disposeHandler: false) { Timeout = SendTimeout };
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json"),
        };

        using var response = await client.SendAsync(message, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        return true;
    }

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
        var trimmed = serverUrl.Trim().TrimEnd('/');
        return trimmed.EndsWith("/push", StringComparison.OrdinalIgnoreCase)
            ? new Uri(trimmed, UriKind.Absolute)
            : new Uri($"{trimmed}/push", UriKind.Absolute);
    }
}
