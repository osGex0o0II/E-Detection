using System.Text.RegularExpressions;
using static EDetection.NativeCore.Services.ReportComposer;

namespace EDetection.NativeCore.Services;

internal static class IssueSummary
{
    internal static string BuildCompactIssueType(IReadOnlyList<string> issueTypes)
    {
        var groups = IssueClassification.GroupIssueTypes(issueTypes);
        var result = new List<string>();
        foreach (var group in groups.OrderByDescending(static group => group.Value.Count))
        {
            var root = group.Key;
            var items = group.Value;
            if (items.Count == 1)
            {
                result.Add(IssueClassification.CleanIssueType(items[0]));
                continue;
            }

            var phases = items
                .Select(IssueClassification.GetIssuePhase)
                .Where(static phase => !string.IsNullOrWhiteSpace(phase))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();
            result.Add(phases.Count > 0 ? $"{root}({string.Join("/", phases)}相)" : root);
        }

        return result.Count <= 3
            ? string.Join("; ", result)
            : string.Join("; ", result.Take(3).Append($"+{result.Count - 3}类"));
    }

    internal static string BuildCompactIssueDetail(IReadOnlyList<string> issueTypes)
    {
        var result = new List<string>();
        foreach (var group in IssueClassification.GroupIssueTypes(issueTypes))
        {
            var items = group.Value;
            var parts = items.Select(item =>
            {
                var phase = IssueClassification.GetIssuePhase(item);
                var parenthesis = Regex.Match(item, "\\(([^)]*)\\)");
                if (!string.IsNullOrWhiteSpace(phase) && parenthesis.Success)
                {
                    return $"{phase}{parenthesis.Groups[1].Value}";
                }

                if (parenthesis.Success)
                {
                    return parenthesis.Groups[1].Value;
                }

                return IssueClassification.CleanIssueType(item);
            }).ToList();

            // With detail_output disabled the row pipeline appends the same
            // generic label once per overloaded phase, so the compact detail
            // used to read "电流过大: 电流过大, 电流过大".  A part that only
            // repeats its group root (or another identical part) carries no
            // extra information; distinct phases/values are kept.
            var cleanedParts = parts
                .Select(static part => part.Trim())
                .Where(static part => !string.IsNullOrWhiteSpace(part))
                .Where(part => !string.Equals(
                    part,
                    group.Key,
                    StringComparison.CurrentCultureIgnoreCase))
                .Distinct(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (cleanedParts.Count == 0)
            {
                result.Add(group.Key);
                continue;
            }

            result.Add(cleanedParts.Count == 1 && string.IsNullOrWhiteSpace(IssueClassification.GetIssuePhase(cleanedParts[0]))
                ? cleanedParts[0]
                : $"{group.Key}: {string.Join(", ", cleanedParts)}");
        }

        return string.Join(" | ", result);
    }

    // These two helpers preserve the established structured-detail and
    // summary sequence. It is tempting
    // to summarize the already-compacted type labels, which loses the original
    // long-standing behaviour for a row containing multiple issue families:
    // its structured detail uses " | ", which remains one summary token.
    internal static string BuildStructuredIssueDetail(IEnumerable<string> issueTypes)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var issueType in issueTypes)
        {
            var root = Regex.Replace(IssueClassification.CleanIssueType(issueType), "[ABC]相", "").Trim();
            if (!groups.TryGetValue(root, out var items))
            {
                items = [];
                groups.Add(root, items);
            }

            items.Add(issueType);
        }

        var result = new List<string>();
        foreach (var (root, items) in groups)
        {
            var parts = new List<string>();
            foreach (var item in items)
            {
                var phase = IssueClassification.GetIssuePhase(item);
                var parenthesis = Regex.Match(item, "\\(([^)]*)\\)");
                if (!string.IsNullOrWhiteSpace(phase) && parenthesis.Success)
                {
                    parts.Add($"{phase}相{parenthesis.Groups[1].Value}");
                }
                else if (parenthesis.Success)
                {
                    parts.Add(parenthesis.Groups[1].Value);
                }
                else
                {
                    parts.Add(IssueClassification.CleanIssueType(item));
                }
            }

            result.Add(parts.Count == 1 && !Regex.IsMatch(parts[0], "[ABC]相")
                ? parts[0]
                : $"{root}: {string.Join(", ", parts)}");
        }

        return string.Join(" | ", result);
    }

    internal static string BuildFileAnomalyTypes(IEnumerable<string> structuredDetails)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var detail in structuredDetails)
        {
            // The summary pipeline splits on semicolons only: a structured
            // "A | B" detail deliberately remains one summary token.
            foreach (var part in detail.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            {
                var clean = IssueClassification.CleanIssueType(part);
                var root = Regex.Replace(clean, "[ABC]相", "").Trim();
                if (!groups.TryGetValue(root, out var items))
                {
                    items = [];
                    groups.Add(root, items);
                }

                items.Add(part);
            }
        }

        var result = new List<string>();
        foreach (var (root, items) in groups.OrderByDescending(static pair => pair.Value.Count))
        {
            if (items.Count == 1)
            {
                result.Add(IssueClassification.CleanIssueType(items[0]));
                continue;
            }

            var phases = items
                .Select(IssueClassification.GetIssuePhase)
                .Where(static phase => !string.IsNullOrWhiteSpace(phase))
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToList();
            result.Add(phases.Count > 0 ? $"{root}({string.Join("/", phases)}相)" : root);
        }

        return result.Count <= 3
            ? string.Join("; ", result)
            : string.Join("; ", result.Take(3).Append($"+{result.Count - 3}类"));
    }
}
