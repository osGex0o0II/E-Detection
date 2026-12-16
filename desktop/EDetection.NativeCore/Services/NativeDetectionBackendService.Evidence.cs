using EDetection.NativeCore.Detection;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService
{
    private static string DescribeRules(IEnumerable<string> issues, NativeDetectionConfig config)
    {
        var labels = string.Join("；", issues);
        bool Has(string name) => labels.Contains(name, StringComparison.Ordinal);
        var rules = new List<string>();
        if (Has("电压异常") || Has("电压过低") || Has("电压过高"))
            rules.Add($"线电压低于 {config.VoltageMinThreshold} V 或高于 {config.VoltageMaxThreshold} V");
        if (Has("电压不平衡"))
            rules.Add($"电压相对均值的绝对偏差率 > {config.VoltageImbalanceThreshold * 100}%");
        if (Has("PT接线异常"))
            rules.Add("一相偏离中位数超过 30%，其余两相均低于 15%");
        if (Has("电流过大")) rules.Add($"电流 > {config.CurrentMaxThreshold} A");
        if (Has("电流不平衡")) rules.Add($"电流极差与均值之比 > {config.CurrentUnbalanceMaxThreshold * 100}%");
        if (Has(PowerDirection.Reverse)) rules.Add("电流有效且有功功率 < 0，需结合光伏及反送许可复核");
        if (Has("有功功率异常")) rules.Add($"电流有效且非负有功功率 < {config.ActivePowerMinThreshold}");
        if (Has("功率因数过低")) rules.Add($"电流有效且功率因数绝对值 < {config.PowerFactorMinThreshold}");
        if (Has("温度")) rules.Add($"温度低于 {config.TemperatureMinThreshold} °C 或高于 {config.TemperatureMaxThreshold} °C");
        if (Has("数据恒定")) rules.Add($"恒定检测配置为 {config.FreezeCountThreshold} 个点，标准差阈值 {config.FreezeStdThreshold}");
        return string.Join(Environment.NewLine, rules);
    }
}
