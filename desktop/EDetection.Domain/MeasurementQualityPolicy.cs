#nullable enable
namespace EDetection.Domain;

public enum MeasurementQuality { Valid, Missing, Invalid, SensorFault }

public static class MeasurementQualityPolicy
{
    public static MeasurementQuality Classify(string column, bool parsed, double value)
    {
        if (!parsed || !double.IsFinite(value))
        {
            return MeasurementQuality.Missing;
        }
        if (column is "功率因数" or "有功功率" or "无功功率")
        {
            return column == "功率因数" && Math.Abs(value) > 1
                ? MeasurementQuality.Invalid : MeasurementQuality.Valid;
        }
        if (value < 0 && column is "Uab" or "Ubc" or "Uca" or "Ia" or "Ib" or "Ic")
            return MeasurementQuality.Invalid;
        if (Math.Abs(value - 2867.2) < 0.000_001)
        {
            return column.EndsWith("温度", StringComparison.Ordinal)
                ? MeasurementQuality.SensorFault : MeasurementQuality.Invalid;
        }
        return Math.Abs(value + 1) < 0.000_001 ? MeasurementQuality.Invalid : MeasurementQuality.Valid;
    }
}
