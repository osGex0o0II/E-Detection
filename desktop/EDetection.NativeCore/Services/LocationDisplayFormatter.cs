using System.IO;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Human-readable location text shared by the workbench and, later, the Excel
/// report generator.  The UI must never print a drive, a UNC prefix, a
/// traversal segment or the native "根目录" placeholder.  Locations are built
/// from the input folder's leaf name, at most two relative subdirectory
/// segments and the raw device id.
/// </summary>
public static class LocationDisplayFormatter
{
    public const string TopLevelSuffix = "（顶层）";
    public const string UnknownRoot = "输入目录";
    public const string UnknownDevice = "未知设备";
    private const string NativeRootMarker = "根目录";
    private const int DefaultDirectoryDepth = 2;

    /// <summary>Leaf name of the selected input directory.</summary>
    public static string FormatRoot(string? inputDirectory)
    {
        var leaf = LastSegment(inputDirectory);
        return leaf.Length == 0 ? UnknownRoot : leaf;
    }

    /// <summary>
    /// Relative subdirectory of one source file.  The native backend reports
    /// "根目录" for files directly under the input root; that marker is treated
    /// as no subdirectory.  At most <paramref name="maxSegments"/> leading
    /// segments are kept so a deep tree cannot dominate the row.
    /// </summary>
    public static string FormatRelativeDirectory(
        string? relativePath,
        string? fallbackDirectory = null,
        int maxSegments = DefaultDirectoryDepth)
    {
        var relative = (relativePath ?? "").Trim();
        var segments = Path.IsPathRooted(relative)
            ? []
            : DirectorySegments(relative, treatLastAsFile: true);
        if (segments.Count == 0)
        {
            segments = DirectorySegments(fallbackDirectory, treatLastAsFile: false);
        }

        if (segments.Count == 0)
        {
            return "";
        }

        var depth = Math.Max(1, maxSegments);
        return string.Join("/", segments.Take(depth));
    }

    /// <summary>
    /// Raw device id first.  A friendly alias is added only when a caller
    /// supplies one explicitly, e.g. "4号变压器（1TM4）".
    /// </summary>
    public static string FormatDevice(string? rawId, string? alias = null)
    {
        var raw = SanitizeToken(rawId);
        var friendly = SanitizeToken(alias);
        if (raw.Length == 0)
        {
            return friendly.Length == 0 ? UnknownDevice : friendly;
        }

        return friendly.Length == 0 || string.Equals(friendly, raw, StringComparison.Ordinal)
            ? raw
            : $"{friendly}（{raw}）";
    }

    /// <summary>
    /// Complete relative location.  A top-level file reads
    /// "电力监控系统临时文件夹（顶层） · 1TM4"; a subfolder file reads
    /// "数据中心/1号配电房 · 1TM4" (the input leaf is "数据中心").
    /// </summary>
    public static string FormatLocation(
        string? inputDirectory,
        string? relativePath,
        string? deviceRawId,
        string? fallbackDirectory = null,
        string? deviceAlias = null,
        int maxSegments = DefaultDirectoryDepth)
    {
        var root = FormatRoot(inputDirectory);
        var directory = FormatRelativeDirectory(relativePath, fallbackDirectory, maxSegments);
        var device = FormatDevice(deviceRawId, deviceAlias);
        return directory.Length == 0
            ? $"{root}{TopLevelSuffix} · {device}"
            : $"{root}/{directory} · {device}";
    }

    /// <summary>File name only; relative paths stay relative.</summary>
    public static string FormatFileName(string? relativePath, string? fallbackName = null)
    {
        var name = LastSegment(relativePath);
        if (name.Length > 0)
        {
            return name;
        }

        return LastSegment(fallbackName);
    }

    private static string LastSegment(string? value)
    {
        var segments = AllSegments(value);
        return segments.Count == 0 ? "" : segments[^1];
    }

    private static List<string> DirectorySegments(string? value, bool treatLastAsFile)
    {
        var segments = AllSegments(value);
        if (segments.Count == 0)
        {
            return [];
        }

        // The last segment of a relative path is the file name.  A fallback
        // directory value contains directories only.
        var directoryCount = treatLastAsFile ? segments.Count - 1 : segments.Count;
        return segments
            .Take(directoryCount)
            .Where(static segment => !string.Equals(segment, NativeRootMarker, StringComparison.Ordinal))
            .ToList();
    }

    private static List<string> AllSegments(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return [];
        }

        return value
            .Trim()
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(static segment =>
                segment is not "" and not "." and not ".."
                && !segment.StartsWith('$')
                && !IsDriveOrUncToken(segment))
            .ToList();
    }

    private static bool IsDriveOrUncToken(string segment) =>
        (segment.Length == 2 && char.IsAsciiLetter(segment[0]) && segment[1] == ':')
        || segment.Contains(':', StringComparison.Ordinal);

    private static string SanitizeToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "";
        }

        var segments = AllSegments(value);
        return segments.Count == 0 ? "" : segments[^1].Trim();
    }
}
