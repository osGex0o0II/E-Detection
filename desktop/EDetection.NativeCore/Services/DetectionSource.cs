using System.Text.RegularExpressions;

namespace EDetection.NativeCore.Services;

internal static partial class DetectionSource
{
    private const string UnknownDate = "日期未知";

    internal static string ExtractDateFromFileName(string fileName) =>
        TryExtractLastDate(fileName) ?? UnknownDate;

    // The report prefers the last valid date in the file name, then the date
    // carried by the input root directory, and only then "日期未知".
    // A file may contain several date-like fragments; the last one wins.
    internal static string ExtractReportDate(string fileName, string inputRoot) =>
        TryExtractLastDate(fileName)
        ?? TryExtractLastDate(inputRoot)
        ?? UnknownDate;

    private static string? TryExtractLastDate(string text) =>
        ReportDateText.TryExtractLastDate(text);

    internal static NativeLocation ExtractLocation(string path, string inputRoot)
    {
        var relativePath = Path.GetRelativePath(inputRoot, path);
        var parts = relativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        var building = parts.Length > 1 ? parts[0] : "根目录";
        var fileStem = Path.GetFileNameWithoutExtension(path);
        var match = TransformerRegex().Match(Path.GetFileName(path));
        var transformer = match.Success ? match.Value : fileStem;
        return new NativeLocation(building, transformer);
    }

    [GeneratedRegex("(\\d+TM[a-zA-Z]*\\d*|充电桩)", RegexOptions.CultureInvariant)]
    private static partial Regex TransformerRegex();
}
