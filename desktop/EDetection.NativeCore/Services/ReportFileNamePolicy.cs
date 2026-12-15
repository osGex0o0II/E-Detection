using System.Globalization;
using System.Text;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Resolves and validates user-configurable report file names.  Templates use
/// a deliberately small placeholder set and are expanded without string.Format
/// so environment variables, format specifiers and path syntax never expand.
/// </summary>
public static class ReportFileNamePolicy
{
    public const string DefaultTemplate = "电气异常报告_{date}_{time}";
    public const string DefaultReportType = "电气异常报告";
    public const string Extension = ".xlsx";
    public const int MaxTemplateLength = 120;
    public const int MaxBaseNameLength = 100;
    public const int MaxFullPathLength = 259;

    private static readonly HashSet<string> ReservedDeviceNames = new(
        StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "CLOCK$", "CONIN$", "CONOUT$",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string NormalizeOrDefault(string? template) =>
        TryNormalizeTemplate(template, out var normalized, out _)
            ? normalized
            : DefaultTemplate;

    public static bool TryValidateTemplate(string? template, out string? error) =>
        TryResolveTemplate(
            template,
            new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Local),
            // Validate against the longest possible {duration} expansion so a
            // template accepted at startup can never overflow the 100-char
            // base-name limit when a long-running task finishes.
            TimeSpan.MaxValue,
            out _,
            out error);

    public static bool TryResolveTemplate(
        string? template,
        DateTime localNow,
        TimeSpan elapsed,
        out string baseName,
        out string? error,
        string reportType = DefaultReportType)
    {
        baseName = "";
        error = null;

        if (string.IsNullOrWhiteSpace(template))
        {
            error = "报告文件名模板不能为空。";
            return false;
        }

        var raw = template;
        if (!string.Equals(raw, raw.Trim(), StringComparison.Ordinal))
        {
            error = "报告文件名模板不能以空格开头或结尾。";
            return false;
        }

        if (raw.Length > MaxTemplateLength)
        {
            error = $"报告文件名模板不能超过 {MaxTemplateLength} 个字符。";
            return false;
        }

        if (!TryExpand(raw, localNow, elapsed, reportType, out var expanded, out error))
        {
            return false;
        }

        return TryNormalizeBaseName(expanded, out baseName, out error);
    }

    public static string BuildUniquePath(string outputRoot, string baseName)
    {
        if (!TryBuildUniquePath(outputRoot, baseName, out var path, out var error))
        {
            throw new ArgumentException(error ?? "报告文件路径过长。");
        }

        return path;
    }

    public static bool TryBuildUniquePath(
        string outputRoot,
        string baseName,
        out string path,
        out string? error) =>
        TryBuildUniquePath(outputRoot, baseName, PathExists, out path, out error);

    internal static bool TryBuildUniquePath(
        string outputRoot,
        string baseName,
        Func<string, bool> pathExists,
        out string path,
        out string? error)
    {
        ArgumentNullException.ThrowIfNull(pathExists);
        path = "";
        error = null;
        var candidate = Path.Combine(outputRoot, baseName + Extension);
        if (!IsFullPathWithinLimit(candidate))
        {
            error = "报告文件路径过长。";
            return false;
        }

        if (!pathExists(candidate))
        {
            path = candidate;
            return true;
        }

        for (var suffix = 1; suffix <= 99; suffix++)
        {
            candidate = Path.Combine(outputRoot, $"{baseName}_{suffix}{Extension}");
            if (!IsFullPathWithinLimit(candidate))
            {
                continue;
            }

            if (!pathExists(candidate))
            {
                path = candidate;
                return true;
            }
        }

        candidate = Path.Combine(outputRoot, $"{baseName}_{Guid.NewGuid():N}{Extension}");
        if (IsFullPathWithinLimit(candidate) && !pathExists(candidate))
        {
            path = candidate;
            return true;
        }

        error = "报告文件路径过长或没有可用的唯一文件名。";
        return false;
    }

    public static bool IsFullPathWithinLimit(string fullPath) =>
        !string.IsNullOrWhiteSpace(fullPath) && fullPath.Length <= MaxFullPathLength;

    private static bool PathExists(string path) =>
        File.Exists(path) || Directory.Exists(path);

    private static bool TryExpand(
        string template,
        DateTime localNow,
        TimeSpan elapsed,
        string reportType,
        out string expanded,
        out string? error)
    {
        expanded = "";
        error = null;
        var builder = new StringBuilder(template.Length + 16);
        for (var index = 0; index < template.Length; index++)
        {
            var current = template[index];
            if (current == '{' && index + 1 < template.Length && template[index + 1] == '{')
            {
                builder.Append('{');
                index++;
                continue;
            }

            if (current == '}' && index + 1 < template.Length && template[index + 1] == '}')
            {
                builder.Append('}');
                index++;
                continue;
            }

            if (current == '}')
            {
                error = "报告文件名模板存在未配对的 }。";
                return false;
            }

            if (current != '{')
            {
                builder.Append(current);
                continue;
            }

            var closing = template.IndexOf('}', index + 1);
            if (closing < 0)
            {
                error = "报告文件名模板存在未配对的 {。";
                return false;
            }

            var token = template[(index + 1)..closing].Trim();
            if (!TryResolveToken(token, localNow, elapsed, reportType, out var value, out error))
            {
                return false;
            }

            builder.Append(value);
            index = closing;
        }

        expanded = builder.ToString();
        return true;
    }

