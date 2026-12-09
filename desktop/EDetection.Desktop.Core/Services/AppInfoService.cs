using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public sealed class AppInfoService
{
    private const int DisplayBuildHashLength = 7;
    private const string Unknown = "未知";
    private const string ReleaseInfoFileName = "release-info.txt";

    public static string FormatDisplayVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return version;
        }

        var metadataIndex = version.IndexOf('+', StringComparison.Ordinal);
        if (metadataIndex < 0 || metadataIndex == version.Length - 1)
        {
            return version;
        }

        var metadata = version[(metadataIndex + 1)..];
        var shortLength = Math.Min(metadata.Length, DisplayBuildHashLength);
        return $"{version[..(metadataIndex + 1)]}{metadata[..shortLength]}";
    }

    // Normal UI shows the product version alone.  Build metadata stays in the
    // About dialog's technical section and in diagnostics.
    public static string FormatProductVersion(string version)
    {
        if (string.IsNullOrWhiteSpace(version))
        {
            return version;
        }

        var metadataIndex = version.IndexOf('+', StringComparison.Ordinal);
        return metadataIndex < 0 ? version : version[..metadataIndex];
    }

    public AppInfo GetInfo(Assembly? hostAssembly = null)
    {
        var assembly = hostAssembly ?? Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var versionInfo = FileVersionInfo.GetVersionInfo(assembly.Location);
        var version = versionInfo.ProductVersion
            ?? versionInfo.FileVersion
            ?? assembly.GetName().Version?.ToString()
            ?? "0.0.0";

        return new AppInfo(
            string.IsNullOrWhiteSpace(versionInfo.ProductName)
                ? "EDetection"
                : versionInfo.ProductName,
            version,
            string.IsNullOrWhiteSpace(versionInfo.FileDescription)
                ? "E-Detection 电气异常分析桌面应用。"
                : versionInfo.FileDescription,
            RuntimeInformation.FrameworkDescription,
            RuntimeInformation.ProcessArchitecture.ToString());
    }

    /// <summary>
    /// Resolves build metadata without loading any OS-specific component.
    /// The published package's release-info.txt wins; assembly metadata and
    /// the local repository cover development builds.
    /// </summary>
    public BuildInfo GetBuildInfo(Assembly? hostAssembly = null, string? baseDirectory = null)
    {
        var assembly = hostAssembly ?? Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var info = GetInfo(assembly);
        var directory = baseDirectory ?? AppContext.BaseDirectory;
        var releaseInfo = ReadReleaseInfo(directory);
        var metadataCommit = ExtractBuildMetadata(info.Version);
        var commit = FirstNonEmpty(
            GetValue(releaseInfo, "GitCommitFull"),
            GetValue(releaseInfo, "GitCommit"),
            metadataCommit,
            TryReadRepositoryCommit(directory));
        var shortCommit = commit.Length > DisplayBuildHashLength
            ? commit[..DisplayBuildHashLength]
            : commit;
        var configuration = FirstNonEmpty(
            GetValue(releaseInfo, "Configuration"),
            assembly.GetCustomAttribute<AssemblyConfigurationAttribute>()?.Configuration);
        var buildDate = FirstNonEmpty(
            GetValue(releaseInfo, "PublishedAt"),
            FormatAssemblyTimestamp(assembly));
        var productVersion = FormatProductVersion(info.Version);
        var displayVersion = commit == Unknown
            ? productVersion
            : $"{productVersion}+{shortCommit}";

        return new BuildInfo(
            productVersion,
            displayVersion,
            commit,
            shortCommit,
            configuration,
            buildDate,
            info.Runtime,
            info.ProcessArchitecture);
    }

    public static IReadOnlyDictionary<string, string> ParseReleaseInfo(string? text)
    {
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(text))
        {
            return values;
        }

        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var separatorIndex = line.IndexOf('=', StringComparison.Ordinal);
            if (separatorIndex <= 0)
            {
                continue;
            }

            var key = line[..separatorIndex].Trim();
            var value = line[(separatorIndex + 1)..].Trim();
            if (key.Length > 0 && value.Length > 0)
            {
                values[key] = value;
            }
        }

        return values;
    }

    private static IReadOnlyDictionary<string, string> ReadReleaseInfo(string directory)
    {
        try
        {
            var path = Path.Combine(directory, ReleaseInfoFileName);
            return File.Exists(path)
                ? ParseReleaseInfo(File.ReadAllText(path))
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or ArgumentException
                                   or NotSupportedException)
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private static string ExtractBuildMetadata(string version)
    {
        var metadataIndex = version.IndexOf('+', StringComparison.Ordinal);
        if (metadataIndex < 0 || metadataIndex == version.Length - 1)
        {
            return Unknown;
        }

        var metadata = version[(metadataIndex + 1)..].Trim();
        return metadata.Length == 0 ? Unknown : metadata;
    }

    private static string FormatAssemblyTimestamp(Assembly assembly)
    {
        try
        {
            var path = assembly.Location;
            return !string.IsNullOrWhiteSpace(path) && File.Exists(path)
                ? File.GetLastWriteTime(path).ToString("yyyy-MM-dd HH:mm")
                : Unknown;
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or ArgumentException
                                   or NotSupportedException)
        {
            return Unknown;
        }
    }

    private static string GetValue(IReadOnlyDictionary<string, string> values, string key) =>
        values.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value)
            ? value
            : Unknown;

    private static string FirstNonEmpty(params string?[] values) =>
        values.FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && value != Unknown) ?? Unknown;

    /// <summary>
    /// Development builds run from a repository checkout, so the commit can be
    /// recovered without shelling out to git.  Published packages return
    /// "未知" here and rely on release-info.txt instead.
    /// </summary>
    private static string TryReadRepositoryCommit(string directory)
    {
        try
        {
            var current = new DirectoryInfo(directory);
            for (var depth = 0; depth < 10 && current is not null; depth++, current = current.Parent)
            {
                var gitPath = Path.Combine(current.FullName, ".git");
                if (!Directory.Exists(gitPath) && !File.Exists(gitPath))
                {
                    continue;
                }

                if (File.Exists(gitPath))
                {
                    var pointer = File.ReadAllText(gitPath).Trim();
                    const string prefix = "gitdir:";
                    if (!pointer.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    {
                        return Unknown;
                    }

                    gitPath = Path.GetFullPath(
                        Path.Combine(current.FullName, pointer[prefix.Length..].Trim()));
                }

                var headPath = Path.Combine(gitPath, "HEAD");
                if (!File.Exists(headPath))
                {
                    return Unknown;
                }

                var head = File.ReadAllText(headPath).Trim();
                const string refPrefix = "ref:";
                if (!head.StartsWith(refPrefix, StringComparison.Ordinal))
                {
                    return IsCommitHash(head) ? head : Unknown;
                }

                var reference = head[refPrefix.Length..].Trim();
                var referencePath = Path.Combine(gitPath, reference.Replace('/', Path.DirectorySeparatorChar));
                if (File.Exists(referencePath))
                {
                    var value = File.ReadAllText(referencePath).Trim();
                    if (IsCommitHash(value))
                    {
                        return value;
                    }
                }

                var packedRefsPath = Path.Combine(gitPath, "packed-refs");
                if (File.Exists(packedRefsPath))
                {
                    foreach (var line in File.ReadLines(packedRefsPath))
                    {
                        if (line.StartsWith('#') || line.StartsWith('^'))
                        {
                            continue;
                        }

                        var separatorIndex = line.IndexOf(' ', StringComparison.Ordinal);
                        if (separatorIndex <= 0)
                        {
                            continue;
                        }

                        var candidate = line[..separatorIndex].Trim();
                        var name = line[(separatorIndex + 1)..].Trim();
                        if (string.Equals(name, reference, StringComparison.Ordinal) && IsCommitHash(candidate))
                        {
                            return candidate;
                        }
                    }
                }

                return Unknown;
            }
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or ArgumentException
                                   or NotSupportedException)
        {
        }

        return Unknown;
    }

    private static bool IsCommitHash(string value) =>
        value.Length is 40 or 64 && value.All(Uri.IsHexDigit);
}
