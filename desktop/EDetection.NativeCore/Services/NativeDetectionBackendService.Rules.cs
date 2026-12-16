using EDetection.Domain;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private static bool IsFreezeOnlyType(string type) =>
        type.Contains("数据冻结", StringComparison.Ordinal)
        || type.Contains("数据恒定", StringComparison.Ordinal)
        || type.Contains("传感器缺失", StringComparison.Ordinal)
        || type.Contains("恒定", StringComparison.Ordinal)
        || type.Contains("缺失", StringComparison.Ordinal);

    // Column uniqueness and record width have been checked before this point.
    // Each numeric cell is parsed once, with the same quality decision for every consumer.
    private static Dictionary<string, double> ReadMeasurements(
        IReadOnlyList<string> cells,
        IReadOnlyList<MeasurementColumn> groups,
        Dictionary<string, int> invalidCounts,
        Dictionary<string, NativeSensorColumnState> sensorStates)
    {
        var values = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var key = group.Name;
            var (quality, value) = TelemetryCsv.Measurement(key, cells[group.Index]);
            if (quality == MeasurementQuality.Valid)
            {
                values.Add(key, value);
            }
            else if (invalidCounts.ContainsKey(key))
            {
                invalidCounts[key]++;
            }

            if (sensorStates.TryGetValue(key, out var state))
            {
                state.HasObservedCell = true;
                if (quality == MeasurementQuality.SensorFault)
                {
                    state.FaultCount++;
                }
                state.HasNonZeroValidValue |= quality == MeasurementQuality.Valid && Math.Abs(value) > 0.000_001;
            }
        }
        return values;
    }
}
