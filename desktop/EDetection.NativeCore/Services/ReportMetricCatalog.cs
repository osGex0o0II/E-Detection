using System.Globalization;
using System.Text.RegularExpressions;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Shared unit, threshold and evidence rules for the workbook.  A measurement
/// whose real unit is not known is never given an invented unit: it is labelled
/// "源单位" and thresholds that do not exist are written as "—".
/// </summary>
public static partial class ReportMetricCatalog
{
    public const string UnknownValue = "—";
    public const string SourceUnit = "源单位";

    private static readonly string[] PreferredMetricOrder =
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

    public static IReadOnlyList<string> OrderedMetricNames(IEnumerable<string> names)
    {
        var set = names.ToHashSet(StringComparer.Ordinal);
        return PreferredMetricOrder
            .Where(set.Contains)
            .Concat(set.Except(PreferredMetricOrder, StringComparer.Ordinal).Order(StringComparer.Ordinal))
            .ToList();
    }

    public static string ResolveUnit(string? name) =>
        (name ?? "").Trim() switch
        {
            "Uab" or "Ubc" or "Uca" => "V",
            "Ia" or "Ib" or "Ic" => "A",
            "A相温度" or "B相温度" or "C相温度" => "°C",
            "功率因数" => UnknownValue,
            "有功功率" or "无功功率" => SourceUnit,
            _ => SourceUnit,
        };

    public static (double? Lower, double? Upper) ResolveThresholds(
        string? name,
        DetectionRuleOptions rules) =>
        (name ?? "").Trim() switch
        {
            "Uab" or "Ubc" or "Uca" => (rules.VoltageMinThreshold, rules.VoltageMaxThreshold),
            "Ia" or "Ib" or "Ic" => (null, rules.CurrentOverloadEnabled ? rules.CurrentMaxThreshold : null),
            "有功功率" => (rules.ActivePowerMinThreshold, null),
            "功率因数" => (rules.PowerFactorEnabled ? rules.PowerFactorMinThreshold : null, null),
            "A相温度" or "B相温度" or "C相温度" =>
                (rules.TemperatureMinThreshold, rules.TemperatureMaxThreshold),
            _ => (null, null),
        };

    public static string EvaluateVerdict(
        double? minimum,
        double? maximum,
        double? lower,
        double? upper)
    {
        if (minimum is null && maximum is null)
        {
            return UnknownValue;
        }

        var lowerHit = lower.HasValue
                       && minimum.HasValue
                       && minimum.Value < lower.Value;
        var upperHit = upper.HasValue
                       && maximum.HasValue
                       && maximum.Value > upper.Value;
        return lowerHit && upperHit
            ? "超上限/超下限"
            : upperHit
                ? "超上限"
                : lowerHit
                    ? "超下限"
                    : "正常";
    }

    public static ReportMetricSummary? Aggregate(
        IEnumerable<ReportMetricSummary> metrics,
        string sourceFile)
    {
        var items = metrics
            .Where(static metric => !string.IsNullOrWhiteSpace(metric.Name))
            .ToList();
        if (items.Count == 0)
        {
            return null;
        }

        var minimums = items
            .Where(static metric => metric.Minimum.HasValue)
            .Select(static metric => metric.Minimum!.Value)
            .ToList();
        var maximums = items
            .Where(static metric => metric.Maximum.HasValue)
            .Select(static metric => metric.Maximum!.Value)
            .ToList();
        var sampleCount = items.Sum(static metric => metric.SampleCount);
        var weightedAverage = sampleCount > 0
            ? items
                .Where(static metric => metric.Average.HasValue && metric.SampleCount > 0)
                .Sum(static metric => metric.Average!.Value * metric.SampleCount) / sampleCount
            : (double?)null;
        var lower = items.Select(static metric => metric.LowerThreshold).FirstOrDefault(static value => value.HasValue);
        var upper = items.Select(static metric => metric.UpperThreshold).FirstOrDefault(static value => value.HasValue);
        var minimum = minimums.Count > 0 ? minimums.Min() : (double?)null;
        var maximum = maximums.Count > 0 ? maximums.Max() : (double?)null;
        var first = items
            .Select(static metric => metric.FirstTime)
            .Where(static time => !string.IsNullOrWhiteSpace(time))
            .MinBy(TimeSortKey);
        var last = items
            .Select(static metric => metric.LastTime)
            .Where(static time => !string.IsNullOrWhiteSpace(time))
            .MaxBy(TimeSortKey);
        var sources = items
            .Select(static metric => metric.SourceFile)
            .Where(static file => !string.IsNullOrWhiteSpace(file))
            .Append(sourceFile)
            .Where(static file => !string.IsNullOrWhiteSpace(file))
            .Distinct(StringComparer.Ordinal)
            .ToList();
        return new ReportMetricSummary(
            items[0].Name,
            items.Select(static metric => metric.Unit).FirstOrDefault(static unit => !string.IsNullOrWhiteSpace(unit)) ?? UnknownValue,
            minimum,
            weightedAverage,
            maximum,
            sampleCount,
            items.Sum(static metric => metric.InvalidCount),
            items.Sum(static metric => metric.MissingCount),
            items.Sum(static metric => metric.OutOfRangeCount),
            lower,
            upper,
            first ?? "",
            last ?? "",
            EvaluateVerdict(minimum, maximum, lower, upper),
            string.Join("；", sources));
    }

