using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace EDetection.NativeCore.Models;

public sealed class ReportDetailPreview
{
    [JsonPropertyName("building")]
    public string? Building { get; set; }

    [JsonPropertyName("transformer")]
    public string? Transformer { get; set; }

    [JsonPropertyName("relative_path")]
    public string? RelativePath { get; set; }

    [JsonPropertyName("source_file")]
    public string? SourceFile { get; set; }

    [JsonPropertyName("date")]
    public string? Date { get; set; }

    [JsonPropertyName("time")]
    [JsonConverter(typeof(FlexibleStringJsonConverter))]
    public string? Time { get; set; }

    [JsonPropertyName("severity")]
    public string? Severity { get; set; }

    [JsonPropertyName("issue_type")]
    public string? IssueType { get; set; }

    [JsonPropertyName("issue_detail")]
    public string? IssueDetail { get; set; }

    [JsonPropertyName("issue_value")]
    public string? IssueValue { get; set; }

    [JsonPropertyName("recommended_action")]
    public string? RecommendedAction { get; set; }

    [JsonIgnore]
    public string? RuleEvidence { get; set; }

    [JsonIgnore]
    public EDetection.NativeCore.Detection.PhaseDay? PhaseDay { get; set; }

    [JsonIgnore]
    public string? HistoryEvidence { get; set; }

    [JsonIgnore]
    public Dictionary<string, double> ReportValues { get; set; } = [];

    /// <summary>
    /// Complete issue labels from the source row before compact display
    /// truncation (for example "...; +N类").  Never serialized into settings,
    /// reports or clipboard payloads.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> SourceIssueTypes { get; set; } = [];

    /// <summary>
    /// Actual line-voltage/auxiliary columns that triggered 数据恒定 on this
    /// row.  The report highlighter can map the configured scope without
    /// re-deriving which measurements were flat.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> ConstantColumns { get; set; } = [];

    [JsonIgnore]
    public string LocationText =>
        EDetection.NativeCore.Services.LocationDisplayFormatter.FormatBusinessDevice(
            SourceFile,
            RelativePath,
            Building,
            Transformer);

    [JsonIgnore]
    public string TimeText
    {
        get
        {
            // Native rows store the hour cell verbatim ("7"), and files without
            // a date in the name carry the literal "日期未知".  Printing both
            // produced "日期未知 7时" in every row; normalize to "07:00".
            var date = NormalizeDateText(Date);
            var time = NormalizeTimeText(Time);
            var text = string.Join(" ", new[] { date, time }.Where(value => !string.IsNullOrWhiteSpace(value)));
            return string.IsNullOrWhiteSpace(text) ? SourceFile ?? "" : text;
        }
    }

    private static string NormalizeDateText(string? value)
    {
        var text = value?.Trim() ?? "";
        return text is "" or "日期未知" or "-" ? "" : text;
    }

    private static string NormalizeTimeText(string? value) =>
        EDetection.NativeCore.Services.TimeDisplayFormatter.Format(value);

