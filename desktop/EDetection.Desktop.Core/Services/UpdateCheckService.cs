using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Xml.Linq;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Reads the official GitHub release metadata.  The third-party mirrors in
/// <see cref="UpdateSourceCatalog"/> are never asked for metadata; they only
/// participate later as download transports.
/// </summary>
public sealed class UpdateCheckService
{
    public const string OfficialLatestReleaseUrl =
        "https://github.com/osGex0o0II/E-Detection/releases/latest";

    private static readonly TimeSpan ApiRequestTimeout = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan PageRequestTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TotalCheckTimeout = TimeSpan.FromSeconds(15);
    private const int MaxMetadataBytes = 2 * 1024 * 1024;
    private const int MaxAtomBytes = 512 * 1024;

    private readonly UpdateCacheStore _cache;

    public UpdateCheckService(UpdateCacheStore? cache = null)
    {
        _cache = cache ?? new UpdateCacheStore();
    }

    public async Task<UpdateCheckResult> CheckLatestAsync(
        string currentVersion,
        HttpMessageHandler? handler = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);

        using var client = UpdateHttp.CreateClient(handler);
        using var total = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        total.CancelAfter(TotalCheckTimeout);

        UpdateCheckException? apiFailure;
        try
        {
            return await CheckOfficialApiAsync(client, currentVersion, total.Token, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (UpdateCheckException exception)
        {
            apiFailure = exception;
        }
        catch (HttpRequestException exception) when (!cancellationToken.IsCancellationRequested)
        {
            apiFailure = new UpdateCheckException(
                $"GitHub API 暂不可用：{exception.Message}");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            apiFailure = new UpdateCheckException("GitHub API 响应超时。");
        }
        catch (Exception exception) when (exception is JsonException
                                          or InvalidOperationException
                                          or UriFormatException)
        {
            apiFailure = new UpdateCheckException(
                $"GitHub API 返回了无法读取的发布信息：{exception.Message}");
        }

        if (total.IsCancellationRequested || cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new UpdateCheckException("检查更新超时，请稍后重试或检查网络。");
        }

        // The release job publishes a compact copy outside the REST API quota.
        try
        {
            var manifest = await ReadManifestAsync(client, currentVersion, total.Token).ConfigureAwait(false);
            if (manifest is not null)
            {
                _cache.Save(manifest, null, DateTimeOffset.UtcNow);
                return manifest;
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested &&
            ex is HttpRequestException or JsonException or InvalidOperationException or OperationCanceledException or UpdateCheckException or UpdateTransportException)
        {
            // A missing or malformed manifest must never authorize installation.
        }

        var notice = apiFailure.IsRateLimited
            ? apiFailure.Message
            : "";
        try
        {
            var page = await CheckOfficialReleasePageAsync(
                    client,
                    currentVersion,
                    notice,
                    total.Token,
                    cancellationToken)
                .ConfigureAwait(false);
            if (_cache.TryGetRelease(UpdateCacheStore.MaxMetadataAge, DateTimeOffset.UtcNow, out var known, out _)
                && known.ReleaseTag == page.ReleaseTag)
            {
                return FromCache(known, currentVersion, "使用最近核验的发布信息。");
            }

            return page;
        }
        catch (Exception exception) when ((exception is UpdateCheckException
                                           or HttpRequestException
                                           or OperationCanceledException
                                           or InvalidOperationException
                                           or System.Xml.XmlException)
                                          && !cancellationToken.IsCancellationRequested)
        {
            // Fall through to the official 24-hour cache.  A mirror is still
            // never consulted for metadata.
        }

        if (total.IsCancellationRequested || cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw new UpdateCheckException("检查更新超时，请稍后重试或检查网络。");
        }

        if (_cache.TryGetRelease(
                UpdateCacheStore.MaxMetadataAge,
                DateTimeOffset.UtcNow,
                out var cached,
                out _))
        {
            var cacheNotice = string.IsNullOrWhiteSpace(notice)
                ? "GitHub API 与发布页暂不可用，使用 24 小时内官方缓存元数据。"
                : $"{notice} 已改用 24 小时内官方缓存元数据。";
            return FromCache(cached, currentVersion, cacheNotice);
        }

        throw apiFailure;
    }

    private async Task<UpdateCheckResult> CheckOfficialApiAsync(
        HttpClient client,
        string currentVersion,
        CancellationToken totalToken,
        CancellationToken callerToken)
    {
        var cachedDocument = _cache.Load();
        using var request = new HttpRequestMessage(HttpMethod.Get, UpdateSourceCatalog.LatestReleaseApiUri);
        UpdateHttp.SetGitHubApiAccept(request);
        if (!string.IsNullOrWhiteSpace(cachedDocument.ETag)
            && cachedDocument.Release is { } previous && !IsNewer(previous.ReleaseTag, currentVersion))
        {
            request.Headers.TryAddWithoutValidation("If-None-Match", cachedDocument.ETag);
        }

        using var apiTimeout = CancellationTokenSource.CreateLinkedTokenSource(totalToken);
        apiTimeout.CancelAfter(ApiRequestTimeout);
        HttpResponseMessage response;
        try
        {
            response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, apiTimeout.Token)
                .ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!callerToken.IsCancellationRequested)
        {
            throw new UpdateCheckException("GitHub API 响应超时（6 秒）。");
        }

        using (response)
        {
            if (response.StatusCode == HttpStatusCode.NotModified)
            {
                if (cachedDocument.Release is null || !request.Headers.Contains("If-None-Match"))
                {
                    throw new UpdateCheckException("GitHub API 返回 304，但本地没有可用的官方缓存。");
                }

                var etag304 = response.Headers.ETag?.ToString() ?? cachedDocument.ETag;
                var result304 = FromCache(cachedDocument.Release, currentVersion, notice: "") with
                {
                    MetadataTrust = UpdateTrustPolicy.OfficialCacheTrust,
                    SourceId = "github-cache",
                };
                _cache.UpdateCheckedAt(result304, etag304, DateTimeOffset.UtcNow);
                return result304;
            }

            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            {
                throw BuildRateLimitException(response);
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new UpdateCheckException(
                    $"GitHub API 返回 {(int)response.StatusCode} {response.ReasonPhrase}。");
            }

            var json = await UpdateHttp
                .ReadLimitedStringAsync(response.Content, MaxMetadataBytes, apiTimeout.Token)
                .ConfigureAwait(false);
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var result = ParseRelease(root, currentVersion);
            _cache.Save(result, response.Headers.ETag?.ToString(), DateTimeOffset.UtcNow);
            return result;
        }
    }

    private static UpdateCheckResult ParseRelease(JsonElement root, string currentVersion)
    {
        var tag = GetString(root, "tag_name");
        if (string.IsNullOrWhiteSpace(tag))
        {
            throw new UpdateCheckException("GitHub API 未返回版本标签。");
        }

        var releaseName = GetString(root, "name");
        var releaseUrl = GetString(root, "html_url");
        if (string.IsNullOrWhiteSpace(releaseUrl))
        {
            releaseUrl = $"https://github.com/{UpdateSourceCatalog.Owner}/{UpdateSourceCatalog.Repository}/releases/tag/{Uri.EscapeDataString(tag)}";
        }

        var immutable = root.TryGetProperty("immutable", out var immutableElement)
            && immutableElement.ValueKind is JsonValueKind.True;
        var installer = FindInstallerAsset(root);
        var checksum = FindChecksumAsset(root);
        var releaseNotes = UpdatePresentation.SummarizeReleaseNotes(
            FirstNonEmpty(GetString(root, "body_text"), GetString(root, "body")));
        return new UpdateCheckResult(
            NormalizeVersionText(tag),
            string.IsNullOrWhiteSpace(releaseName) ? tag : releaseName,
            releaseUrl,
            installer.Name,
            installer.DownloadUrl,
            installer.Digest,
            checksum.Name,
            checksum.DownloadUrl,
            TryGetDateTimeOffset(root, "published_at"),
            IsNewer(tag, currentVersion),
            ReleaseTag: tag,
            InstallerSize: installer.Size,
            IsImmutable: immutable,
            MetadataTrust: UpdateTrustPolicy.OfficialApiTrust,
            SourceId: "github-api",
            ReleaseNotes: releaseNotes);
    }

    private static async Task<UpdateCheckResult?> ReadManifestAsync(
        HttpClient client, string currentVersion, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        using var response = await client.GetAsync(
            $"https://raw.githubusercontent.com/{UpdateSourceCatalog.Owner}/{UpdateSourceCatalog.Repository}/main/updates/latest.json",
            HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        var json = await UpdateHttp.ReadLimitedStringAsync(response.Content, MaxMetadataBytes, timeout.Token)
            .ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var result = ParseRelease(document.RootElement, currentVersion) with
        {
            MetadataTrust = UpdateTrustPolicy.OfficialManifestTrust,
            SourceId = "github-manifest",
        };
        return UpdateTrustPolicy.IsVerifiedRelease(result) && result.PublishedAt.HasValue
            && !string.IsNullOrWhiteSpace(result.ReleaseNotes) ? result : null;
    }

    private static async Task<UpdateCheckResult> CheckOfficialReleasePageAsync(
        HttpClient client,
        string currentVersion,
        string notice,
        CancellationToken totalToken,
        CancellationToken callerToken)
    {
        using var pageTimeout = CancellationTokenSource.CreateLinkedTokenSource(totalToken);
        pageTimeout.CancelAfter(PageRequestTimeout);
        using var request = new HttpRequestMessage(HttpMethod.Get, UpdateSourceCatalog.LatestReleasePageUri);
        request.Headers.Accept.ParseAdd("text/html");
        using var response = await client
            .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, pageTimeout.Token)
            .ConfigureAwait(false);

        if (UpdateHttp.IsRedirect(response.StatusCode)
            && response.Headers.Location is { } location)
        {
            var resolved = location.IsAbsoluteUri
                ? location
                : new Uri(UpdateSourceCatalog.LatestReleasePageUri, location);
            var tag = TryGetReleaseTagFromUri(resolved);
            if (!string.IsNullOrWhiteSpace(tag))
            {
                return BuildPageResult(tag, resolved.AbsoluteUri, notice: notice, currentVersion: currentVersion);
            }
        }

        // GitHub's Atom feed remains available when the HTML redirect is
        // blocked or the release page returns an interstitial.  It is still an
        // official github.com endpoint; no mirror participates.
        using var atomTimeout = CancellationTokenSource.CreateLinkedTokenSource(totalToken);
        atomTimeout.CancelAfter(PageRequestTimeout);
        using var atomRequest = new HttpRequestMessage(HttpMethod.Get, UpdateSourceCatalog.ReleasesAtomUri);
        atomRequest.Headers.Accept.ParseAdd("application/atom+xml");
        using var atomResponse = await client
            .SendAsync(atomRequest, HttpCompletionOption.ResponseHeadersRead, atomTimeout.Token)
            .ConfigureAwait(false);
        if (!atomResponse.IsSuccessStatusCode || UpdateHttp.IsHtmlContent(atomResponse))
        {
            throw new UpdateCheckException("官方发布页与 Atom 源均不可用。");
        }

        var atom = await UpdateHttp
            .ReadLimitedStringAsync(atomResponse.Content, MaxAtomBytes, atomTimeout.Token)
            .ConfigureAwait(false);
        var document = XDocument.Parse(atom);
        var entry = document.Root?
            .Elements()
            .FirstOrDefault(element => element.Name.LocalName == "entry");
        var entryTag = entry?.Elements().FirstOrDefault(element => element.Name.LocalName == "title")?.Value.Trim();
        if (string.IsNullOrWhiteSpace(entryTag))
        {
            throw new UpdateCheckException("官方 Atom 源未返回版本标签。");
        }

        var link = entry?
            .Elements()
            .FirstOrDefault(element =>
                element.Name.LocalName == "link"
                && string.Equals(
                    element.Attribute("rel")?.Value,
                    "alternate",
                    StringComparison.OrdinalIgnoreCase))?
            .Attribute("href")?.Value;
        var tagFromLink = link is null ? "" : TryGetReleaseTagFromUri(new Uri(link, UriKind.Absolute));
        var releaseUrl = string.IsNullOrWhiteSpace(link)
            ? $"https://github.com/{UpdateSourceCatalog.Owner}/{UpdateSourceCatalog.Repository}/releases/tag/{Uri.EscapeDataString(entryTag)}"
            : link;
        var published = entry?
            .Elements()
            .FirstOrDefault(element => element.Name.LocalName == "updated")?.Value;
        var publishedAt = DateTimeOffset.TryParse(
            published,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal,
            out var parsed)
            ? (DateTimeOffset?)parsed
            : null;
        return BuildPageResult(
            string.IsNullOrWhiteSpace(tagFromLink) ? entryTag : tagFromLink,
            releaseUrl,
            notice,
            currentVersion,
            publishedAt);
    }

    private static UpdateCheckResult BuildPageResult(
        string tag,
        string releaseUrl,
        string notice,
        string currentVersion,
        DateTimeOffset? publishedAt = null) =>
        new(
            NormalizeVersionText(tag),
            tag,
            releaseUrl,
            "",
            "",
            "",
            "",
            "",
            publishedAt,
            IsNewer(tag, currentVersion),
            ReleaseTag: tag,
            InstallerSize: 0,
            IsImmutable: false,
            MetadataTrust: UpdateTrustPolicy.OfficialPageTrust,
            SourceId: "github-page",
            Notice: notice);

    private static UpdateCheckResult FromCache(
        UpdateCacheRelease cached,
        string currentVersion,
        string notice) =>
        new(
            cached.LatestVersion,
            cached.ReleaseName,
            cached.ReleaseUrl,
            cached.InstallerName,
            cached.InstallerDownloadUrl,
            cached.InstallerDigest,
            cached.ChecksumName,
            cached.ChecksumDownloadUrl,
            cached.PublishedAt,
            IsNewer(cached.ReleaseTag.Length > 0 ? cached.ReleaseTag : cached.LatestVersion, currentVersion),
            ReleaseTag: cached.ReleaseTag,
            InstallerSize: cached.InstallerSize,
            IsImmutable: cached.IsImmutable,
            MetadataTrust: UpdateTrustPolicy.OfficialCacheTrust,
            SourceId: "github-cache",
            Notice: notice,
            ReleaseNotes: cached.ReleaseNotes);

    private static UpdateCheckException BuildRateLimitException(HttpResponseMessage response)
    {
        var resetText = "";
        if (response.Headers.TryGetValues("x-ratelimit-reset", out var values)
            && long.TryParse(values.FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var resetSeconds))
        {
            var resetAt = DateTimeOffset.FromUnixTimeSeconds(resetSeconds).ToLocalTime();
            resetText = $"限额将在 {resetAt:HH:mm} 重置";
        }
        else if (response.Headers.RetryAfter?.Delta is { } retryAfter)
        {
            resetText = $"请在 {Math.Max(1, (int)Math.Ceiling(retryAfter.TotalMinutes))} 分钟后重试";
        }

        var status = (int)response.StatusCode;
        var suffix = string.IsNullOrWhiteSpace(resetText) ? "" : $" {resetText}。";
        return new UpdateCheckException(
            $"GitHub API 已限流（HTTP {status}）。{suffix} 不会循环重试。")
        {
            IsRateLimited = true,
        };
    }

    private static bool IsNewer(string latestVersion, string currentVersion)
    {
        if (!SemanticVersionComparer.TryCompare(latestVersion, currentVersion, out var comparison))
        {
            return !string.Equals(
                NormalizeVersionText(latestVersion),
                NormalizeVersionText(currentVersion),
                StringComparison.OrdinalIgnoreCase);
        }

        return comparison > 0;
    }

    private static string NormalizeVersionText(string value)
    {
        var normalized = value.Trim();
        return normalized.StartsWith("v", StringComparison.OrdinalIgnoreCase)
            ? normalized[1..]
            : normalized;
    }

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    private static string FirstNonEmpty(params string[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    private static long GetInt64(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt64(out var parsed)
            ? parsed
            : 0;

    private static (string Name, string DownloadUrl, string Digest, long Size) FindInstallerAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets)
            || assets.ValueKind is not JsonValueKind.Array)
        {
            return ("", "", "", 0);
        }

        foreach (var asset in assets.EnumerateArray())
        {
            var name = GetString(asset, "name");
            if (!UpdateTrustPolicy.IsInstallerName(name))
            {
                continue;
            }

            var downloadUrl = GetString(asset, "browser_download_url");
            if (!UpdateTrustPolicy.TryGetOfficialInstallerUri(downloadUrl, out _))
            {
                continue;
            }

            return (
                name,
                downloadUrl,
                GetString(asset, "digest"),
                GetInt64(asset, "size"));
        }

        return ("", "", "", 0);
    }

    private static (string Name, string DownloadUrl) FindChecksumAsset(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets)
            || assets.ValueKind is not JsonValueKind.Array)
        {
            return ("", "");
        }

