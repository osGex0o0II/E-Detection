namespace EDetection.Desktop.Models;

public sealed record UpdateCheckResult(
    string LatestVersion,
    string ReleaseName,
    string ReleaseUrl,
    string InstallerName,
    string InstallerDownloadUrl,
    string InstallerDigest,
    string ChecksumName,
    string ChecksumDownloadUrl,
    DateTimeOffset? PublishedAt,
    bool IsUpdateAvailable,
    string ReleaseTag = "",
    long InstallerSize = 0,
    bool IsImmutable = false,
    string MetadataTrust = "official-api",
    string SourceId = "github-api",
    string Notice = "",
    string ReleaseNotes = "")
{
    public bool HasInstallerDownload => !string.IsNullOrWhiteSpace(InstallerDownloadUrl);

    public bool HasInstallerDigest => !string.IsNullOrWhiteSpace(InstallerDigest);

    public bool HasChecksumAsset => !string.IsNullOrWhiteSpace(ChecksumDownloadUrl);

    public string PreferredActionUrl =>
        HasInstallerDownload || string.IsNullOrWhiteSpace(ReleaseUrl)
            ? InstallerDownloadUrl
            : ReleaseUrl;
}