    public static string NormalizeTime(string? value)
    {
        var text = (value ?? "").Trim();
        if (text is "" or "-")
        {
            return "";
        }

        if (text.All(char.IsAsciiDigit)
            && text.Length <= 2
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var hour)
            && hour is >= 0 and <= 23)
        {
            return $"{hour:00}:00";
        }

        var match = TimePattern().Match(text);
        if (match.Success
            && int.TryParse(match.Groups["hour"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedHour)
            && parsedHour is >= 0 and <= 23)
        {
            return $"{parsedHour:00}:{match.Groups["minute"].Value}";
        }

        return text;
    }

    public static string FormatNumber(double? value) =>
        value.HasValue
            ? value.Value.ToString("0.###", CultureInfo.InvariantCulture)
            : UnknownValue;

    public static ReportAnomalyEvidence BuildEvidence(
        ReportDetailPreview detail,
        DetectionRuleOptions rules)
    {
        var issueType = detail.IssueType ?? "";
        var issueDetail = detail.IssueDetail ?? "";
        var issueValue = detail.IssueValue ?? "";

        if (issueType.Contains("设备离线", StringComparison.Ordinal))
        {
            return new ReportAnomalyEvidence(
                ExtractMeasuredText(issueValue, issueDetail),
                UnknownValue,
                UnknownValue,
                UnknownValue,
                "关键电气参数无效比例 > 50%",
                false);
        }

        if (issueType.Contains("PT接线", StringComparison.OrdinalIgnoreCase))
        {
            var actual = ExtractDeviation(issueDetail);
            if (actual.Length == 0)
            {
                actual = ExtractDeviation(issueValue);
            }

            return new ReportAnomalyEvidence(
                actual.Length > 0 ? actual : UnknownValue,
                UnknownValue,
                UnknownValue,
                "%",
                "相电压偏差 > 30%",
                actual.Length > 0);
        }

        if (issueType.Contains("不平衡", StringComparison.Ordinal))
        {
            var currentImbalance = issueType.Contains("电流", StringComparison.Ordinal);
            var values = CollectValues(detail, CurrentImbalanceKeys().ToHashSet(StringComparer.Ordinal));
            if (values.Count == 0)
            {
                values = CollectValues(detail, VoltageKeys().ToHashSet(StringComparer.Ordinal));
            }

            var actual = values.Count > 0
                ? string.Join("；", values.Select(static pair => $"{pair.Key}={FormatNumber(pair.Value)}"))
                : ExtractMeasuredText(issueValue, issueDetail);
            return new ReportAnomalyEvidence(
                actual.Length > 0 ? actual : UnknownValue,
                UnknownValue,
                UnknownValue,
                currentImbalance ? "A" : "V",
                currentImbalance
                    ? $"电流不平衡度 > {rules.CurrentUnbalanceMaxThreshold * 100.0:0.##}%"
                    : $"三相电压偏差 > {rules.VoltageImbalanceThreshold * 100.0:0.##}%",
                actual.Length > 0);
        }

        if (issueType.Contains("冻结", StringComparison.Ordinal)
            || issueType.Contains("恒定", StringComparison.Ordinal))
        {
            return new ReportAnomalyEvidence(
                UnknownValue,
                UnknownValue,
                UnknownValue,
                UnknownValue,
                issueType.Contains("冻结", StringComparison.Ordinal)
                    ? $"连续重复点 ≥ {rules.FreezeCountThreshold} 或标准差 ≤ {rules.FreezeStdThreshold:0.###}"
                    : "核心测点恒定不变",
                false);
        }

        var keys = ResolveMeasurementKeys(issueType).ToList();
        var collected = CollectValues(detail, keys.ToHashSet(StringComparer.Ordinal));
        var unit = ResolveUnit(keys.FirstOrDefault());
        var lower = (double?)null;
        var upper = (double?)null;
        if (keys.Count > 0)
        {
            (lower, upper) = ResolveThresholds(keys[0], rules);
        }

        var actualText = collected.Count > 0
            ? string.Join("；", collected.Select(pair => FormatMeasuredPair(pair.Key, pair.Value, unit)))
            : ExtractMeasuredText(issueValue, issueDetail);
        var basis = BuildThresholdBasis(collected, lower, upper, unit);
        if (basis.Length == 0)
        {
            basis = BuildRuleBasis(issueType, rules);
        }

        return new ReportAnomalyEvidence(
            actualText.Length > 0 ? actualText : UnknownValue,
            FormatBound(lower),
            FormatBound(upper),
            unit,
            basis,
            actualText.Length > 0);
    }

