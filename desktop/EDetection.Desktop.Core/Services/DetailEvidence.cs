using System.Text;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

public static class DetailEvidence
{
    public static string Format(DetailRangeGroup group)
    {
        var text = new StringBuilder().AppendLine(group.Device).AppendLine(group.TimeRangeText);
        foreach (var source in group.Details.GroupBy(d => (d.RelativePath, d.SourceFile, d.HistoryEvidence, d.RuleEvidence)))
        {
            var row = source.First();
            text.AppendLine().AppendLine(row.RelativePath ?? row.SourceFile ?? "来源未记录");
            text.AppendLine(row.RuleEvidence is { Length: > 0 } rule ? rule : "未保存判定阈值");
            text.AppendLine($"设备历史 · {row.HistoryEvidence ?? "暂无可比记录"}");
            if (!string.IsNullOrWhiteSpace(row.RecommendedAction)) text.AppendLine(row.RecommendedAction);
            foreach (var detail in source)
            {
                text.AppendLine().AppendLine($"{detail.TimeText}  {detail.IssueText}");
                if (detail.ReportValues.Count > 0)
                    text.AppendLine(string.Join("   ", detail.ReportValues.Select(p => $"{p.Key} = {p.Value}")));
                else if (!string.IsNullOrWhiteSpace(detail.IssueValue)) text.AppendLine(detail.IssueValue);
                else text.AppendLine("无逐点采样快照");
            }
        }
        return text.ToString().TrimEnd();
    }
}
