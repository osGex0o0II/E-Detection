using System.Globalization;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

internal static partial class ReportComposer
{
    internal static readonly string[] ReportValueColumns =
    [
        "Uab",
        "Ubc",
        "Uca",
        "Ia",
        "Ib",
        "Ic",
        "有功功率",
        "无功功率",
        "功率因数",
        "A相温度",
        "B相温度",
        "C相温度",
    ];

    internal static ReportDocument Compose(DetectionBackendEvent summary, string generatedAt,
        Func<IReadOnlyList<IReadOnlyList<object?>>> sensors,
        Func<IReadOnlyList<IReadOnlyList<object?>>> configuration, CancellationToken token, Statistics? statistics = null)
    {
        var details = summary.FullDetails ?? throw new InvalidDataException("报告缺少完整明细。");
        var totals = statistics ?? Summarize(details, token);
        return new(
            Overview: new(() => BuildOverviewRows(summary, generatedAt)),
            Details: new(() => BuildDetailRows(details, token), (row, column) => DetailRole(details[row], column)),
            Devices: new(() => BuildDeviceRows(totals.Devices, token)),
            Statistics: new(() => BuildIssueRows(details, token, totals.Issues)),
            Sensors: new(sensors),
            Configuration: new(configuration));
    }

    private static ReportCellRole DetailRole(ReportDetailPreview detail, int column)
    {
        var index = column - 10;
        if (index >= 0 && index < ReportValueColumns.Length && IsAffectedReportColumn(detail, ReportValueColumns[index]))
        {
            return ReportCellRole.Affected;
        }
        return detail.Severity switch
        {
            "高" => ReportCellRole.High,
            "中" => ReportCellRole.Medium,
            "低" => ReportCellRole.Low,
            _ => ReportCellRole.Default,
        };
    }

