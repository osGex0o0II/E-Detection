using EDetection.Domain;

namespace EDetection.NativeCore.Services;

internal sealed record FeederDay(string Group, string Circuit, string Date, int Hours, int Abnormal,
    int Issues, FeederLimits? Limits, string Source, bool Complete = true)
{
    internal static IReadOnlyList<IReadOnlyList<object?>> Rows(List<FeederDay> days, CancellationToken token)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object[] { "设备路径", "回路", "日期", "采样小时", "异常小时", "异常条数", "异常小时占比 (%)",
                "较上次变化 (百分点)", "日报单位", "下限 (kV)", "上限 (kV)", "电流上限 (A)", "电压不平衡 (%)", "电流不平衡 (%)", "来源" }
        };
        foreach (var group in days.GroupBy(x => DeviceProfiles.FeederKey(x.Group, x.Circuit), StringComparer.OrdinalIgnoreCase)
                     .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase))
        {
            double? previous = null;
            FeederLimits? priorLimits = null;
            foreach (var date in group.GroupBy(x => x.Date).OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                token.ThrowIfCancellationRequested();
                var comparable = date.Count() == 1 && ReportDateText.TryParse(date.Key, out _);
                foreach (var day in date)
                {
                    var limits = day.Limits;
                    var rate = 100d * day.Abnormal / day.Hours;
                    rows.Add(new object?[] { day.Group, day.Circuit, day.Date, day.Hours, day.Abnormal, day.Issues,
                        Math.Round(rate, 2), comparable && previous.HasValue && limits == priorLimits
                            ? Math.Round(rate - previous.Value, 2) : null,
                        limits?.InputInVolts == true ? "V" : "kV", limits?.MinimumKv, limits?.MaximumKv, limits?.MaximumA,
                        limits?.VoltageDeviationPercent, limits?.CurrentDeviationPercent, day.Source });
                    previous = comparable ? rate : null;
                    priorLimits = limits;
                }
            }
        }
        return rows;
    }
}