    [JsonIgnore]
    public string IssueText
    {
        get
        {
            var type = IssueType?.Trim() ?? "";
            var detail = IssueDetail?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(detail))
            {
                return type;
            }

            if (string.IsNullOrWhiteSpace(type))
            {
                return detail;
            }

            // With detail output disabled the native backend stores the same
            // compact label in both fields.  A multi-issue row then looked like
            // "数据恒定; CT极性异常 · 数据恒定 | CT极性异常", repeating every
            // segment.  Merge the compact type and detailed items into one label
            // while keeping distinct roots, phases, values and measurement
            // points.  Malformed text falls back to the previous behaviour.
            if (string.Equals(type, detail, StringComparison.Ordinal))
            {
                return type;
            }

            try
            {
                var merged = MergeIssueText(type, detail);
                return string.IsNullOrWhiteSpace(merged) ? BuildLegacyIssueText(type, detail) : merged;
            }
            catch (Exception ex) when (ex is ArgumentException
                                       or FormatException
                                       or InvalidOperationException
                                       or RegexMatchTimeoutException)
            {
                return BuildLegacyIssueText(type, detail);
            }
        }
    }

    private static string BuildLegacyIssueText(string type, string detail)
    {
        if (detail.StartsWith(type, StringComparison.Ordinal))
        {
            return detail;
        }

        return $"{type} · {detail}";
    }

    private static string MergeIssueText(string type, string detail)
    {
        var typeSegments = SplitTopLevel(type);
        var detailGroups = ParseDetailGroups(detail);
        long plusCount = 0;
        var entries = new List<IssueEntry>();
        foreach (var segment in typeSegments)
        {
            var displaySegment = NormalizeIssueDisplay(segment);
            var plus = Regex.Match(displaySegment, @"^\+\s*(\d+)\s*类$", RegexOptions.CultureInvariant);
            if (plus.Success)
            {
                if (int.TryParse(
                        plus.Groups[1].Value,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var added))
                {
                    plusCount = (long)Math.Min(
                        int.MaxValue,
                        (long)plusCount + Math.Max(0, added));
                }

                continue;
            }

            var root = NormalizeIssueRoot(displaySegment);
            if (root.Length == 0)
            {
                continue;
            }

            var phase = GetIssuePhaseToken(displaySegment);
            if (entries.Any(entry => entry.Root == root && entry.Phase == phase))
            {
                continue;
            }

            entries.Add(new IssueEntry(displaySegment, root, phase));
        }

        var residualGroups = new List<ParsedIssueGroup>();
        foreach (var group in detailGroups)
        {
            var matching = entries.Where(entry => entry.Root == group.Root).ToList();
            if (matching.Count == 0)
            {
                residualGroups.Add(group);
                continue;
            }

            var remainingItems = new List<string>();
            foreach (var item in group.Items)
            {
                var itemPhase = GetIssuePhaseToken(item);
                IssueEntry? target = null;
                if (itemPhase.Length > 0)
                {
                    target = matching.FirstOrDefault(entry =>
                        entry.Phase.Length > 0
                        && entry.Phase.Contains(itemPhase, StringComparison.Ordinal));
                    if (target is null && matching.All(static entry => entry.Phase.Length > 0))
                    {
                        remainingItems.Add(item);
                        continue;
                    }
                }

                target ??= matching.FirstOrDefault(static entry => entry.Phase.Length == 0);
                target ??= matching[0];
                AddIssueExtra(target, item, itemPhase);
            }

            if (remainingItems.Count > 0)
            {
                residualGroups.Add(new ParsedIssueGroup(
                    group.DisplayLabel,
                    remainingItems,
                    group.Root,
                    group.Phase));
            }
        }

        var parts = new List<string>();
        foreach (var entry in entries)
        {
            parts.Add(entry.Extras.Count == 0
                ? entry.Display
                : $"{entry.Display}: {string.Join(", ", entry.Extras)}");
        }

        foreach (var group in residualGroups)
        {
            parts.Add(group.Items.Count == 0
                ? group.DisplayLabel
                : $"{group.DisplayLabel}: {string.Join(", ", group.Items)}");
        }

        parts = DeduplicateIssueParts(parts);
        if (plusCount > 0)
        {
            var familyCount = entries
                .Select(static entry => entry.Root)
                .Concat(residualGroups.Select(static group => group.Root))
                .Distinct(StringComparer.Ordinal)
                .Count();
            if (familyCount < entries.Count + plusCount)
            {
                parts.Add($"+{plusCount}类");
            }
        }

        return string.Join(" · ", parts.Where(static part => !string.IsNullOrWhiteSpace(part)));
    }

    private static List<ParsedIssueGroup> ParseDetailGroups(string detail)
    {
        var groups = new List<ParsedIssueGroup>();
        foreach (var segment in SplitTopLevel(detail))
        {
            var separator = FindLabelSeparator(segment);
            var label = separator >= 0 ? segment[..separator].Trim() : segment.Trim();
            var root = NormalizeIssueRoot(label);
            if (root.Length == 0)
            {
                continue;
            }

            var items = separator >= 0
                ? CleanIssueItems(segment[(separator + 1)..], root)
                : [];
            groups.Add(new ParsedIssueGroup(
                NormalizeIssueDisplay(label),
                items,
                root,
                GetIssuePhaseToken(label)));
        }

        return groups;
    }

    private static List<string> CleanIssueItems(string text, string root)
    {
        var items = new List<string>();
        foreach (var raw in text.Split(
                     [',', '，', '、'],
                     StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var item = NormalizeIssueDisplay(raw);
            if (item.Length == 0
                || string.Equals(NormalizeForIssueMatch(item), root, StringComparison.Ordinal)
                || items.Any(existing => string.Equals(
                    NormalizeForIssueMatch(existing),
                    NormalizeForIssueMatch(item),
                    StringComparison.Ordinal)))
            {
                continue;
            }

            items.Add(item);
        }

        return items;
    }

    private static void AddIssueExtra(IssueEntry entry, string item, string itemPhase)
    {
        // A per-phase type such as "A相电压过低" already names the phase; the
        // detail item "A320.0V" only needs to keep its value.
        var value = entry.Phase.Length == 1
                    && string.Equals(itemPhase, entry.Phase, StringComparison.Ordinal)
            ? RemoveLeadingPhase(item)
            : item;
        value = NormalizeIssueDisplay(value);
        if (value.Length == 0
            || entry.Extras.Any(existing => string.Equals(
                NormalizeForIssueMatch(existing),
                NormalizeForIssueMatch(value),
                StringComparison.Ordinal)))
        {
            return;
        }

        entry.Extras.Add(value);
    }

    private static List<string> DeduplicateIssueParts(IEnumerable<string> parts)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts)
        {
            var trimmed = part.Trim();
            if (trimmed.Length == 0 || !seen.Add(NormalizeForIssueMatch(trimmed)))
            {
                continue;
            }

            result.Add(trimmed);
        }

        return result;
    }

    private static IReadOnlyList<string> SplitTopLevel(string text) =>
        text.Split(
            ['|', ';', '；'],
            StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Where(static segment => segment.Length > 0)
        .ToList();

    private static int FindLabelSeparator(string text)
    {
        var depth = 0;
        for (var index = 0; index < text.Length; index++)
        {
            switch (text[index])
            {
                case '(':
                case '（':
                    depth++;
                    break;
                case ')':
                case '）':
                    depth = Math.Max(0, depth - 1);
                    break;
                case ':' when depth == 0:
                case '：' when depth == 0:
                    return index;
            }
        }

        return -1;
    }

    private static string NormalizeIssueRoot(string label)
    {
        var text = label.Normalize(NormalizationForm.FormKC).Trim();
        text = Regex.Replace(text, @"\([^)]*\)", "", RegexOptions.CultureInvariant).Trim();
        text = Regex.Replace(text, @"^[ABC]相", "", RegexOptions.CultureInvariant).Trim();
        var colon = text.IndexOf(':');
        if (colon >= 0)
        {
            text = text[..colon].Trim();
        }

        return NormalizeForIssueMatch(text);
    }

    private static string NormalizeIssueDisplay(string text) =>
        text.Normalize(NormalizationForm.FormKC).Trim();

    private static string NormalizeForIssueMatch(string text) =>
        text.Normalize(NormalizationForm.FormKC).Trim().ToUpperInvariant();

    private static string GetIssuePhaseToken(string text)
    {
        var normalized = text.Normalize(NormalizationForm.FormKC).Trim();
        var match = Regex.Match(normalized, @"^([ABC])相", RegexOptions.CultureInvariant);
        if (match.Success)
        {
            return match.Groups[1].Value;
        }

        match = Regex.Match(
            normalized,
            @"^([ABC])(?=\s|[-+]?\d|偏差)",
            RegexOptions.CultureInvariant);
        if (match.Success)
        {
            return match.Groups[1].Value;
        }

        var parenthesis = Regex.Match(
            normalized,
            @"\(([^)]*)\)",
            RegexOptions.CultureInvariant);
        if (!parenthesis.Success)
        {
            return "";
        }

        return string.Join(
            "/",
            Regex.Matches(parenthesis.Groups[1].Value, "[ABC]", RegexOptions.CultureInvariant)
                .Select(static phase => phase.Value)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal));
    }

    private static string RemoveLeadingPhase(string text) =>
        Regex.Replace(
            text,
            @"^[ABC](?:相)?\s*",
            "",
            RegexOptions.CultureInvariant);

    private sealed class IssueEntry
    {
        public IssueEntry(string display, string root, string phase)
        {
            Display = display;
            Root = root;
            Phase = phase;
        }

        public string Display { get; }

        public string Root { get; }

        public string Phase { get; }

        public List<string> Extras { get; } = [];
    }

    private sealed record ParsedIssueGroup(
        string DisplayLabel,
        List<string> Items,
        string Root,
        string Phase);

    [JsonIgnore]
    public string ValueText => string.IsNullOrWhiteSpace(IssueValue) ? "-" : IssueValue;

    public string ToClipboardText() =>
        string.Join(
            Environment.NewLine,
            $"等级: {Severity ?? ""}",
            $"设备: {LocationText}",
            $"时间: {TimeText}",
            $"异常: {IssueText}",
            $"异常值: {ValueText}",
            $"建议: {RecommendedAction ?? ""}",
            $"来源: {RelativePath ?? SourceFile ?? ""}");

    public bool Matches(string query, string severity, string issueType)
    {
        if (!string.IsNullOrWhiteSpace(severity)
            && !string.Equals(Severity, severity, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(issueType)
            && !string.Equals(IssueType, issueType, StringComparison.CurrentCultureIgnoreCase))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(query))
        {
            return true;
        }

        var haystack = string.Join(
            "\n",
            Building,
            Transformer,
            RelativePath,
            SourceFile,
            Date,
            Time,
            Severity,
            IssueType,
            IssueDetail,
            IssueValue,
            RecommendedAction);
        return haystack.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }
}

internal sealed class FlexibleStringJsonConverter : JsonConverter<string?>
{
    public override string? Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        return reader.TokenType switch
        {
            JsonTokenType.Null => null,
            JsonTokenType.String => reader.GetString(),
            JsonTokenType.Number when reader.TryGetInt64(out var integer) => integer.ToString(CultureInfo.InvariantCulture),
            JsonTokenType.Number when reader.TryGetDouble(out var number) => number.ToString(CultureInfo.InvariantCulture),
            JsonTokenType.True => "true",
            JsonTokenType.False => "false",
            _ => reader.GetString(),
        };
    }

    public override void Write(
        Utf8JsonWriter writer,
        string? value,
        JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteNullValue();
            return;
        }

        writer.WriteStringValue(value);
    }
}
