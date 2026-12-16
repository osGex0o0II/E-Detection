using System.Globalization;
using static EDetection.NativeCore.Services.ReportComposer;

namespace EDetection.NativeCore.Services;

internal static class IssueValues
{
    private static readonly IReadOnlyDictionary<string, string> PhaseMap =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Uab"] = "A相电压",
            ["Ubc"] = "B相电压",
            ["Uca"] = "C相电压",
            ["Ia"] = "A相电流",
            ["Ib"] = "B相电流",
            ["Ic"] = "C相电流",
            ["A相温度"] = "A相温度",
            ["B相温度"] = "B相温度",
            ["C相温度"] = "C相温度",
        };

    internal static string BuildCompactIssueValue(IReadOnlyList<string> issueTypes, NativeRowAnalysis row) =>
        string.Join(
            ", ",
            ReportValueColumns
                .Where(column => row.ReportValues.ContainsKey(column)
                    && issueTypes.Any(type => type.Contains(column, StringComparison.Ordinal)
                        || (PhaseMap.TryGetValue(column, out var phase) && type.Contains(phase, StringComparison.Ordinal))))
                .Select(column => $"{column}={row.ReportValues[column].ToString("F1", CultureInfo.InvariantCulture)}")
                .Take(8));

    internal static string BuildRowIssueDetail(string issueType, NativeRowAnalysis row) =>
        issueType.Contains("电压疑似PT接线异常", StringComparison.Ordinal)
            ? VoltageIssueFormatter.BuildDetailedPtIssueDetail(issueType, row)
            : VoltageIssueFormatter.TryGetDetailedImbalanceIssue(issueType, out _, out _)
            ? VoltageIssueFormatter.BuildDetailedImbalanceIssueDetail(issueType)
            : VoltageIssueFormatter.TryGetCompactDetailedVoltageIssue(issueType, out var compactDetailType)
            ? VoltageIssueFormatter.BuildCompactVoltageIssueDetail(issueType, compactDetailType, row)
            : VoltageIssueFormatter.TryGetDetailedVoltageIssue(issueType, out var voltageColumn, out var phase, out var detailType)
            && row.ReportValues.TryGetValue(voltageColumn, out var voltageValue)
            ? $"{detailType}: {phase}{voltageValue.ToString("F1", CultureInfo.InvariantCulture)}V"
            : issueType;

    internal static string BuildIssueValue(string issueType, NativeRowAnalysis row)
    {
        if (issueType.Contains("PT接线异常", StringComparison.Ordinal))
        {
            return "";
        }

        if (VoltageIssueFormatter.TryBuildDetailedImbalanceIssueValue(issueType, row, out var imbalanceValue))
        {
            return imbalanceValue;
        }

        if (VoltageIssueFormatter.TryGetDetailedVoltageIssue(issueType, out _, out _, out _)
            || VoltageIssueFormatter.TryGetCompactDetailedVoltageIssue(issueType, out _))
        {
            return "";
        }

        return string.Join(
            ", ",
            ReportValueColumns
                .Where(column => row.ReportValues.ContainsKey(column)
                    && (issueType.Contains(column, StringComparison.Ordinal)
                        || (PhaseMap.TryGetValue(column, out var phase)
                            && issueType.Contains(phase, StringComparison.Ordinal))))
                .Select(column => $"{column}={row.ReportValues[column].ToString("F1", CultureInfo.InvariantCulture)}"));
    }
}
