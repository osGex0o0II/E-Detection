using System.Net;
using System.Net.Http.Headers;
using System.Reflection;

namespace EDetection.Desktop.Services;

internal static class UpdateHttp
{
    public const string GitHubApiVersion = "2022-11-28";

    public static HttpClient CreateClient(HttpMessageHandler? handler = null)
    {
        var client = handler is null
            ? new HttpClient(new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.GZip
                    | DecompressionMethods.Deflate
                    | DecompressionMethods.Brotli,
            })
            : new HttpClient(handler, disposeHandler: false);
        client.Timeout = Timeout.InfiniteTimeSpan;
        client.DefaultRequestHeaders.UserAgent.ParseAdd(BuildUserAgent());
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", GitHubApiVersion);
        return client;
    }

    public static string BuildUserAgent()
    {
        var assembly = Assembly.GetEntryAssembly() ?? typeof(UpdateHttp).Assembly;
        var version = assembly.GetName().Version;
        return version is null
            ? "EDetection-Desktop"
            : $"EDetection-Desktop/{version.Major}.{version.Minor}.{version.Build}";
    }

    public static void SetGitHubApiAccept(HttpRequestMessage request) =>
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));

    public static void SetInstallerAccept(HttpRequestMessage request) =>
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/octet-stream"));

    public static async Task<(HttpResponseMessage Response, Uri FinalUri)> SendWithRedirectsAsync(
        HttpClient client,
        Func<Uri, HttpRequestMessage> requestFactory,
        Uri uri,
        int maxRedirects,
        HttpCompletionOption completionOption,
        CancellationToken cancellationToken)
    {
        var current = uri;
        for (var redirects = 0; ; redirects++)
        {
            UpdateTrustPolicy.ValidateHttpsWithoutUserInfo(current, "更新地址");
            using var request = requestFactory(current);
            var response = await client
                .SendAsync(request, completionOption, cancellationToken)
                .ConfigureAwait(false);

            if (!IsRedirect(response.StatusCode))
            {
                return (response, current);
            }

            if (redirects >= maxRedirects)
            {
                response.Dispose();
                throw new UpdateTransportException($"更新地址重定向超过 {maxRedirects} 次。");
            }

            var location = response.Headers.Location;
            response.Dispose();
            if (location is null)
            {
                throw new UpdateTransportException("更新地址返回重定向，但没有提供目标地址。");
            }

            current = location.IsAbsoluteUri
                ? location
                : new Uri(current, location);
        }
    }

    public static bool IsRedirect(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Redirect
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    public static bool IsHtmlContent(HttpResponseMessage response)
    {
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        return mediaType is not null
               && mediaType.Contains("html", StringComparison.OrdinalIgnoreCase);
    }

    public static async Task<string> ReadLimitedStringAsync(
        HttpContent content,
        int maxBytes,
        CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        while (buffer.Length < maxBytes)
        {
            var remaining = Math.Min(chunk.Length, maxBytes - (int)buffer.Length);
            var read = await stream.ReadAsync(chunk.AsMemory(0, remaining), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            buffer.Write(chunk, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.ToArray());
    }
}
