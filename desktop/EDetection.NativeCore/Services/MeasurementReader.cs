using EDetection.Domain;

namespace EDetection.NativeCore.Services;

internal static class MeasurementReader
{
    // Column uniqueness and record width have been checked before this point.
    // Each numeric cell is parsed once, with the same quality decision for every consumer.
    internal static void ReadMeasurements(
        Dictionary<string, double> values,
        IReadOnlyList<string> cells,
        List<MeasurementColumn> groups,
        Dictionary<string, int> invalidCounts,
        Dictionary<string, NativeSensorColumnState> sensorStates)
    {
        values.Clear();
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
    }
}
