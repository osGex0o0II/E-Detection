using System.Security.Cryptography;
using System.Text;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Trust decisions for the update pipeline.  GitHub's official release
/// metadata is the only trust root.  A mirror can move bytes, but it cannot
/// choose the release, asset name, size or digest, and its metadata is never
/// consumed by <see cref="UpdateCheckService"/>.
/// </summary>
public static class UpdateTrustPolicy
{
    public const string OfficialApiTrust = "official-api";
    public const string OfficialManifestTrust = "official-manifest";
    public const string OfficialPageTrust = "official-page";
    public const string OfficialCacheTrust = "official-cache";
    public const string IntegrityVerifiedUnsignedText = "完整性通过，发布者未验证";

    public static bool IsInstallerName(string? name) =>
        string.Equals(name, UpdateSourceCatalog.InstallerFileName, StringComparison.OrdinalIgnoreCase);

    public static bool IsHttpsWithoutUserInfo(Uri uri) =>
        uri.IsAbsoluteUri
        && uri.Scheme == Uri.UriSchemeHttps
        && string.IsNullOrEmpty(uri.UserInfo);

    public static void ValidateHttpsWithoutUserInfo(Uri uri, string displayName)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps)
        {
            throw new UpdateTransportException($"{displayName}必须使用 HTTPS。");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new UpdateTransportException($"{displayName}不能包含用户名或密码。");
        }
    }

    public static bool IsOfficialReleaseAssetUri(Uri uri) =>
        IsHttpsWithoutUserInfo(uri)
        && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.StartsWith(
            $"/{UpdateSourceCatalog.Owner}/{UpdateSourceCatalog.Repository}/releases/download/",
            StringComparison.OrdinalIgnoreCase)
        && uri.AbsolutePath.EndsWith(
            $"/{UpdateSourceCatalog.InstallerFileName}",
            StringComparison.OrdinalIgnoreCase);

    public static bool TryGetOfficialInstallerUri(string? downloadUrl, out Uri uri)
    {
        uri = null!;
        if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var parsed)
            || !IsOfficialReleaseAssetUri(parsed))
        {
            return false;
        }

        uri = parsed;
        return true;
    }

    public static bool TryParseSha256(string? digest, out string hex)
    {
        hex = "";
        if (string.IsNullOrWhiteSpace(digest))
        {
            return false;
        }

        var value = digest.Trim();
        const string prefix = "sha256:";
        if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            value = value[prefix.Length..].Trim();
        }

        if (value.Length != 64 || !value.All(Uri.IsHexDigit))
        {
            return false;
        }

        hex = value.ToUpperInvariant();
        return true;
    }

    public static bool TryParseChecksumText(
        string? checksumText,
        string installerName,
        out string hex)
    {
        hex = "";
        if (string.IsNullOrWhiteSpace(checksumText))
        {
            return false;
        }

        string? firstMatch = null;
        foreach (var line in checksumText.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0)
            {
                continue;
            }

            var candidate = trimmed
                .Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries)
                .FirstOrDefault(token => token.Length == 64 && token.All(Uri.IsHexDigit));
            if (candidate is null)
            {
                var equalsIndex = trimmed.LastIndexOf('=');
                if (equalsIndex >= 0)
                {
                    candidate = trimmed[(equalsIndex + 1)..].Trim();
                }
            }

            if (candidate is null || candidate.Length != 64 || !candidate.All(Uri.IsHexDigit))
            {
                continue;
            }

            firstMatch ??= candidate;
            if (trimmed.Contains(installerName, StringComparison.OrdinalIgnoreCase))
            {
                hex = candidate.ToUpperInvariant();
                return true;
            }
        }

        if (firstMatch is null)
        {
            return false;
        }

        hex = firstMatch.ToUpperInvariant();
        return true;
    }

    public static bool IsVerifiedRelease(UpdateCheckResult result) =>
        result.MetadataTrust is OfficialApiTrust or OfficialManifestTrust
        && result.IsImmutable
        && CanAutoDownload(result)
        && TryParseSha256(result.InstallerDigest, out _)
        && Version.TryParse(result.LatestVersion, out var version)
        && version.Build >= 0
        && version.ToString(3) == result.LatestVersion
        && result.ReleaseTag == $"v{result.LatestVersion}"
        && result.InstallerDownloadUrl == $"{UpdateSourceCatalog.RepositoryUri}releases/download/{result.ReleaseTag}/{UpdateSourceCatalog.InstallerFileName}";

    public static bool CanAutoDownload(UpdateCheckResult result) =>
        result.MetadataTrust is OfficialApiTrust or OfficialManifestTrust or OfficialCacheTrust
        && result.HasInstallerDownload
        && result.InstallerSize > 0
        && IsInstallerName(result.InstallerName)
        && TryGetOfficialInstallerUri(result.InstallerDownloadUrl, out _)
        && (TryParseSha256(result.InstallerDigest, out _) || result.HasChecksumAsset);

    public static string DescribePublisher(bool authenticodeValid, string? expectedThumbprint = null, string? actualThumbprint = null)
    {
        // Reserved for the future pinned certificate check.  Today's releases
        // are unsigned, so a digest proves integrity only.
        if (authenticodeValid
            && !string.IsNullOrWhiteSpace(expectedThumbprint)
            && string.Equals(expectedThumbprint, actualThumbprint, StringComparison.OrdinalIgnoreCase))
        {
            return "完整性通过，发布者已验证";
        }

        return IntegrityVerifiedUnsignedText;
    }

    public static async Task<string> ComputeSha256Async(string path, CancellationToken cancellationToken)
    {
        await using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: 81920,
            useAsync: true);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken).ConfigureAwait(false);
        return Convert.ToHexString(hash);
    }

    public static string ComputeSha256(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}

public sealed class UpdateTransportException(string message, Exception? innerException = null)
    : Exception(message, innerException);