    internal static IReadOnlyList<IReadOnlyList<object?>> BuildOverviewRows(
        DetectionBackendEvent summary,
        string generatedAt)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "指标", "值" },
            new object?[] { "输入目录", LocationDisplayFormatter.FormatRoot(summary.InputDirectory) },
            new object?[] { "输出目录", LocationDisplayFormatter.FormatRoot(summary.OutputDirectory) },
            new object?[] { "文件总数", summary.TotalFiles },
            new object?[] { "已处理文件", summary.ProcessedFiles },
            new object?[] { "正常文件", summary.NormalFiles },
            new object?[] { "异常文件", summary.AnomalyFiles },
            new object?[] { "异常记录", summary.AnomalyRecords },
            new object?[] { "跳过文件", summary.SkippedFiles },
            new object?[] { "生成时间", generatedAt },
            Array.Empty<object?>(),
            new object?[] { "高风险设备", "异常记录数" },
        };

        foreach (var device in summary.HighRiskDevices ?? [])
        {
            rows.Add(new object?[] { FormatHighRiskDevice(device), device.AnomalyRecords });
        }

        foreach (var note in summary.EvidenceNotes)
        {
            rows.Add(new object?[] { "数据核对", note });
        }
        return rows;
    }

    private static bool IsAffectedReportColumn(ReportDetailPreview detail, string column)
    {
        if (!detail.ReportValues.ContainsKey(column)) return false;

        bool Has(string token)
        {
            if (detail.IssueType?.Contains(token, StringComparison.Ordinal) == true ||
                detail.IssueDetail?.Contains(token, StringComparison.Ordinal) == true) return true;
            for (var i = 0; i < detail.SourceIssueTypes.Count; i++)
                if (detail.SourceIssueTypes[i].Contains(token, StringComparison.Ordinal)) return true;
            return false;
        }

        var affected = column switch
        {
            "Uab" or "Ubc" or "Uca" => Has("电压") || Has("PT"),
            "Ia" or "Ib" or "Ic" => Has("电流") || Has("CT") || Has("有功"),
            "有功功率" => Has("CT") || Has("有功"),
            "功率因数" => Has("功率因数"),
            "A相温度" or "B相温度" or "C相温度" => Has("温度") || Has("传感器"),
            _ => false
        };
        if (affected || Has("冻结")) return true;
        if (Has("恒定"))
        {
            // The detector records the exact columns that were flat.  Fall back
            // to the default line-voltage scope for historical previews that
            // predate that field.
            return detail.ConstantColumns.Count > 0
                ? detail.ConstantColumns.Contains(column, StringComparer.Ordinal)
                : column is "Uab" or "Ubc" or "Uca";
        }

        return false;
    }

    private static string FormatHighRiskDevice(ReportDeviceSummary device)
    {
        var location = NormalizeReportLocation(device.BusinessLocation);
        if (string.IsNullOrWhiteSpace(device.BusinessLocation))
        {
            location = NormalizeReportLocation(device.Building);
        }

        var display = LocationDisplayFormatter.FormatDevice(device.Transformer);
        var text = location.Length == 0 ? display : $"{location} / {display}";
        var path = NormalizeReportLocation(device.DevicePath);
        if (location.Length > 0
            && path.Length > 0
            && !string.Equals(path, location, StringComparison.Ordinal)
            && !string.Equals(path, display, StringComparison.Ordinal))
        {
            text = $"{text} ({path})";
        }

        return text;
    }

    private static string NormalizeReportLocation(string? value)
    {
        var text = (value ?? "").Trim();
        return string.Equals(text, RootLocation, StringComparison.Ordinal) ? "" : text;
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildDetailRows(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>(details.Count + 1)
        {
            new object?[] { "建筑", "相对路径", "变压器", "来源文件", "日期", "时间", "严重等级", "异常类型", "异常详情", "异常值" }
                .Concat(ReportValueColumns.Cast<object?>())
                .Append("建议处置")
                .ToArray(),
        };
        foreach (var detail in details)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = new object?[rows[0].Count];
            row[0] = DetailBusinessLocation(detail);
            row[1] = DetailDevicePath(detail);
            row[2] = detail.Transformer;
            row[3] = detail.SourceFile;
            row[4] = detail.Date;
            row[5] = TimeDisplayFormatter.Format(detail.Time);
            row[6] = detail.Severity;
            row[7] = detail.IssueType;
            row[8] = detail.IssueDetail;
            row[9] = detail.IssueValue;
            for (var i = 0; i < ReportValueColumns.Length; i++)
                if (detail.ReportValues.TryGetValue(ReportValueColumns[i], out var value)) row[10 + i] = value;
            row[^1] = detail.RecommendedAction;
            rows.Add(row);
        }

        return rows;
    }

    internal static IReadOnlyList<IReadOnlyList<object?>> BuildDeviceRows(
        IReadOnlyList<NativeDeviceGroup> groups,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "建筑", "设备路径", "变压器", "异常记录数", "主要异常类型", "首次异常时间", "末次异常时间", "最高严重等级", "建议优先级" },
        };
        foreach (var group in groups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var device = group.Summary;
            rows.Add(new object?[]
            {
                device.Building,
                device.DevicePath,
                device.Transformer,
                device.AnomalyRecords,
                device.MainIssueTypes,
                FirstDetailTime(group.Details),
                LastDetailTime(group.Details),
                device.HighestSeverity,
                device.Priority,
            });
        }

        return rows;
    }

    internal static IReadOnlyList<IReadOnlyList<object?>> BuildIssueRows(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken, IReadOnlyList<ReportIssueType>? issues = null)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "统计维度", "名称", "数量" },
        };
        foreach (var issue in issues ?? BuildIssueTypeStatistics(details))
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(new object?[] { "异常类型", issue.Name, issue.Count });
        }

        foreach (var group in details
                     .GroupBy(DetailBusinessLocation)
                     .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(new object?[] { "建筑", group.Key, group.Count() });
        }

        foreach (var group in details
                     .GroupBy(static detail => DeviceIdentity.Resolve(detail.SourceFile, detail.RelativePath, detail.Building, detail.Transformer))
                     .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var first = group.First();
            var label = $"{DetailBusinessLocation(first)} / {first.Transformer ?? first.SourceFile}";
            var category = first.SourceFile?.Contains("高压", StringComparison.Ordinal) == true ? "高压回路" : "变压器";
            rows.Add(new object?[] { category, label, group.Count() });
        }

        return rows;
    }

}