    public static string BuildRuleBasis(string issueType, DetectionRuleOptions rules)
    {
        if (issueType.Contains("CT", StringComparison.OrdinalIgnoreCase)
            || issueType.Contains("极性", StringComparison.Ordinal))
        {
            return "有功功率 < 0（功率方向反向）";
        }

        if (issueType.Contains("有功功率", StringComparison.Ordinal))
        {
            return $"有功功率 < {rules.ActivePowerMinThreshold:0.###}";
        }

        if (issueType.Contains("功率因数", StringComparison.Ordinal))
        {
            return $"功率因数 < {rules.PowerFactorMinThreshold:0.###}";
        }

        if (issueType.Contains("温度", StringComparison.Ordinal)
            || issueType.Contains("传感器", StringComparison.Ordinal))
        {
            return $"温度超出 {rules.TemperatureMinThreshold:0.###}–{rules.TemperatureMaxThreshold:0.###} °C";
        }

        if (issueType.Contains("电流过大", StringComparison.Ordinal)
            || issueType.Contains("电流异常", StringComparison.Ordinal))
        {
            return $"电流 > {rules.CurrentMaxThreshold:0.###} A";
        }

        if (issueType.Contains("电压过低", StringComparison.Ordinal))
        {
            return $"电压 < {rules.VoltageMinThreshold:0.###} V";
        }

        if (issueType.Contains("电压过高", StringComparison.Ordinal))
        {
            return $"电压 > {rules.VoltageMaxThreshold:0.###} V";
        }

        return "规则判定";
    }

    public static string ExtractMeasuredText(string? issueValue, string? issueDetail)
    {
        var text = (issueValue ?? "").Trim();
        if (text.Length > 0 && text != "-")
        {
            return text;
        }

        var detail = (issueDetail ?? "").Trim();
        if (detail.Length == 0)
        {
            return "";
        }

        return detail.Contains('=', StringComparison.Ordinal)
               || detail.Any(char.IsAsciiDigit)
            ? detail
            : "";
    }

    private static string ExtractDeviation(string? text)
    {
        var match = DeviationPattern().Match(text ?? "");
        return match.Success ? $"偏差 {match.Groups["value"].Value}%" : "";
    }

    private static List<KeyValuePair<string, double>> CollectValues(
        ReportDetailPreview detail,
        IReadOnlySet<string> keys)
    {
        var values = new List<KeyValuePair<string, double>>();
        foreach (var name in OrderedMetricNames(keys))
        {
            if (detail.ReportValues.TryGetValue(name, out var value))
            {
                values.Add(new KeyValuePair<string, double>(name, value));
            }
        }

        return values;
    }

