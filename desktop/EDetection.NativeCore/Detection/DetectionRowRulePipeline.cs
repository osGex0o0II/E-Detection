using System.Globalization;

namespace EDetection.NativeCore.Detection;

/// <summary>
/// Ordered row-level rule pipeline. The order is part of the detection
/// contract: voltage, current, active power, power factor, temperature.
/// </summary>
public sealed class DetectionRowRulePipeline
{
    private static readonly IDetectionRowRule[] DefaultRules =
    [
        new VoltageAnomalyRule(),
        new CurrentAnomalyRule(),
        new ActivePowerAnomalyRule(),
        new PowerFactorAnomalyRule(),
        new TemperatureAnomalyRule(),
    ];

    private readonly IDetectionRowRule[] _rules;

    public DetectionRowRulePipeline(IEnumerable<IDetectionRowRule>? rules = null)
    {
        _rules = (rules ?? DefaultRules).ToArray();
    }

    public static DetectionRowRulePipeline Default { get; } = new();

    public IReadOnlyList<string> Evaluate(
        DetectionRowContext context,
        DetectionRuleOptions options)
    {
        var issueTypes = new List<string>();
        foreach (var rule in _rules)
        {
            rule.Evaluate(context, options, issueTypes);
        }

        return issueTypes;
    }
}

public sealed class VoltageAnomalyRule : IDetectionRowRule
{
    public void Evaluate(
        DetectionRowContext context,
        DetectionRuleOptions options,
        ICollection<string> issueTypes)
    {
        var values = context.VoltageValues;
        if (values.Count == 0)
        {
            return;
        }

        // A row with a missing phase is not an all-off row. The data model
        // comparison yields False for NaN, so only rows where every discovered
        // voltage column has a numeric value may suppress voltage anomalies.
        var allOff = context.VoltageColumnCount >= 2
            && values.Count == context.VoltageColumnCount;
        Span<double> phases = stackalloc double[3];
        var sum = 0d;
        var index = 0;
        foreach (var value in values.Values)
        {
            allOff &= value < 1.0;
            sum += value;
            if (values.Count == 3) phases[index++] = value;
        }
        var mean = sum / values.Count;
        var active = mean > 30.0;
        var hasPtAnomaly = false;

        if (values.Count == 3 && active && !allOff)
        {
            phases.Sort();
            var median = phases[1];
            if (median != 0)
            {
                foreach (var (name, value) in values)
                {
                    var deviation = Math.Abs(value - median) / median;
                    if (EDetection.Domain.RatioBoundary.Compare(deviation, 0.30) <= 0) continue;
                    var otherDeviation = values
                        .Where(pair => pair.Key != name)
                        .Select(pair => Math.Abs(pair.Value - median) / median)
                        .DefaultIfEmpty(0)
                        .Max();
                    if (EDetection.Domain.RatioBoundary.Compare(otherDeviation, 0.15) < 0)
                    {
                        hasPtAnomaly = true;
                        if (options.DetailOutputEnabled)
                        {
                            var phase = DetectionMath.PhaseForVoltageColumn(name);
                            issueTypes.Add(
                                $"{phase}电压疑似PT接线异常(偏差{(deviation * 100.0).ToString("F1", CultureInfo.InvariantCulture)}%)");
                        }
                        else
                        {
                            issueTypes.Add("疑似PT接线异常");
                        }

                        break;
                    }
                }
            }
        }

        if (values.Count >= 2 && active && !allOff && !hasPtAnomaly && mean != 0)
        {
            foreach (var (name, value) in values)
            {
                var deviation = Math.Abs(value - mean) / mean;
                if (EDetection.Domain.RatioBoundary.Compare(deviation, options.VoltageImbalanceThreshold) <= 0) continue;
                if (!options.DetailOutputEnabled)
                {
                    issueTypes.Add("相电压不平衡");
                    break;
                }

                var phase = DetectionMath.PhaseForVoltageColumn(name);
                issueTypes.Add(
                    $"{phase}电压电压不平衡:{value.ToString("F1", CultureInfo.InvariantCulture)}:偏差{deviation.ToString("F3", CultureInfo.InvariantCulture)}");
            }
        }

        if (!allOff)
        {
            if (options.DetailOutputEnabled)
            {
                foreach (var (phase, column) in DetectionMath.VoltagePhaseColumns())
                {
                    if (!values.TryGetValue(column, out var value))
                    {
                        continue;
                    }

                    if (value < options.VoltageMinThreshold)
                    {
                        issueTypes.Add($"{phase}电压过低");
                    }
                    else if (value > options.VoltageMaxThreshold)
                    {
                        issueTypes.Add($"{phase}电压过高");
                    }
                }
            }
            else
            {
                foreach (var value in values.Values)
                {
                    if (value < options.VoltageMinThreshold || value > options.VoltageMaxThreshold)
                        issueTypes.Add("电压异常");
                }
            }
        }
    }
}

