using System.Globalization;
using System.Text.Json;

namespace EDetection.NativeCore.Services;

public static class DetectionConfigSchema
{
    public const string VoltageMinThresholdKey = "V_MIN_THRESHOLD";
    public const string VoltageMaxThresholdKey = "V_MAX_THRESHOLD";
    public const string CurrentMaxThresholdKey = "I_MAX_THRESHOLD";
    public const string CurrentUnbalanceMaxThresholdKey = "I_UNBALANCE_MAX_THRESHOLD";
    public const string ActivePowerMinThresholdKey = "P_ACTIVE_MIN_THRESHOLD";
    public const string PowerFactorMinThresholdKey = "PF_MIN_THRESHOLD";
    public const string TemperatureMinThresholdKey = "T_MIN_THRESHOLD";
    public const string TemperatureMaxThresholdKey = "T_MAX_THRESHOLD";
    public const string CurrentActiveMinThresholdKey = "I_MIN_ACTIVE_THRESHOLD";
    public const string FreezeCountThresholdKey = "FREEZE_COUNT_THRESHOLD";
    public const string FreezeStdThresholdKey = "FREEZE_STD_THRESHOLD";
    public const string FreezeConstantScopeKey = "FREEZE_CONSTANT_SCOPE";
    public const string VoltageImbalanceThresholdKey = "V_IMBALANCE_THRESHOLD";
    public const string CurrentOverloadKey = "current_overload";
    public const string CurrentUnbalanceKey = "current_unbalance";
    public const string LegacyCurrentKey = "current";
    public const string PowerFactorKey = "power_factor";
    public const string DetailOutputKey = "detail_output";

    private static readonly Dictionary<string, (double Min, double Max)> NumericBounds = new(StringComparer.Ordinal)
    {
        [VoltageMinThresholdKey] = (0, 1000),
        [VoltageMaxThresholdKey] = (0, 1000),
        [CurrentMaxThresholdKey] = (0, 100000),
        [CurrentUnbalanceMaxThresholdKey] = (0, 1),
        [ActivePowerMinThresholdKey] = (double.NegativeInfinity, double.PositiveInfinity),
        [PowerFactorMinThresholdKey] = (0, 1),
        [TemperatureMinThresholdKey] = (-50, 200),
        [TemperatureMaxThresholdKey] = (-50, 200),
        [CurrentActiveMinThresholdKey] = (0.001, 100000),
        [FreezeCountThresholdKey] = (1, 1000),
        [FreezeStdThresholdKey] = (0, 1),
        [FreezeConstantScopeKey] = (0, 3),
        [VoltageImbalanceThresholdKey] = (0.001, 1),
    };

    private static readonly HashSet<string> IntegerKeys = new(StringComparer.Ordinal)
    {
        FreezeCountThresholdKey,
        FreezeConstantScopeKey,
    };

    private static readonly HashSet<string> BooleanKeys = new(StringComparer.Ordinal)
    {
        CurrentOverloadKey,
        CurrentUnbalanceKey,
        LegacyCurrentKey,
        PowerFactorKey,
        DetailOutputKey,
    };

    public static (double Min, double Max) BoundsFor(string key) => NumericBounds[key];

    public static bool RequiresInteger(string key) => IntegerKeys.Contains(key);

    public static string? ValidateFields(JsonElement root)
    {
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var recognizedFields = 0;
        foreach (var item in root.EnumerateObject())
        {
            if (NumericBounds.TryGetValue(item.Name, out var bounds))
            {
                recognizedFields++;
                if (!seenKeys.Add(item.Name))
                {
                    return $"检测设置中的字段重复: {item.Name}";
                }

                if (!TryReadNumeric(item.Value, out var value)
                    || !double.IsFinite(value)
                    || value < bounds.Min
                    || value > bounds.Max
                    || (IntegerKeys.Contains(item.Name) && value != Math.Truncate(value)))
                {
                    return $"检测设置中的字段无效或超出范围: {item.Name}";
                }
            }
            else if (BooleanKeys.Contains(item.Name))
            {
                recognizedFields++;
                if (!seenKeys.Add(item.Name)
                    || item.Value.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                {
                    return $"检测设置中的开关字段无效或重复: {item.Name}";
                }
            }
        }

        if (recognizedFields == 0)
        {
            return "检测设置文件没有可识别的检测参数。";
        }

        return null;
    }

    public static bool TryReadNumeric(JsonElement value, out double parsed)
    {
        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetDouble(out parsed);
        }

        if (value.ValueKind == JsonValueKind.String)
        {
            return double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                || double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.CurrentCulture, out parsed);
        }

        parsed = default;
        return false;
    }

}
