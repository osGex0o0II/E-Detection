using System.Globalization;
using System.Text.RegularExpressions;

namespace EDetection.NativeCore.Services;

/// <summary>
/// One date vocabulary for the source file names and the detail rows.  Field
/// exports use "yyyy-MM-dd", "yyyyMMdd", "yyyy_MM_dd", "yyyy/M/d",
/// "yyyy.MM.dd" and "yyyy年M月d日"; the report must order and format them the
/// same way.  Text that cannot be parsed stays unknown instead of being
/// invented.
/// </summary>
public static partial class ReportDateText
{
    public const string Unknown = "日期未知";

    public static bool TryParse(string? value, out DateTime date)
    {
        date = default;
        var text = (value ?? "").Trim();
        if (text is "" or Unknown or "-")
        {
            return false;
        }

        if (TryParseSeparated(text, out date))
        {
            return true;
        }

        if (text.Length == 8
            && text.All(char.IsAsciiDigit)
            && DateTime.TryParseExact(
                text,
                "yyyyMMdd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out date))
        {
            return true;
        }

        return TryParseChinese(text, out date);
    }

    /// <summary>
    /// Formats the last valid date-like token in a file name as yyyy-MM-dd.
    /// A file may contain several fragments; the last valid one wins.
    /// </summary>
    public static string? TryExtractLastDate(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var matches = DateTokenPattern().Matches(text);
        for (var index = matches.Count - 1; index >= 0; index--)
        {
            if (TryParse(matches[index].Value, out var parsed))
            {
                return parsed.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            }
        }

        return null;
    }

    /// <summary>
    /// Removes date tokens from a file stem so one device keeps one identity
    /// across daily exports ("20260712_高压柜" and "20260713_高压柜").
    /// </summary>
    public static string StripDateTokens(string? value) => StripDateTokens(value, true);

    public static string StripDateTokens(string? value, bool normalizeSeparators)
    {
        var text = (value ?? "").Trim();
        if (text.Length == 0)
        {
            return "";
        }

        text = DateTokenPattern().Replace(
            text,
            match => TryParse(match.Value, out _) ? " " : match.Value);
        if (normalizeSeparators) text = SeparatorRunPattern().Replace(text, "_");
        return text.Trim(' ', '_', '.', '-', '—', '·');
    }

    private static bool TryParseSeparated(string text, out DateTime date)
    {
        date = default;
        var match = SeparatedDatePattern().Match(text);
        return match.Success
               && TryBuildDate(
                   match.Groups["year"].Value,
                   match.Groups["month"].Value,
                   match.Groups["day"].Value,
                   out date);
    }

    private static bool TryParseChinese(string text, out DateTime date)
    {
        date = default;
        var match = ChineseDatePattern().Match(text);
        return match.Success
               && TryBuildDate(
                   match.Groups["year"].Value,
                   match.Groups["month"].Value,
                   match.Groups["day"].Value,
                   out date);
    }

    private static bool TryBuildDate(
        string yearText,
        string monthText,
        string dayText,
        out DateTime date)
    {
        date = default;
        if (!int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
            || !int.TryParse(monthText, NumberStyles.None, CultureInfo.InvariantCulture, out var month)
            || !int.TryParse(dayText, NumberStyles.None, CultureInfo.InvariantCulture, out var day)
            || year is < 1 or > 9999
            || month is < 1 or > 12
            || day < 1
            || day > DateTime.DaysInMonth(year, month))
        {
            return false;
        }

        date = new DateTime(year, month, day);
        return true;
    }

    [GeneratedRegex(
        @"^(?<year>\d{4})(?<sep>[-_/.])(?<month>\d{1,2})\k<sep>(?<day>\d{1,2})$",
        RegexOptions.CultureInvariant)]
    private static partial Regex SeparatedDatePattern();

    [GeneratedRegex(
        @"^(?<year>\d{4})年(?<month>\d{1,2})月(?<day>\d{1,2})日$",
        RegexOptions.CultureInvariant)]
    private static partial Regex ChineseDatePattern();

    [GeneratedRegex(
        @"(?<!\d)(?:\d{4}(?:[-_/.]\d{1,2}){2}|\d{8}|\d{4}年\d{1,2}月\d{1,2}日)(?!\d)",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateTokenPattern();

    [GeneratedRegex(@"[ \t_\-—·.、,，:：]+", RegexOptions.CultureInvariant)]
    private static partial Regex SeparatorRunPattern();
}
