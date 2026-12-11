using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// The complete built-in transport catalogue.  Only the official GitHub API
/// and the official github.com release page are metadata sources.  Every mirror
/// below is a download accelerator whose URL is derived from the canonical
/// official <c>browser_download_url</c>; no mirror response can select a
/// different asset or version.
/// </summary>
public static class UpdateSourceCatalog
{
    public const string Owner = "osGex0o0II";
    public const string Repository = "E-Detection";
    public const string InstallerFileName = "EDetection-Setup-win-x64.exe";

    public static readonly Uri RepositoryUri =
        new($"https://github.com/{Owner}/{Repository}/");

    public static readonly Uri ReleasesPageUri =
        new($"{RepositoryUri}releases");

    public static readonly Uri LatestReleasePageUri =
        new($"{RepositoryUri}releases/latest");

    public static readonly Uri ReleasesAtomUri =
        new($"{RepositoryUri}releases.atom");

    public static readonly Uri LatestReleaseApiUri =
        new($"https://api.github.com/repos/{Owner}/{Repository}/releases/latest");

    public static readonly UpdateSource GitHubApi = new(
        "github-api",
        "GitHub API",
        new Uri("https://api.github.com/"),
        IsOfficial: true,
        SupportsMetadata: true);

    public static readonly UpdateSource GitHubSite = new(
        "github",
        "GitHub",
        new Uri("https://github.com/"),
        IsOfficial: true,
        SupportsMetadata: true);

    // Kept in a fixed, small list.  ghproxy.net is deliberately last because
    // it is the least predictable endpoint; an unavailable mirror only affects
    // transport, never metadata trust.
    public static readonly UpdateSource GhProxyCom = new(
        "gh-proxy-com",
        "gh-proxy.com",
        new Uri("https://gh-proxy.com/"),
        IsOfficial: false,
        SupportsMetadata: false);

    public static readonly UpdateSource GhProxyOrg = new(
        "gh-proxy-org",
        "gh-proxy.org/v4",
        new Uri("https://gh-proxy.org/v4/"),
        IsOfficial: false,
        SupportsMetadata: false);

    public static readonly UpdateSource GhFastTop = new(
        "ghfast-top",
        "ghfast.top",
        new Uri("https://ghfast.top/"),
        IsOfficial: false,
        SupportsMetadata: false);

    public static readonly UpdateSource GhProxyNet = new(
        "ghproxy-net",
        "ghproxy.net",
        new Uri("https://ghproxy.net/"),
        IsOfficial: false,
        SupportsMetadata: false);

    public static IReadOnlyList<UpdateSource> MetadataSources { get; } =
        [GitHubApi, GitHubSite];

    public static IReadOnlyList<UpdateSource> DownloadMirrors { get; } =
        [GhProxyCom, GhProxyOrg, GhFastTop, GhProxyNet];

    public static UpdateSource? Find(string sourceId) =>
        MetadataSources
            .Concat(DownloadMirrors)
            .FirstOrDefault(source => string.Equals(source.Id, sourceId, StringComparison.Ordinal));

    public static Uri BuildDownloadUri(UpdateSource source, Uri canonicalOfficialUri)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(canonicalOfficialUri);

        if (source.IsOfficial)
        {
            return canonicalOfficialUri;
        }

        var prefix = source.BaseUri.AbsoluteUri.EndsWith('/')
            ? source.BaseUri.AbsoluteUri
            : $"{source.BaseUri.AbsoluteUri}/";
        return new Uri(prefix + canonicalOfficialUri.AbsoluteUri, UriKind.Absolute);
    }
}
