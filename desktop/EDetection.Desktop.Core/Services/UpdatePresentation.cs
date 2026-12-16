using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Pure formatting helpers for the update surface.  Release notes arrive as
/// GitHub Markdown or pre-rendered HTML; the dialog only shows readable text,
/// so both the manual prompt and the automatic toast share this conversion.
/// </summary>
public static partial class UpdatePresentation
{
    public const int ReleaseNotesLimit = 600;

    private const long Megabyte = 1024L * 1024L;

    public static string FormatInstallerSize(long installerSize)
    {
        if (installerSize <= 0)
        {
            return "未知";
        }

        return installerSize >= Megabyte
            ? string.Create(
                CultureInfo.InvariantCulture,
                $"{installerSize / (double)Megabyte:0.0} MB")
            : string.Create(
                CultureInfo.InvariantCulture,
                $"{installerSize / 1024.0:0.#} KB");
    }

    public static string SummarizeReleaseNotes(string? releaseNotes)
    {
        if (string.IsNullOrWhiteSpace(releaseNotes))
        {
            return "";
        }

        var highlights = releaseNotes.IndexOf("[完整更新日志](", StringComparison.Ordinal);
        var text = HtmlCommentRegex().Replace(highlights > 0 ? releaseNotes[..highlights] : releaseNotes, "");
        text = ScriptStyleRegex().Replace(text, "");
        // Fenced code is release-note implementation detail, not user-facing
        // text.  Remove the whole block before the inline backtick rule runs.
        text = FencedCodeRegex().Replace(text, "\n");
        text = FenceMarkerRegex().Replace(text, "");
        text = ImageRegex().Replace(text, match => match.Groups["alt"].Value);
        text = LinkRegex().Replace(text, match => match.Groups["text"].Value);
        text = BreakTagRegex().Replace(text, "\n");
        // Block-level HTML must become line breaks; stripping tags alone
        // glued adjacent paragraphs and table rows together.
        text = BlockTagRegex().Replace(text, "\n");
        text = TableCellTagRegex().Replace(text, " ");
        text = HtmlTagRegex().Replace(text, "");
        text = WebUtility.HtmlDecode(text);
        text = text.Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n');

        var lines = new List<string>();
        foreach (var rawLine in text.Split('\n'))
        {
            var line = rawLine.Trim();
            line = HorizontalRuleRegex().Replace(line, "");
            line = HeadingRegex().Replace(line, "");
            line = BlockquoteRegex().Replace(line, "");
            line = ListMarkerRegex().Replace(line, "");
            line = TaskListRegex().Replace(line, "");
            line = InlineCodeRegex().Replace(line, "$1");
            line = EmphasisRegex().Replace(line, "");
            if (TableDelimiterRegex().IsMatch(line))
            {
                line = "";
            }
            else if (line.Contains('|'))
            {
                // GitHub Markdown tables use pipes both as delimiters and as
                // content separators.  The prompt is plain text, so a space
                // reads better than a wall of pipes.
                line = line.Replace('|', ' ');
            }

            line = InlineWhitespaceRegex().Replace(line, " ").Trim();
            lines.Add(line);
        }

        var normalized = string.Join("\n", lines);
        normalized = BlankLinesRegex().Replace(normalized, "\n\n").Trim();
        if (normalized.Length <= ReleaseNotesLimit)
        {
            return normalized;
        }

        var truncated = normalized[..(ReleaseNotesLimit - 1)].TrimEnd();
        return $"{truncated}…";
    }

    public static string BuildPromptContent(UpdateCheckResult result, string currentVersion)
    {
        ArgumentNullException.ThrowIfNull(result);

        var published = result.PublishedAt is { } publishedAt
            ? publishedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "未知";
        var notes = SummarizeReleaseNotes(result.ReleaseNotes);
        var lines = new List<string>
        {
            $"当前版本：{currentVersion}",
            $"发布日期：{published}",
            $"安装包大小：{FormatInstallerSize(result.InstallerSize)}",
            "",
            "更新内容：",
            string.IsNullOrWhiteSpace(notes) ? "暂无更新内容摘要。" : notes,
        };

        if (!string.IsNullOrWhiteSpace(result.Notice))
        {
            lines.Add("");
            lines.Add($"提示：{result.Notice.Trim()}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    [GeneratedRegex(@"<!--[\s\S]*?-->")]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex(@"<(script|style)\b[^>]*>[\s\S]*?</\1>", RegexOptions.IgnoreCase)]
    private static partial Regex ScriptStyleRegex();

    [GeneratedRegex(
        @"(?ms)^[ \t]*(?:```|~~~)[^\r\n]*\r?\n.*?^[ \t]*(?:```|~~~)[ \t]*$")]
    private static partial Regex FencedCodeRegex();

    [GeneratedRegex(@"(?m)^[ \t]*(?:```|~~~).*$")]
    private static partial Regex FenceMarkerRegex();

    [GeneratedRegex(
        @"</?(?:p|div|li|ul|ol|tr|table|thead|tbody|tfoot|h[1-6]|blockquote|section|article|header|footer|pre|hr)\b[^>]*>",
        RegexOptions.IgnoreCase)]
    private static partial Regex BlockTagRegex();

    [GeneratedRegex(@"</t[dh]\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex TableCellTagRegex();

    [GeneratedRegex(@"!\[(?<alt>[^\]]*)\]\([^)]*\)")]
    private static partial Regex ImageRegex();

    [GeneratedRegex(@"\[(?<text>[^\]]+)\]\([^)]*\)")]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"<br\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex BreakTagRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();

    [GeneratedRegex(@"^(?:[-*_]\s*){3,}$")]
    private static partial Regex HorizontalRuleRegex();

    [GeneratedRegex(@"^#{1,6}\s*")]
    private static partial Regex HeadingRegex();

    [GeneratedRegex(@"^>\s?")]
    private static partial Regex BlockquoteRegex();

    [GeneratedRegex(@"^\[[ xX]\]\s*")]
    private static partial Regex TaskListRegex();

    [GeneratedRegex(@"^(?:[-*+]|\d+\.)\s+")]
    private static partial Regex ListMarkerRegex();

    [GeneratedRegex(@"`([^`]*)`")]
    private static partial Regex InlineCodeRegex();

    // Emphasis markers only count at word boundaries.  The old pattern
    // removed every underscore, turning snake_case identifiers in release
    // notes into snakecase.
    [GeneratedRegex(
        @"(?<![\p{L}\p{N}])(?:\*\*|__|~~|\*|_)(?=\S)|(?<=\S)(?:\*\*|__|~~|\*|_)(?![\p{L}\p{N}])")]
    private static partial Regex EmphasisRegex();

    // A markdown table separator has at least three dashes per column.  The
    // looser "only pipes, colons, spaces and one dash" check also blanked a
    // real row such as "| -1 | 2 |".
    [GeneratedRegex(
        @"^(?:\s*\|?\s*:?-{3,}:?\s*(?:\|\s*:?-{3,}:?\s*)*\|?\s*|\s*:?-{3,}:?\s*)$")]
    private static partial Regex TableDelimiterRegex();

    [GeneratedRegex(@"[ \t\f\v]+")]
    private static partial Regex InlineWhitespaceRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLinesRegex();
}
