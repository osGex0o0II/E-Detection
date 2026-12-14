using System.Text.RegularExpressions;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Stable grouping key for one physical device.  The workbench detail list and
/// the report device summary must agree on "is this the same device?", and the
/// source file name is the only evidence available for free-form devices.
///
/// Numbered transformers keep their raw id ("1TM1", "1TM2", ...).  Every other
/// device uses its date-stripped file stem plus the relative directory, so:
/// two charging piles in the same folder stay separate ("充电桩A"/"充电桩B"),
/// one unknown cabinet keeps one identity across daily exports
/// ("20260712_高压柜" and "20260713_高压柜" -> "高压柜"), and the display text
/// stays exactly what the backend reported.
/// </summary>
public static partial class DeviceIdentity
{
    public const string UnknownDevice = "未知设备";
    private const string RootLocation = "根目录";
    private const char FieldSeparator = '\u001e';

    public static string Resolve(
        string? sourceFile,
        string? relativePath,
        string? building,
        string? transformer)
    {
        var raw = Normalize(transformer);
        var businessLocation = Normalize(LocationDisplayFormatter.FormatBusinessLocation(
            sourceFile,
            relativePath,
            building,
            transformer));
        if (IsNumberedTransformer(raw))
        {
            return businessLocation.Length == 0
                ? raw
                : $"{businessLocation}{FieldSeparator}{raw}";
        }

        var directory = NormalizeDirectory(relativePath);
        if (directory.Length == 0)
        {
            var fallback = Normalize(building);
            if (!string.Equals(fallback, RootLocation, StringComparison.Ordinal))
            {
                directory = fallback;
            }
        }

        var fileName = LocationDisplayFormatter.FormatFileName(relativePath, sourceFile);
        var stem = ReportDateText.StripDateTokens(Path.GetFileNameWithoutExtension(fileName));
        var device = Normalize(stem);
        if (device.Length == 0)
        {
            device = raw;
        }

        if (device.Length == 0)
        {
            device = UnknownDevice;
        }

        return directory.Length == 0 ? device : $"{directory}{FieldSeparator}{device}";
    }

    public static bool IsNumberedTransformer(string? value) =>
        !string.IsNullOrWhiteSpace(value)
        && NumberedTransformerPattern().IsMatch(value.Trim());

    private static string NormalizeDirectory(string? relativePath)
    {
        var text = (relativePath ?? "").Trim().Replace('\\', '/');
        if (text.Length == 0 || Path.IsPathRooted(text) || text.Contains(':', StringComparison.Ordinal))
        {
            return "";
        }

        var segments = text
            .Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Where(static segment =>
                segment is not "" and not "." and not ".."
                && !string.Equals(segment, RootLocation, StringComparison.Ordinal))
            .ToList();
        if (segments.Count <= 1)
        {
            return "";
        }

        // The last segment is the file name; the identity keeps only its
        // directory.  The display formatter deliberately shortens deep paths,
        // so the identity cannot reuse it without merging distinct folders.
        segments.RemoveAt(segments.Count - 1);
        return Normalize(string.Join('/', segments));
    }

    private static string Normalize(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "" : value.Trim().ToUpperInvariant();

    [GeneratedRegex(@"^\d+TM[A-Z0-9]*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NumberedTransformerPattern();
}