        var candidates = new List<(string Name, string DownloadUrl, int Score)>();
        foreach (var asset in assets.EnumerateArray())
        {
            var name = GetString(asset, "name");
            var downloadUrl = GetString(asset, "browser_download_url");
            if (string.IsNullOrWhiteSpace(name)
                || string.IsNullOrWhiteSpace(downloadUrl)
                || !name.EndsWith(".sha256.txt", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var score = 10;
            if (name.Contains(UpdateSourceCatalog.InstallerFileName, StringComparison.OrdinalIgnoreCase))
            {
                score += 100;
            }

            if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase)
                || name.Contains("x64", StringComparison.OrdinalIgnoreCase))
            {
                score += 20;
            }

            candidates.Add((name, downloadUrl, score));
        }

        var selected = candidates
            .OrderByDescending(candidate => candidate.Score)
            .ThenBy(candidate => candidate.Name, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        return selected.Score > 0
            ? (selected.Name, selected.DownloadUrl)
            : ("", "");
    }

    private static string TryGetReleaseTagFromUri(Uri uri)
    {
        if (!uri.Scheme.Equals(Uri.UriSchemeHttps)
            || !uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        var parts = uri.AbsolutePath
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 5
               && string.Equals(parts[0], UpdateSourceCatalog.Owner, StringComparison.OrdinalIgnoreCase)
               && string.Equals(parts[1], UpdateSourceCatalog.Repository, StringComparison.OrdinalIgnoreCase)
               && string.Equals(parts[2], "releases", StringComparison.OrdinalIgnoreCase)
               && string.Equals(parts[3], "tag", StringComparison.OrdinalIgnoreCase)
            ? Uri.UnescapeDataString(parts[4])
            : "";
    }

    private static DateTimeOffset? TryGetDateTimeOffset(JsonElement root, string name) =>
        root.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.String
        && DateTimeOffset.TryParse(value.GetString(), out var parsed)
            ? parsed
            : null;
}

public sealed class UpdateCheckException(string message) : Exception(message)
{
    public bool IsRateLimited { get; init; }
}
