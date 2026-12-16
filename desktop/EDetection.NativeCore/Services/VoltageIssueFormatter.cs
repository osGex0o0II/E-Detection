using EDetection.NativeCore.Detection;
using System.Globalization;
using static EDetection.NativeCore.Services.ReportComposer;

namespace EDetection.NativeCore.Services;

internal static class VoltageIssueFormatter
{
    internal static string CompactDetailedVoltageIssueType(
        string detailType,
        IReadOnlyList<string> phaseTypes,
        NativeRowAnalysis row)
    {
        if (phaseTypes.Count == 1)
        {
            return phaseTypes[0];
        }

        var phases = VoltagePhaseColumns()
            .Where(phaseColumn => phaseTypes.Contains($"{phaseColumn.Phase}{detailType}")
                                  && row.ReportValues.ContainsKey(phaseColumn.Column))
            .Select(static phaseColumn => phaseColumn.Phase[0].ToString())
            .ToList();
        return phases.Count > 0
            ? $"{detailType}({string.Join("/", phases)}相)"
            : detailType;
    }

    internal static bool TryGetCompactDetailedVoltageIssue(string issueType, out string detailType)
    {
        if (issueType.StartsWith("电压过低(", StringComparison.Ordinal)
            || issueType == "电压过低")
        {
            detailType = "电压过低";
            return true;
        }

        if (issueType.StartsWith("电压过高(", StringComparison.Ordinal)
            || issueType == "电压过高")
        {
            detailType = "电压过高";
            return true;
        }

        detailType = "";
        return false;
    }

    internal static string BuildCompactVoltageIssueDetail(string issueType, string detailType, NativeRowAnalysis row)
    {
        var phases = CompactDetailedVoltageIssuePhases(issueType, detailType)
            .ToHashSet(StringComparer.Ordinal);
        var values = VoltagePhaseColumns()
            .Where(phaseColumn => phases.Contains(phaseColumn.Phase)
                                  && row.ReportValues.ContainsKey(phaseColumn.Column))
            .Select(phaseColumn =>
                $"{phaseColumn.Phase}{row.ReportValues[phaseColumn.Column].ToString("F1", CultureInfo.InvariantCulture)}V")
            .ToList();
        return values.Count > 0
            ? $"{detailType}: {string.Join(", ", values)}"
            : detailType;
    }

    internal static string BuildDetailedPtIssueDetail(string issueType, NativeRowAnalysis row)
    {
        var details = new List<string>();
        var ptValues = SplitIssueTypes(issueType)
            .Select(type =>
            {
                if (!TryGetDetailedPtIssue(type, out var compactType, out var detailValue))
                {
                    return "";
                }

                return string.IsNullOrWhiteSpace(detailValue)
                    ? BuildCompactPtDetailValue(compactType, row)
                    : detailValue;
            })
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToList();
        if (ptValues.Count > 0)
        {
            details.Add($"电压疑似PT接线异常: {string.Join(", ", ptValues)}");
        }

        foreach (var detailType in new[] { "电压过低", "电压过高" })
        {
            var phaseValues = SplitIssueTypes(issueType)
                .Where(type => TryGetDetailedVoltageIssue(type, out _, out _, out var voltageDetailType)
                               && voltageDetailType == detailType)
                .Select(type => TryGetDetailedVoltageIssue(type, out var voltageColumn, out var phase, out _)
                                && row.ReportValues.TryGetValue(voltageColumn, out var voltageValue)
                    ? $"{phase}{voltageValue.ToString("F1", CultureInfo.InvariantCulture)}V"
                    : "")
                .Where(static value => !string.IsNullOrWhiteSpace(value))
                .ToList();
            if (phaseValues.Count > 0)
            {
                details.Add($"{detailType}: {string.Join(", ", phaseValues)}");
            }
        }

        return details.Count > 0 ? string.Join(" | ", details) : issueType;
    }

    private static string BuildCompactPtDetailValue(string compactType, NativeRowAnalysis row)
    {
        foreach (var (phase, column) in VoltagePhaseColumns())
        {
            if (compactType != $"{phase}电压疑似PT接线异常"
                || !row.ReportValues.TryGetValue(column, out var value))
            {
                continue;
            }

            var voltageValues = VoltagePhaseColumns()
                .Where(phaseColumn => row.ReportValues.ContainsKey(phaseColumn.Column))
                .Select(phaseColumn => row.ReportValues[phaseColumn.Column])
                .ToList();
            var median = DetectionMath.Median(voltageValues);
            if (median == 0)
            {
                return "";
            }

            var deviation = Math.Abs(value - median) / median * 100.0;
            return $"{phase}偏差{deviation.ToString("F1", CultureInfo.InvariantCulture)}%";
        }

        return "";
    }

