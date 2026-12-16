using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Text;
using System.Text.Json;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private const string UnknownDate = "日期未知";

    private static ReportDetailPreview BuildDetailPreview(
        string fileName,
        string relativePath,
        NativeLocation location,
        string issueType,
        string issueDetail,
        string severity,
        string issueValue,
        string? time = null,
        IReadOnlyDictionary<string, double>? reportValues = null,
        string? date = null) =>
        new()
        {
            Building = location.Building,
            Transformer = location.Transformer,
            RelativePath = relativePath,
            SourceFile = fileName,
            Date = date ?? ExtractDateFromFileName(fileName),
            Time = time,
            Severity = severity,
            IssueType = issueType,
            IssueDetail = issueDetail,
            IssueValue = issueValue,
            RecommendedAction = RecommendedActionForIssueType(issueType),
            ReportValues = reportValues is null
                ? []
                : reportValues.ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal),
        };

    private static string SeverityForIssueType(string issueType)
    {
        if (issueType.Contains("设备离线", StringComparison.Ordinal)
            || issueType.Contains("PT接线异常", StringComparison.Ordinal)
            || issueType.Contains("CT", StringComparison.Ordinal)
            || issueType.Contains("CT极性异常", StringComparison.Ordinal))
        {
            return "高";
        }

        return IsFreezeOnlyType(issueType) ? "低" : "中";
    }

    private static string RecommendedActionForIssueType(string issueType)
    {
        if (issueType.Contains("PT接线异常", StringComparison.Ordinal))
        {
            return "优先检查 PT 二次接线、端子松动和采样通道配置。";
        }

        if (issueType.Contains(EDetection.NativeCore.Detection.PowerDirection.Reverse, StringComparison.Ordinal))
        {
            return "核对并网电源、反送约定及上下游计量方向，负有功本身不能确定接线故障。";
        }

        if (issueType.Contains("CT极性异常", StringComparison.Ordinal))
        {
            return "检查 CT 二次侧极性、功率方向和接线相序。";
        }

        if (issueType.Contains("设备离线", StringComparison.Ordinal))
        {
            return "核查设备通信、电源状态和采集网关在线状态。";
        }

        if (issueType.Contains("电压", StringComparison.Ordinal))
        {
            return "复核电压采样、负载状态和对应回路运行方式。";
        }

        if (issueType.Contains("电流", StringComparison.Ordinal))
        {
            return "检查负载分配、三相平衡和额定容量匹配情况。";
        }

        if (issueType.Contains("功率因数", StringComparison.Ordinal))
        {
            return "检查无功补偿、负载性质和功率因数采样配置。";
        }

        if (issueType.Contains("温度", StringComparison.Ordinal))
        {
            return "检查柜内散热、负载水平和温度传感器安装状态。";
        }

        if (issueType.Contains("数据冻结", StringComparison.Ordinal)
            || issueType.Contains("数据恒定", StringComparison.Ordinal))
        {
            return "优先排查采集链路、网关缓存和测点刷新周期。";
        }

        if (issueType.Contains("传感器", StringComparison.Ordinal))
        {
            return "核查传感器配置、接线和量程映射。";
        }

        return "结合现场运行方式复核该时段数据。";
    }

    private static string BuildSensorStatusReason(
        bool isOffline,
        IReadOnlyList<NativeSensorFault> sensorFaults,
        IReadOnlyList<string> sensorMissing)
    {
        var reasons = new List<string>();
        if (isOffline)
        {
            reasons.Add("关键电气参数离线值超过50%");
        }

        if (sensorFaults.Count > 0)
        {
            reasons.Add($"传感器故障: {string.Join("；", sensorFaults.Select(static fault => $"{fault.Name}({fault.Count})"))}");
        }

        if (sensorMissing.Count > 0)
        {
            reasons.Add($"读数缺失或全零: {string.Join("；", sensorMissing)}");
        }

        return string.Join("；", reasons);
    }

    private static string BuildSensorFaultSummaryType(NativeSensorFault fault) =>
        $"传感器故障({fault.Name})";

    private static string BuildSensorFaultIssueType(NativeSensorFault fault) =>
        $"传感器故障({fault.Name}:2867.2°C,共{fault.Count}点)";

    private static string ExtractDateFromFileName(string fileName) =>
        TryExtractLastDate(fileName) ?? UnknownDate;

    // The report prefers the last valid date in the file name, then the date
    // carried by the input root directory, and only then "日期未知".
    // A file may contain several date-like fragments; the last one wins.
    private static string ExtractReportDate(string fileName, string inputRoot) =>
        TryExtractLastDate(fileName)
        ?? TryExtractLastDate(inputRoot)
        ?? UnknownDate;

    private static string? TryExtractLastDate(string text) =>
        ReportDateText.TryExtractLastDate(text);

    private static NativeLocation ExtractLocation(string path, string inputRoot)
    {
        var relativePath = Path.GetRelativePath(inputRoot, path);
        var parts = relativePath
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);
        var building = parts.Length > 1 ? parts[0] : "根目录";
        var fileStem = Path.GetFileNameWithoutExtension(path);
        var match = TransformerRegex().Match(Path.GetFileName(path));
        var transformer = match.Success ? match.Value : fileStem;
        return new NativeLocation(building, transformer);
    }

    [GeneratedRegex("(\\d+TM[a-zA-Z]*\\d*|充电桩)", RegexOptions.CultureInvariant)]
    private static partial Regex TransformerRegex();
}
