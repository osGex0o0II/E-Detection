using System.Net;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Probes mirror transports with a short HEAD request and puts healthy
/// mirrors before the official GitHub URL.  Health is a transport hint only:
/// the canonical URL, asset name, size and SHA-256 all come from official
/// metadata, so an unhealthy or malicious mirror cannot change what is
/// downloaded or accepted.
/// </summary>
public sealed class UpdateSourceSelector
{
    public static readonly TimeSpan HealthRequestTimeout = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan HealthyCacheDuration = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan FailedCacheDuration = TimeSpan.FromMinutes(2);
    private const int MaxRedirects = 5;

    private readonly TimeProvider _timeProvider;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, HealthEntry> _health = new(StringComparer.Ordinal);

    public UpdateSourceSelector(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<IReadOnlyList<UpdateDownloadSource>> SelectDownloadSourcesAsync(
        UpdateCheckResult metadata,
        HttpMessageHandler? handler = null,
        CancellationToken cancellationToken = default)
    {
        if (!metadata.HasInstallerDownload
            || metadata.InstallerSize <= 0
            || !UpdateTrustPolicy.IsInstallerName(metadata.InstallerName)
            || !UpdateTrustPolicy.TryGetOfficialInstallerUri(metadata.InstallerDownloadUrl, out var canonical))
        {
            return [];
        }

        using var client = UpdateHttp.CreateClient(handler);
        var probes = UpdateSourceCatalog.DownloadMirrors
            .Select(mirror => ProbeMirrorAsync(client, mirror, canonical, metadata.InstallerSize, cancellationToken))
            .ToArray();
        var health = await Task.WhenAll(probes).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var sources = new List<UpdateDownloadSource>();
        for (var index = 0; index < UpdateSourceCatalog.DownloadMirrors.Count; index++)
        {
            if (!health[index])
            {
                continue;
            }

            var mirror = UpdateSourceCatalog.DownloadMirrors[index];
            Uri mirrorUri;
            try
            {
                mirrorUri = UpdateSourceCatalog.BuildDownloadUri(mirror, canonical);
            }
            catch (Exception exception) when (exception is FormatException or UriFormatException)
            {
                // A mirror base that cannot be combined with the canonical URL
                // is unusable; the remaining mirrors and official still run.
                continue;
            }

            sources.Add(new UpdateDownloadSource(
                mirror.Id,
                mirror.DisplayName,
                mirrorUri,
                IsOfficial: false));
        }

        // Official is always the final fallback.  It is never probed because
        // the canonical URL itself is the trust root.
        sources.Add(new UpdateDownloadSource(
            UpdateSourceCatalog.GitHubSite.Id,
            UpdateSourceCatalog.GitHubSite.DisplayName,
            canonical,
            IsOfficial: true));
        return sources;
    }

    public void ClearHealthCache()
    {
        lock (_gate)
        {
            _health.Clear();
        }
    }

    private async Task<bool> ProbeMirrorAsync(
        HttpClient client,
        UpdateSource mirror,
        Uri canonical,
        long expectedSize,
        CancellationToken cancellationToken)
    {
        var now = _timeProvider.GetUtcNow();
        if (TryGetCachedHealth(mirror.Id, now, out var cached))
        {
            return cached;
        }

        var healthy = false;
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(HealthRequestTimeout);
            var uri = UpdateSourceCatalog.BuildDownloadUri(mirror, canonical);
            var (response, _) = await UpdateHttp.SendWithRedirectsAsync(
                    client,
                    requestUri =>
                    {
                        var request = new HttpRequestMessage(HttpMethod.Head, requestUri);
                        UpdateHttp.SetInstallerAccept(request);
                        return request;
                    },
                    uri,
                    MaxRedirects,
                    HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token)
                .ConfigureAwait(false);
            using (response)
            {
                healthy = response.IsSuccessStatusCode
                    && !UpdateHttp.IsHtmlContent(response)
                    && response.Content.Headers.ContentLength == expectedSize;
            }
        }
        catch (Exception exception) when (exception is HttpRequestException
                                          or UpdateTransportException
                                          or OperationCanceledException
                                          or InvalidOperationException
                                          or FormatException
                                          or UriFormatException)
        {
            healthy = false;
        }

        StoreHealth(mirror.Id, healthy, _timeProvider.GetUtcNow());
        return healthy;
    }

    private bool TryGetCachedHealth(string sourceId, DateTimeOffset now, out bool healthy)
    {
        lock (_gate)
        {
            if (_health.TryGetValue(sourceId, out var entry) && now < entry.ExpiresAt)
            {
                healthy = entry.Healthy;
                return true;
            }
        }

        healthy = false;
        return false;
    }

    private void StoreHealth(string sourceId, bool healthy, DateTimeOffset now)
    {
        lock (_gate)
        {
            _health[sourceId] = new HealthEntry(
                healthy,
                now + (healthy ? HealthyCacheDuration : FailedCacheDuration));
        }
    }

    private sealed record HealthEntry(bool Healthy, DateTimeOffset ExpiresAt);
}
