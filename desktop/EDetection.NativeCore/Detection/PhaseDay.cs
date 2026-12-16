using EDetection.Domain;

namespace EDetection.NativeCore.Detection;

// One snapshot per source file, shared by all its anomaly rows.
public sealed class PhaseDay
{
    private static readonly string[] Channels = ["Uab", "Ubc", "Uca", "Ia", "Ib", "Ic"];
    private readonly double?[,] _values = new double?[6, 24];
    private PhaseDay(DetectionRuleOptions options)
    {
        VoltageLow = options.VoltageMinThreshold;
        VoltageHigh = options.VoltageMaxThreshold;
        CurrentHigh = options.CurrentOverloadEnabled ? options.CurrentMaxThreshold : null;
    }

    public double VoltageLow { get; }
    public double VoltageHigh { get; }
    public double? CurrentHigh { get; }
    public double? this[int channel, int hour] => _values[channel, hour];
    public bool HasRejectedTimes { get; private set; }

    public static PhaseDay Capture(IEnumerable<(string Time, IReadOnlyDictionary<string, double> Values)> samples,
        DetectionRuleOptions options)
    {
        var result = new PhaseDay(options);
        var seen = new bool[24];
        foreach (var (time, values) in samples)
        {
            if (!HourlySeries.TryHour(time, out var hour))
            {
                result.HasRejectedTimes = true;
                continue;
            }
            if (seen[hour]) result.HasRejectedTimes = true;
            for (int i = 0; i < Channels.Length; i++)
                result._values[i, hour] = !seen[hour] && values.TryGetValue(Channels[i], out var value)
                    && double.IsFinite(value) ? value : null;
            seen[hour] = true;
        }
        return result;
    }
}