public sealed class CurrentAnomalyRule : IDetectionRowRule
{
    public void Evaluate(
        DetectionRowContext context,
        DetectionRuleOptions options,
        ICollection<string> issueTypes)
    {
        var values = context.CurrentValues;
        if (values.Count == 0)
        {
            return;
        }

        if (!DetectionMath.IsCurrentActive(values, options)) return;
        if (options.CurrentOverloadEnabled)
        {
            // Preserve one label per overloaded phase in both output modes.
            foreach (var (name, value) in values)
            {
                if (value > options.CurrentMaxThreshold)
                    issueTypes.Add(options.DetailOutputEnabled ? $"{DetectionMath.PhaseForCurrentColumn(name)}电流过大" : "电流过大");
            }
        }

        if (options.CurrentUnbalanceEnabled && values.Count >= 2)
        {
            var mean = values.Values.Average();
            if (mean != 0)
            {
                var unbalance = (values.Values.Max() - values.Values.Min()) / mean;
                if (EDetection.Domain.RatioBoundary.Compare(unbalance, options.CurrentUnbalanceMaxThreshold) > 0)
                {
                    issueTypes.Add("电流不平衡");
                }
            }
        }
    }
}

public sealed class ActivePowerAnomalyRule : IDetectionRowRule
{
    public void Evaluate(
        DetectionRowContext context,
        DetectionRuleOptions options,
        ICollection<string> issueTypes)
    {
        if (!context.ActivePowerValues.TryGetValue("有功功率", out var activePower)
            || !DetectionMath.IsCurrentActive(context.CurrentValues, options))
        {
            return;
        }

        if (activePower < 0)
        {
            issueTypes.Add(PowerDirection.Reverse);
            return;
        }

        if (activePower < options.ActivePowerMinThreshold)
        {
            issueTypes.Add("有功功率异常");
        }
    }
}

public sealed class PowerFactorAnomalyRule : IDetectionRowRule
{
    public void Evaluate(
        DetectionRowContext context,
        DetectionRuleOptions options,
        ICollection<string> issueTypes)
    {
        if (!options.PowerFactorEnabled
            || !context.PowerFactorValues.TryGetValue("功率因数", out var powerFactor)
            || !DetectionMath.IsCurrentActive(context.CurrentValues, options))
        {
            return;
        }

        if (Math.Abs(powerFactor) < options.PowerFactorMinThreshold)
        {
            issueTypes.Add("功率因数过低");
        }
    }
}

public sealed class TemperatureAnomalyRule : IDetectionRowRule
{
    public void Evaluate(
        DetectionRowContext context,
        DetectionRuleOptions options,
        ICollection<string> issueTypes)
    {
        var temperatureValues = context.TemperatureValues;
        if (temperatureValues.Count == 0)
        {
            return;
        }

        foreach (var (name, value) in temperatureValues)
        {
            if (value < options.TemperatureMinThreshold || value > options.TemperatureMaxThreshold)
                issueTypes.Add(options.DetailOutputEnabled
                    ? $"{name}{(value < options.TemperatureMinThreshold ? "过低" : "过高")}"
                    : "温度异常");
        }
    }
}
