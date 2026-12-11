using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

internal sealed class StubHttpMessageHandler(
    Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
{
    private readonly ConcurrentQueue<RequestSnapshot> _requests = new();

    public IReadOnlyList<RequestSnapshot> Requests => _requests.ToArray();

    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _requests.Enqueue(RequestSnapshot.From(request));
        return Task.FromResult(responder(request));
    }
}

internal sealed record RequestSnapshot(
    Uri Uri,
    HttpMethod Method,
    string Accept,
    string UserAgent,
    string GitHubApiVersion,
    string IfNoneMatch,
    string Range)
{
    public static RequestSnapshot From(HttpRequestMessage request) =>
        new(
            request.RequestUri!,
            request.Method,
            string.Join(",", request.Headers.Accept.Select(value => value.MediaType)),
            request.Headers.UserAgent.ToString(),
            request.Headers.TryGetValues("X-GitHub-Api-Version", out var apiVersion)
                ? string.Join(",", apiVersion)
                : "",
            request.Headers.TryGetValues("If-None-Match", out var etag)
                ? string.Join(",", etag)
                : "",
            request.Headers.Range?.ToString() ?? "");
}

internal static class TestResponses
{
    public static HttpResponseMessage Json(
        string json,
        string? etag = null,
        HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        if (!string.IsNullOrWhiteSpace(etag))
        {
            response.Headers.ETag = new EntityTagHeaderValue(etag);
        }

        return response;
    }

    public static HttpResponseMessage Text(
        string text,
        string mediaType = "text/plain",
        HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var response = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(text, Encoding.UTF8, mediaType),
        };
        return response;
    }

    public static HttpResponseMessage Binary(
        byte[] bytes,
        string mediaType = "application/octet-stream",
        HttpStatusCode statusCode = HttpStatusCode.OK,
        long? contentLength = null)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        content.Headers.ContentLength = contentLength ?? bytes.LongLength;
        return new HttpResponseMessage(statusCode) { Content = content };
    }

    public static HttpResponseMessage BinaryWithoutContentLength(
        byte[] bytes,
        string mediaType = "application/octet-stream",
        HttpStatusCode statusCode = HttpStatusCode.OK)
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        content.Headers.ContentLength = null;
        return new HttpResponseMessage(statusCode) { Content = content };
    }

    public static HttpResponseMessage MalformedRedirect(string rawLocation)
    {
        var response = new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.TryAddWithoutValidation("Location", rawLocation);
        return response;
    }

    public static HttpResponseMessage Html(string html, HttpStatusCode statusCode = HttpStatusCode.OK) =>
        Text(html, "text/html", statusCode);

    public static HttpResponseMessage Status(HttpStatusCode statusCode) =>
        new(statusCode);

    public static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri(location, UriKind.Absolute) },
        };
}

internal sealed class ManualTimeProvider(DateTimeOffset now) : TimeProvider
{
    private DateTimeOffset _now = now;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

internal static class UpdateTestData
{
    public const string InstallerName = "EDetection-Setup-win-x64.exe";
    public const string InstallerUrl =
        "https://github.com/osGex0o0II/E-Detection/releases/download/v2.0.5/EDetection-Setup-win-x64.exe";
    public const string ReleaseUrl =
        "https://github.com/osGex0o0II/E-Detection/releases/tag/v2.0.5";
    public const string ChecksumUrl =
        "https://github.com/osGex0o0II/E-Detection/releases/download/v2.0.5/EDetection-Setup-win-x64.exe.sha256.txt";

    public static string Sha256(byte[] bytes) =>
        $"sha256:{Convert.ToHexString(SHA256.HashData(bytes))}";

    public static UpdateCheckResult Metadata(
        long size = 16,
        string digest = "",
        string checksumUrl = "",
        bool immutable = true) =>
        new(
            "2.0.5",
            "E-Detection 2.0.5",
            ReleaseUrl,
            InstallerName,
            InstallerUrl,
            digest,
            string.IsNullOrWhiteSpace(checksumUrl) ? "" : InstallerName + ".sha256.txt",
            checksumUrl,
            DateTimeOffset.Parse("2026-12-01T08:00:00Z"),
            IsUpdateAvailable: true,
            ReleaseTag: "v2.0.5",
            InstallerSize: size,
            IsImmutable: immutable,
            MetadataTrust: UpdateTrustPolicy.OfficialApiTrust,
            SourceId: "github-api");

    public static UpdateDownloadSource Mirror(string host = "gh-proxy.com") =>
        new(
            host.Replace('.', '-'),
            host,
            new Uri($"https://{host}/" + InstallerUrl),
            IsOfficial: false);

    public static UpdateDownloadSource Official() =>
        new("github", "GitHub", new Uri(InstallerUrl), IsOfficial: true);
}
