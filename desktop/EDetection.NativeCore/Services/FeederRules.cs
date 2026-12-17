using EDetection.Domain;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

internal static class FeederRules
{
    internal static void Evaluate(DetectionSourceInfo source, string circuit, string time, FeederLimits? limits,
        double? ab, double? bc, double? ca, double? ia, double? ib, double? ic, List<ReportDetailPreview> details)
    {
        void Add(string type, string reason, string value)
        {
            var detail = DetailPreviewFactory.BuildDetailPreview(source.FileName, source.RelativePath,
                source.Location with { Transformer = circuit }, type, reason, "中", value, time, date: source.ReportDate);
            detail.RuleEvidence = reason;
            detail.RecommendedAction = "核对回路档案、互感器倍率和原始采样记录。";
            void Record(string name, double? sample)
            {
                if (sample is >= 0 && double.IsFinite(sample.Value)) detail.ReportValues[name] = sample.Value;
            }
            Record("Uab", ab * 1000);
            Record("Ubc", bc * 1000);
            Record("Uca", ca * 1000);
            Record("Ia", ia);
            Record("Ib", ib);
            Record("Ic", ic);
            details.Add(detail);
        }

        void Check(string phase, double? sample, decimal? min, decimal? max, string unit)
        {
            if (sample is not >= 0) return;
            if (min.HasValue && sample < (double)min)
                Add("高压欠压", $"{phase} 低于下限 {min} {unit}", $"{sample:G6} {unit}");
            if (max.HasValue && sample > (double)max)
                Add(unit == "A" ? "高压过流" : "高压过压", $"{phase} 超过上限 {max} {unit}", $"{sample:G6} {unit}");
        }

        void Deviation(string type, double? a, double? b, double? c, decimal? threshold)
        {
            if (threshold is null || a is not >= 0 || b is not >= 0 || c is not >= 0) return;
            var mean = (a.Value + b.Value + c.Value) / 3;
            if (mean <= 0 || !double.IsFinite(mean)) return;
            var rate = Math.Max(Math.Abs(a.Value - mean),
                Math.Max(Math.Abs(b.Value - mean), Math.Abs(c.Value - mean))) / mean * 100;
            if (rate > (double)threshold + 1e-9)
                Add(type, $"三相最大偏差与均值之比超过 {threshold}%", $"{rate:F2}%");
        }

        var zero = ab == 0 && bc == 0 && ca == 0;
        if (zero && (ia > 0 || ib > 0 || ic > 0))
            Add("高压数据异常", "三组线电压为零但存在电流，未按欠压判定", "0 kV");
        if (limits is null) return;
        if (ab is not >= 0 || bc is not >= 0 || ca is not >= 0 ||
            ia is not >= 0 || ib is not >= 0 || ic is not >= 0)
            Add("高压数据异常", "线电压或电流缺失、无效，相关项不参与判断", "无效采样");
        if (!zero)
        {
            Check("Uab", ab, limits.MinimumKv, limits.MaximumKv, "kV");
            Check("Ubc", bc, limits.MinimumKv, limits.MaximumKv, "kV");
            Check("Uca", ca, limits.MinimumKv, limits.MaximumKv, "kV");
            Deviation("高压电压不平衡", ab, bc, ca, limits.VoltageDeviationPercent);
        }
        Check("Ia", ia, null, limits.MaximumA, "A");
        Check("Ib", ib, null, limits.MaximumA, "A");
        Check("Ic", ic, null, limits.MaximumA, "A");
        Deviation("高压电流不平衡", ia, ib, ic, limits.CurrentDeviationPercent);
    }
}
