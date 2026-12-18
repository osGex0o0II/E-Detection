using EDetection.Desktop.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

public sealed partial class ReportSummaryComposer
{
    private static readonly (string Name, string Action, string[] Tokens)[] Topics =
    [
        ("设备离线", "核对通信及采集状态", ["设备离线", "通信中断", "通讯中断"]),
        ("高压过流", "复核回路负荷和电流倍率", ["高压过流"]),
        ("电流过大", "复核三相负荷", ["电流过大", "过载"]),
        ("温度越限", "核对温度趋势与测点", ["温度过高", "温度过低", "温度异常"]),
        ("高压过压", "核对电压等级、单位及上限", ["高压过压"]),
        ("高压欠压", "核对电压等级、单位及下限", ["高压欠压"]),
        ("高压数据异常", "复核电压、电流原始读数", ["高压数据异常"]),
        ("疑似 PT 异常", "核对电压测点和倍率", ["PT接线", "PT异常"]),
        ("电压越限", "复核线电压和限值", ["电压过高", "电压过低", "电压异常"]),
        ("电压不平衡", "核对三组电压读数", ["电压不平衡"]),
        ("电流不平衡", "核对各相负荷", ["电流不平衡"]),
        ("传感器故障", "复核传感器读数", ["传感器故障", "传感器失效"]),
        ("数据恒定", "核对停运记录与采集刷新", ["恒定", "冻结"]),
        ("功率因数偏低", "复核同期负荷与无功数据", ["功率因数"]),
        ("反向有功", "核对反送约定和计量方向", ["反向有功", "负有功"]),
        ("有功功率异常", "核对有功读数及计量方向", ["有功功率异常", "CT极性"])
    ];

    public string BuildClipboardText(ReportSummaryContext context)
    {
        var skipped = Math.Max(context.SkippedFiles, context.SensorSkippedRows);
        var valid = context.TotalFiles - skipped;
        var date = ReportDateText.TryExtractLastDate(Path.GetFileName(Path.TrimEndingDirectorySeparator(context.InputDirectory)));
        var heading = date == null ? "电力监测日报" : $"电力监测日报 · {date}";
        if (valid <= 0)
            return heading + Environment.NewLine + (context.TotalFiles == 0
                ? "未找到可检测文件，请核对输入目录。"
                : $"全部 {context.TotalFiles} 份文件均已跳过，无法判定。请核对文件格式和采样时间。");

        var lines = new List<string> { heading };
        var coverage = skipped > 0 ? $"已检测 {valid}/{context.TotalFiles} 份，跳过 {skipped} 份" : $"已检测 {valid} 份";
        var abnormal = context.AnomalyRecords > 0 || context.AnomalyFiles > 0;
        lines.Add(coverage + (abnormal
            ? $"，异常 {context.AnomalyFiles} 份，共 {context.AnomalyRecords} 条记录。"
            : "，已检范围内未触发异常规则。"));

        static string Short(string text) => text.Length <= 30 ? text : text[..29] + "…";
        if (context.HighRiskDevices.Count > 0)
        {
            var names = context.HighRiskDevices.Take(3).Select(d => Short(d.Title));
            lines.Add($"高风险 {context.HighRiskDevices.Count} 台 · " + string.Join("、", names)
                + (context.HighRiskDevices.Count > 3 ? " 等" : ""));
        }

        var notes = context.EvidenceNotes;
        bool Mentions(string value) => notes.Any(n => n.Contains(value, StringComparison.Ordinal));
        var flags = new List<string>();
        if (Mentions("未设置阈值的高压回路")) flags.Add("存在高压回路未设阈值");
        if (context.SensorMissingRows > 0) flags.Add($"传感器缺测或全零 {context.SensorMissingRows} 份");
        if (Mentions("未确认全天覆盖") || Mentions("未进行阈值判断")) flags.Add("采样不完整");
        if (Mentions("回路表头不匹配") || Mentions("高压列组不完整")) flags.Add("高压表头不完整");
        if (Mentions("回路不唯一") || Mentions("重复回路") || Mentions("重名，未参与")) flags.Add("上游比对受限");
        if (Mentions("中位数偏差达到")) flags.Add("同级电压持续偏差");
        if (Mentions("固定比例偏差")) flags.Add("电压比例偏差");

        var found = new HashSet<string>();
        void Include(string? label)
        {
            if (string.IsNullOrWhiteSpace(label)) return;
            foreach (var topic in Topics)
                if (topic.Tokens.Any(token => label.Contains(token, StringComparison.OrdinalIgnoreCase)))
                    found.Add(topic.Name);
        }
        foreach (var row in context.DetailPreview)
        {
            Include(row.IssueType);
            foreach (var label in row.SourceIssueTypes) Include(label);
        }
        foreach (var item in context.TopIssueTypes) Include(item.Name);
        foreach (var device in context.HighRiskDevices) Include(device.MainIssueTypes);
        if (context.SensorOfflineDevices > 0) found.Add("设备离线");
        if (context.SensorFaultRows > 0) found.Add("传感器故障");
        if (notes.Any(n => n.Contains("负有功 ") && n.Contains("反送"))) found.Add("反向有功");
        var selected = Topics.Where(t => found.Contains(t.Name)).ToArray();
        if (selected.Length > 0)
        {
            lines.Add("主要情况 · " + string.Join("、", selected.Take(4).Select(t => t.Name))
                + (selected.Length > 4 ? $"等 {selected.Length} 类" : ""));
            var actions = selected.Take(2).Select(t => t.Action).ToList();
            var reverseNotes = notes.Where(n => n.Contains("负有功 ") && n.Contains("反送")).ToArray();
            if (reverseNotes.Length > 0 && reverseNotes.All(n => n.Contains("允许反送")))
                actions.Remove("核对反送约定和计量方向");
            if (found.Contains("反向有功") && notes.Any(n => n.Contains("负有功 ") && n.Contains("禁止反送")))
            {
                actions.Remove("核对反送约定和计量方向");
                actions.Insert(0, "禁止反送设备出现负有功，核对并网记录和计量方向");
            }
            if (actions.Count > 0)
                lines.Add("复核建议 · " + string.Join("，", actions.Take(2)) + "。");
            else
                lines.Add("档案允许反送，保留方向记录。");
        }
        else if (abnormal) lines.Add("请按异常明细复核原始采样和判定依据。");
        if (flags.Count > 0) lines.Add("需核实 · " + string.Join("、", flags));
        return string.Join(Environment.NewLine, lines);
    }
}
