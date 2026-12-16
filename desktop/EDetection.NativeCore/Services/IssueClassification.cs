using System.Text.RegularExpressions;
using static EDetection.NativeCore.Services.ReportComposer;

namespace EDetection.NativeCore.Services;

internal static class IssueClassification
{
    internal static bool IsFreezeOnlyType(string type) =>
        type.Contains("数据冻结", StringComparison.Ordinal)
        || type.Contains("数据恒定", StringComparison.Ordinal)
        || type.Contains("传感器缺失", StringComparison.Ordinal)
        || type.Contains("恒定", StringComparison.Ordinal)
        || type.Contains("缺失", StringComparison.Ordinal);

    internal static Dictionary<string, List<string>> GroupIssueTypes(IEnumerable<string> issueTypes)
    {
        var groups = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var issueType in issueTypes)
        {
            var root = Regex.Replace(CleanIssueType(issueType), "[ABC]相", "");
            if (!groups.TryGetValue(root, out var items))
            {
                items = [];
                groups.Add(root, items);
            }

            items.Add(issueType);
        }

        return groups;
    }

    internal static string CleanIssueType(string issueType)
    {
        var clean = Regex.Replace(issueType, "\\([^)]*\\)", "").Trim();
        var colon = clean.IndexOf(':');
        return colon >= 0 ? clean[..colon].Trim() : clean;
    }

    internal static string GetIssuePhase(string issueType) =>
        issueType.StartsWith("A相", StringComparison.Ordinal) ? "A"
        : issueType.StartsWith("B相", StringComparison.Ordinal) ? "B"
        : issueType.StartsWith("C相", StringComparison.Ordinal) ? "C"
        : "";

    internal static int IssueRuleOrder(string issueType) =>
        issueType.Contains("电压", StringComparison.Ordinal) || issueType.Contains("PT接线", StringComparison.Ordinal) ? 0
        : issueType.Contains("电流过大", StringComparison.Ordinal) ? 1
        : issueType.Contains("电流不平衡", StringComparison.Ordinal) ? 2
        : IsFreezeOnlyType(issueType) ? 3
        : issueType.Contains("CT", StringComparison.Ordinal) || issueType.Contains("有功功率", StringComparison.Ordinal) ? 4
        : issueType.Contains("功率因数", StringComparison.Ordinal) ? 5
        : issueType.Contains("温度", StringComparison.Ordinal) ? 6
        : 7;

    private static string SummaryIssueType(string issueType) =>
        issueType.Contains("电压疑似PT接线异常", StringComparison.Ordinal)
            ? "电压疑似PT接线异常"
            : VoltageIssueFormatter.TryGetDetailedImbalanceIssue(issueType, out _, out _)
                ? "电压电压不平衡"
            : VoltageIssueFormatter.TryGetCompactDetailedVoltageIssue(issueType, out var compactDetailType)
                ? compactDetailType
                : VoltageIssueFormatter.TryGetDetailedVoltageIssue(issueType, out _, out _, out var detailType)
                    ? detailType
                    : issueType;
}
