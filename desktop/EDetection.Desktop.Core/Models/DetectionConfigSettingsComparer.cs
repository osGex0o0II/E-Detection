namespace EDetection.Desktop.Models;

/// <summary>
/// Compares the 17 persisted detector settings field by field.  The dirty flag
/// must not depend on a JSON round-trip: serialization can normalize numbers
/// (for example -0 and 0) and would report a phantom edit.
/// </summary>
public sealed class DetectionConfigSettingsComparer : IEqualityComparer<DetectionConfigSettings>
{
    public static DetectionConfigSettingsComparer Instance { get; } = new();

    public static bool AreEqual(DetectionConfigSettings? left, DetectionConfigSettings? right) =>
        Instance.Equals(left, right);

    public bool Equals(DetectionConfigSettings? left, DetectionConfigSettings? right)
    {
        if (ReferenceEquals(left, right))
        {
            return true;
        }

        if (left is null || right is null)
        {
            return false;
        }

        return DoubleEquals(left.VoltageMinThreshold, right.VoltageMinThreshold)
            && DoubleEquals(left.VoltageMaxThreshold, right.VoltageMaxThreshold)
            && DoubleEquals(left.CurrentMaxThreshold, right.CurrentMaxThreshold)
            && DoubleEquals(left.CurrentUnbalanceMaxThreshold, right.CurrentUnbalanceMaxThreshold)
            && DoubleEquals(left.ActivePowerMinThreshold, right.ActivePowerMinThreshold)
            && DoubleEquals(left.PowerFactorMinThreshold, right.PowerFactorMinThreshold)
            && DoubleEquals(left.TemperatureMinThreshold, right.TemperatureMinThreshold)
            && DoubleEquals(left.TemperatureMaxThreshold, right.TemperatureMaxThreshold)
            && DoubleEquals(left.CurrentActiveMinThreshold, right.CurrentActiveMinThreshold)
            && DoubleEquals(left.FreezeCountThreshold, right.FreezeCountThreshold)
            && DoubleEquals(left.FreezeStdThreshold, right.FreezeStdThreshold)
            && DoubleEquals(left.VoltageImbalanceThreshold, right.VoltageImbalanceThreshold)
            && left.FreezeConstantScope == right.FreezeConstantScope
            && left.CurrentOverloadEnabled == right.CurrentOverloadEnabled
            && left.CurrentUnbalanceEnabled == right.CurrentUnbalanceEnabled
            && left.PowerFactorEnabled == right.PowerFactorEnabled
            && left.DetailOutputEnabled == right.DetailOutputEnabled;
    }

    public int GetHashCode(DetectionConfigSettings settings)
    {
        var hash = new HashCode();
        foreach (var value in EnumerateNumbers(settings))
        {
            hash.Add(Normalize(value));
        }

        hash.Add(settings.FreezeConstantScope);
        hash.Add(settings.CurrentOverloadEnabled);
        hash.Add(settings.CurrentUnbalanceEnabled);
        hash.Add(settings.PowerFactorEnabled);
        hash.Add(settings.DetailOutputEnabled);
        return hash.ToHashCode();
    }

    private static IEnumerable<double> EnumerateNumbers(DetectionConfigSettings settings)
    {
        yield return settings.VoltageMinThreshold;
        yield return settings.VoltageMaxThreshold;
        yield return settings.CurrentMaxThreshold;
        yield return settings.CurrentUnbalanceMaxThreshold;
        yield return settings.ActivePowerMinThreshold;
        yield return settings.PowerFactorMinThreshold;
        yield return settings.TemperatureMinThreshold;
        yield return settings.TemperatureMaxThreshold;
        yield return settings.CurrentActiveMinThreshold;
        yield return settings.FreezeCountThreshold;
        yield return settings.FreezeStdThreshold;
        yield return settings.VoltageImbalanceThreshold;
    }

    /// <summary>
    /// IEEE equality already treats -0 and 0 as equal; NaN is the one value
    /// that must be special-cased so two untouched empty editors stay clean.
    /// </summary>
    private static bool DoubleEquals(double left, double right) =>
        left == right || (double.IsNaN(left) && double.IsNaN(right));

    private static double Normalize(double value) => double.IsNaN(value) ? 0 : value;
}