    internal static string BuildDetailedImbalanceIssueDetail(string issueType)
    {
        var values = SplitIssueTypes(issueType)
            .Select(static type => TryGetDetailedImbalanceIssue(type, out var compactType, out _) ? compactType : "")
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToList();
        return values.Count > 0
            ? $"电压电压不平衡: {string.Join(", ", values)}"
            : issueType;
    }

    internal static bool TryBuildDetailedImbalanceIssueValue(
        string issueType,
        NativeRowAnalysis row,
        out string issueValue)
    {
        var values = SplitIssueTypes(issueType)
            .Select(type =>
            {
                if (!TryGetDetailedImbalanceIssue(type, out _, out var voltageColumn)
                    || !row.ReportValues.TryGetValue(voltageColumn, out var value))
                {
                    return "";
                }

                return $"{voltageColumn}={value.ToString("F1", CultureInfo.InvariantCulture)}";
            })
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .ToList();
        issueValue = string.Join(", ", values);
        return values.Count > 0;
    }

    private static IReadOnlyList<string> CompactDetailedVoltageIssuePhases(string issueType, string detailType)
    {
        if (issueType == detailType)
        {
            return VoltagePhaseColumns()
                .Select(static phaseColumn => phaseColumn.Phase)
                .ToList();
        }

        if (!issueType.StartsWith($"{detailType}(", StringComparison.Ordinal)
            || !issueType.EndsWith("相)", StringComparison.Ordinal))
        {
            return [];
        }

        var phaseText = issueType.Substring(detailType.Length + 1, issueType.Length - detailType.Length - 3);
        var phaseSet = phaseText
            .Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(static phase => $"{phase}相")
            .ToHashSet(StringComparer.Ordinal);
        return VoltagePhaseColumns()
            .Where(phaseColumn => phaseSet.Contains(phaseColumn.Phase))
            .Select(static phaseColumn => phaseColumn.Phase)
            .ToList();
    }

    internal static bool TryGetDetailedPtIssue(string issueType, out string compactType, out string detailValue)
    {
        foreach (var (phase, _) in VoltagePhaseColumns())
        {
            var prefix = $"{phase}电压疑似PT接线异常(偏差";
            if (issueType.StartsWith(prefix, StringComparison.Ordinal)
                && issueType.EndsWith("%)", StringComparison.Ordinal))
            {
                var percent = issueType.Substring(prefix.Length, issueType.Length - prefix.Length - 2);
                compactType = $"{phase}电压疑似PT接线异常";
                detailValue = $"{phase}偏差{percent}%";
                return true;
            }

            if (issueType == $"{phase}电压疑似PT接线异常")
            {
                compactType = issueType;
                detailValue = "";
                return true;
            }
        }

        compactType = "";
        detailValue = "";
        return false;
    }

    internal static bool TryGetDetailedImbalanceIssue(string issueType, out string compactType, out string voltageColumn)
    {
        foreach (var (phase, column) in VoltagePhaseColumns())
        {
            var compact = $"{phase}电压电压不平衡";
            if (issueType == compact || issueType.StartsWith($"{compact}:", StringComparison.Ordinal))
            {
                compactType = compact;
                voltageColumn = column;
                return true;
            }
        }

        compactType = "";
        voltageColumn = "";
        return false;
    }

    internal static bool TryGetDetailedVoltageIssue(
        string issueType,
        out string voltageColumn,
        out string phase,
        out string detailType)
    {
        foreach (var (prefix, column) in DetectionMath.VoltagePhaseColumns())
        {
            if (issueType == $"{prefix}电压过低")
            {
                voltageColumn = column;
                phase = prefix;
                detailType = "电压过低";
                return true;
            }

            if (issueType == $"{prefix}电压过高")
            {
                voltageColumn = column;
                phase = prefix;
                detailType = "电压过高";
                return true;
            }
        }

        voltageColumn = "";
        phase = "";
        detailType = "";
        return false;
    }

    internal static IReadOnlyList<(string Phase, string Column)> VoltagePhaseColumns() =>
        DetectionMath.VoltagePhaseColumns();
}
