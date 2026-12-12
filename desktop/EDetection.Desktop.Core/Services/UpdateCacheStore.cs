using System.Text.Json;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Small on-disk cache beside settings.json.  It stores only official API
/// metadata and its ETag for at most 24 hours.  No credential or mirror
/// response is ever written here.
/// </summary>
public sealed class UpdateCacheStore
{
    public static readonly TimeSpan MaxMetadataAge = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public UpdateCacheStore(string? cachePath = null)
    {
        CachePath = Path.GetFullPath(
            cachePath ?? Path.Combine(SettingsService.SettingsDirectory, "update-cache.json"));
    }

    public string CachePath { get; }

    public static string DefaultCachePath =>
        Path.Combine(SettingsService.SettingsDirectory, "update-cache.json");

    public UpdateCacheDocument Load()
    {
        try
        {
            if (!File.Exists(CachePath))
            {
                return new UpdateCacheDocument();
            }

            var json = File.ReadAllText(CachePath);
            return JsonSerializer.Deserialize<UpdateCacheDocument>(json, JsonOptions)
                ?? new UpdateCacheDocument();
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or JsonException
                                   or NotSupportedException
                                   or ArgumentException)
        {
            return new UpdateCacheDocument();
        }
    }

    public void Save(UpdateCheckResult result, string? etag, DateTimeOffset checkedAt)
    {
        if (!UpdateTrustPolicy.IsInstallerName(result.InstallerName)
            || !UpdateTrustPolicy.TryGetOfficialInstallerUri(result.InstallerDownloadUrl, out _))
        {
            return;
        }

        var document = new UpdateCacheDocument
        {
            ETag = etag ?? "",
            LastCheckedUtc = checkedAt,
            Release = new UpdateCacheRelease
            {
                LatestVersion = result.LatestVersion,
                ReleaseName = result.ReleaseName,
                ReleaseUrl = result.ReleaseUrl,
                ReleaseTag = result.ReleaseTag,
                InstallerName = result.InstallerName,
                InstallerDownloadUrl = result.InstallerDownloadUrl,
                InstallerDigest = result.InstallerDigest,
                InstallerSize = result.InstallerSize,
                ChecksumName = result.ChecksumName,
                ChecksumDownloadUrl = result.ChecksumDownloadUrl,
                PublishedAt = result.PublishedAt,
                IsImmutable = result.IsImmutable,
                MetadataTrust = result.MetadataTrust,
                SourceId = result.SourceId,
                ReleaseNotes = result.ReleaseNotes,
            },
        };

        WriteAtomic(document);
    }

    public void UpdateCheckedAt(UpdateCheckResult result, string? etag, DateTimeOffset checkedAt)
    {
        // A 304 response carries no body, so keep the cached release but renew
        // the 24-hour freshness window explicitly.
        Save(result, etag, checkedAt);
    }

    public bool TryGetRelease(
        TimeSpan maxAge,
        DateTimeOffset now,
        out UpdateCacheRelease release,
        out DateTimeOffset checkedAt)
    {
        release = null!;
        checkedAt = default;
        var document = Load();
        if (document.Release is null
            || document.LastCheckedUtc == default
            || now - document.LastCheckedUtc > maxAge
            || !UpdateTrustPolicy.IsInstallerName(document.Release.InstallerName)
            || !UpdateTrustPolicy.TryGetOfficialInstallerUri(document.Release.InstallerDownloadUrl, out _))
        {
            return false;
        }

        release = document.Release;
        checkedAt = document.LastCheckedUtc;
        return true;
    }

    private void WriteAtomic(UpdateCacheDocument document)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CachePath)!);
            var json = JsonSerializer.Serialize(document, JsonOptions);
            var tempPath = $"{CachePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            try
            {
                File.Move(tempPath, CachePath, overwrite: true);
            }
            catch
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                }

                throw;
            }
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException
                                   or ArgumentException)
        {
            // The cache is an optimization; a read-only profile must not break
            // the check or download path.
        }
    }
}

public sealed class UpdateCacheDocument
{
    public int Version { get; set; } = 1;

    public string ETag { get; set; } = "";

    public DateTimeOffset LastCheckedUtc { get; set; }

    public UpdateCacheRelease? Release { get; set; }
}

public sealed class UpdateCacheRelease
{
    public string LatestVersion { get; set; } = "";

    public string ReleaseName { get; set; } = "";

    public string ReleaseUrl { get; set; } = "";

    public string ReleaseTag { get; set; } = "";

    public string InstallerName { get; set; } = "";

    public string InstallerDownloadUrl { get; set; } = "";

    public string InstallerDigest { get; set; } = "";

    public long InstallerSize { get; set; }

    public string ChecksumName { get; set; } = "";

    public string ChecksumDownloadUrl { get; set; } = "";

    public DateTimeOffset? PublishedAt { get; set; }

    public bool IsImmutable { get; set; }

    public string MetadataTrust { get; set; } = "";

    public string SourceId { get; set; } = "";

    public string ReleaseNotes { get; set; } = "";
}
