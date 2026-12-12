namespace EDetection.Desktop.Services;

/// <summary>
/// The About diagnostics card shows four health rows.  Settings and backend
/// state still travel in the copied diagnostics, but including them in the
/// attention count made the card say "1 item needs attention" while all four
/// visible rows looked normal.
/// </summary>
public static class DesktopHealthPolicy
{
    private static readonly string[] AttentionTerms =
    [
        "不可用",
        "不支持",
        "关闭",
        "失败",
        "不完整",
        "缺失",
        "异常",
    ];

    public static IReadOnlyList<string> CollectAttention(
        params (string Label, string Value)[] values) =>
        values
            .Where(item => NeedsAttention(item.Value))
            .Select(item => item.Label)
            .ToArray();

    public static bool NeedsAttention(string value) =>
        AttentionTerms.Any(term => value.Contains(term, StringComparison.OrdinalIgnoreCase));

    public static string BuildSummaryText(int attentionCount) =>
        attentionCount == 0
            ? "应用状态正常"
            : $"有 {attentionCount} 项需要检查";
}