    private static IEnumerable<string> ResolveMeasurementKeys(string issueType)
    {
        var phases = PhaseLetters(issueType);
        if (issueType.Contains("电压", StringComparison.Ordinal))
        {
            return VoltageKeys().Where(column => phases.Count == 0 || phases.Contains(PhaseForVoltage(column)));
        }

        if (issueType.Contains("电流", StringComparison.Ordinal))
        {
            return CurrentKeys().Where(column => phases.Count == 0 || phases.Contains(PhaseForCurrent(column)));
        }

        if (issueType.Contains("温度", StringComparison.Ordinal)
            || issueType.Contains("传感器", StringComparison.Ordinal))
        {
            return TemperatureKeys().Where(column => phases.Count == 0 || phases.Contains(column[0].ToString()));
        }

        if (issueType.Contains("有功功率", StringComparison.Ordinal)
            || issueType.Contains("CT", StringComparison.OrdinalIgnoreCase)
            || issueType.Contains("极性", StringComparison.Ordinal))
        {
            return ["有功功率"];
        }

        if (issueType.Contains("功率因数", StringComparison.Ordinal))
        {
            return ["功率因数"];
        }

        if (issueType.Contains("无功功率", StringComparison.Ordinal))
        {
            return ["无功功率"];
        }

        return [];
    }

    private static string BuildThresholdBasis(
        IReadOnlyList<KeyValuePair<string, double>> values,
        double? lower,
        double? upper,
        string unit)
    {
        var hits = new List<string>();
        if (lower.HasValue && values.Any(pair => pair.Value < lower.Value))
        {
            hits.Add("超下限");
        }

        if (upper.HasValue && values.Any(pair => pair.Value > upper.Value))
        {
            hits.Add("超上限");
        }

        if (hits.Count == 0)
        {
            return "";
        }

        var range = lower.HasValue && upper.HasValue
            ? $"{FormatNumber(lower)}–{FormatNumber(upper)} {UnitSuffix(unit)}"
            : lower.HasValue
                ? $"{FormatNumber(lower)} {UnitSuffix(unit)}"
                : $"{FormatNumber(upper)} {UnitSuffix(unit)}";
        return $"{string.Join("/", hits)}（阈值 {range.TrimEnd()}）";
    }

    private static string FormatMeasuredPair(string name, double value, string unit)
    {
        var suffix = UnitSuffix(unit);
        return suffix.Length == 0
            ? $"{name}={FormatNumber(value)}"
            : $"{name}={FormatNumber(value)} {suffix}";
    }

    private static string UnitSuffix(string unit) =>
        unit is UnknownValue or SourceUnit ? "" : unit;

    private static string FormatBound(double? value) => FormatNumber(value);

    private static string TimeSortKey(string time)
    {
        var match = TimePattern().Match(time);
        return match.Success
            ? $"{int.Parse(match.Groups["hour"].Value, CultureInfo.InvariantCulture):00}:{match.Groups["minute"].Value}"
            : time;
    }

    private static HashSet<string> PhaseLetters(string issueType)
    {
        var phases = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in PhasePattern().Matches(issueType))
        {
            foreach (var phase in match.Groups["phase"].Value)
            {
                phases.Add(phase.ToString());
            }
        }

        return phases;
    }

    private static string PhaseForVoltage(string column) =>
        column switch
        {
            "Uab" => "A",
            "Ubc" => "B",
            "Uca" => "C",
            _ => "",
        };

    private static string PhaseForCurrent(string column) =>
        column switch
        {
            "Ia" => "A",
            "Ib" => "B",
            "Ic" => "C",
            _ => "",
        };

    private static IEnumerable<string> VoltageKeys() => ["Uab", "Ubc", "Uca"];

    private static IEnumerable<string> CurrentKeys() => ["Ia", "Ib", "Ic"];

    private static IEnumerable<string> CurrentImbalanceKeys() => CurrentKeys();

    private static IEnumerable<string> TemperatureKeys() => ["A相温度", "B相温度", "C相温度"];

    [GeneratedRegex(
        @"^(?<hour>\d{1,2}):(?<minute>\d{2})(?::\d{2})?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex TimePattern();

    [GeneratedRegex(
        @"(?<phase>[ABC])(?:相|/)",
        RegexOptions.CultureInvariant)]
    private static partial Regex PhasePattern();

    [GeneratedRegex(
        @"偏差\s*(?<value>-?\d+(?:\.\d+)?)\s*%",
        RegexOptions.CultureInvariant)]
    private static partial Regex DeviationPattern();
}

public sealed record ReportAnomalyEvidence(
    string ActualValue,
    string LowerBound,
    string UpperBound,
    string Unit,
    string Basis,
    bool HasActualValue);