    private static bool TryResolveToken(
        string token,
        DateTime localNow,
        TimeSpan elapsed,
        string reportType,
        out string value,
        out string? error)
    {
        error = null;
        switch (token.ToLowerInvariant())
        {
            case "report_type":
                value = string.IsNullOrWhiteSpace(reportType) ? DefaultReportType : reportType;
                return true;
            case "date":
                value = localNow.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
                return true;
            case "time":
                value = localNow.ToString("HHmmss", CultureInfo.InvariantCulture);
                return true;
            case "datetime":
                value = localNow.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
                return true;
            case "duration":
                var seconds = elapsed <= TimeSpan.Zero
                    ? 0
                    : (long)Math.Min(Math.Floor(elapsed.TotalSeconds), long.MaxValue / 2.0);
                value = seconds.ToString(CultureInfo.InvariantCulture) + "s";
                return true;
            default:
                value = "";
                error = $"报告文件名模板包含未知占位符 {{{token}}}。";
                return false;
        }
    }

    private static bool TryNormalizeTemplate(
        string? template,
        out string normalized,
        out string? error)
    {
        normalized = "";
        error = null;
        if (string.IsNullOrWhiteSpace(template))
        {
            error = "报告文件名模板不能为空。";
            return false;
        }

        var raw = template;
        if (!string.Equals(raw, raw.Trim(), StringComparison.Ordinal))
        {
            error = "报告文件名模板不能以空格开头或结尾。";
            return false;
        }

        if (raw.Length > MaxTemplateLength)
        {
            error = $"报告文件名模板不能超过 {MaxTemplateLength} 个字符。";
            return false;
        }

        // Validate the raw template as well so an invalid fixed prefix is
        // rejected even before a date is expanded.
        if (!TryExpand(
                raw,
                new DateTime(2026, 12, 31, 23, 59, 59, DateTimeKind.Local),
                TimeSpan.MaxValue,
                DefaultReportType,
                out var expanded,
                out error)
            || !TryNormalizeBaseName(expanded, out _, out error))
        {
            return false;
        }

        normalized = raw;
        return true;
    }

    private static bool TryNormalizeBaseName(string value, out string baseName, out string? error)
    {
        baseName = "";
        error = null;

        if (string.IsNullOrEmpty(value))
        {
            error = "报告文件名不能为空。";
            return false;
        }

        if (!string.Equals(value, value.Trim(), StringComparison.Ordinal))
        {
            error = "报告文件名不能以空格开头或结尾。";
            return false;
        }

        var normalized = value;
        while (normalized.EndsWith(Extension, StringComparison.OrdinalIgnoreCase))
        {
            normalized = normalized[..^Extension.Length];
        }

        if (normalized.Length == 0)
        {
            error = "报告文件名不能只有扩展名。";
            return false;
        }

        if (normalized.Length > MaxBaseNameLength)
        {
            error = $"报告文件名不能超过 {MaxBaseNameLength} 个字符。";
            return false;
        }

        if (normalized is "." or ".."
            || normalized.StartsWith('.')
            || normalized.EndsWith('.')
            || normalized.EndsWith(' ')
            || normalized.StartsWith(' '))
        {
            error = "报告文件名不能以点开头或结尾，也不能只包含点。";
            return false;
        }

        if (normalized.Contains("..", StringComparison.Ordinal))
        {
            error = "报告文件名不能包含路径穿越片段。";
            return false;
        }

        if (normalized[0] is '=' or '+' or '-' or '@')
        {
            error = "报告文件名不能以 = + - @ 开头。";
            return false;
        }

        foreach (var rune in normalized.EnumerateRunes())
        {
            var scalar = rune.Value;
            if (Rune.IsControl(rune) || IsFormatCharacter(rune))
            {
                error = "报告文件名不能包含控制字符或格式字符。";
                return false;
            }

            if (scalar is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|'
                || scalar < 32)
            {
                error = "报告文件名包含 Windows 不允许的字符。";
                return false;
            }

            if (scalar is 0xFFFD or 0xFEFF)
            {
                error = "报告文件名包含不可见字符。";
                return false;
            }
        }

        if (!IsValidSurrogatePairs(normalized))
        {
            error = "报告文件名包含无效的 Unicode 字符。";
            return false;
        }

        var devicePart = normalized.Split('.')[0];
        if (ReservedDeviceNames.Contains(devicePart))
        {
            error = "报告文件名不能使用 Windows 保留设备名。";
            return false;
        }

        if (Path.IsPathRooted(normalized)
            || !string.Equals(Path.GetFileName(normalized), normalized, StringComparison.Ordinal))
        {
            error = "报告文件名不能包含目录或路径。";
            return false;
        }

        baseName = normalized;
        return true;
    }

    private static bool IsFormatCharacter(Rune rune) =>
        Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format
            or UnicodeCategory.Control
            or UnicodeCategory.LineSeparator
            or UnicodeCategory.ParagraphSeparator
            or UnicodeCategory.Surrogate;

    private static bool IsValidSurrogatePairs(string text)
    {
        for (var index = 0; index < text.Length; index++)
        {
            var current = text[index];
            if (char.IsHighSurrogate(current))
            {
                if (index + 1 >= text.Length || !char.IsLowSurrogate(text[index + 1]))
                {
                    return false;
                }

                index++;
            }
            else if (char.IsLowSurrogate(current))
            {
                return false;
            }
        }

        return true;
    }
}
