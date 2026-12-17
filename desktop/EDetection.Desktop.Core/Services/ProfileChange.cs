using EDetection.Domain;
using System.Globalization;

namespace EDetection.Desktop.Services;

public enum ProfileField { Voltage, Photovoltaic, ExportAllowed, Upstream, MinimumKv, MaximumKv, MaximumA, VoltageDeviation, CurrentDeviation, Unit }

public sealed record ProfileChange(ProfileField Field, string Value)
{
    public bool IsFeeder => Field == ProfileField.Voltage || Field >= ProfileField.MinimumKv;

    public DeviceProfile Apply(DeviceProfile current) => Field switch
    {
        ProfileField.Voltage => current with { RatedVoltageKv = ParseVoltage(Value) },
        ProfileField.Photovoltaic => current with { Photovoltaic = ParseFlag(Value) },
        ProfileField.ExportAllowed => current with { ExportAllowed = ParseFlag(Value) },
        ProfileField.Upstream => current with { VerifiedUpstream = string.IsNullOrWhiteSpace(Value) ? null : Value.Trim() },
        _ => UpdateLimits(current),
    };

    private DeviceProfile UpdateLimits(DeviceProfile current)
    {
        var limits = current.Limits ?? new FeederLimits();
        decimal? Number() => string.IsNullOrWhiteSpace(Value) ? null :
            decimal.TryParse(Value.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) && v > 0
                ? v : throw new ArgumentException("阈值请填写大于零的数字，留空表示不检测。");
        limits = Field switch
        {
            ProfileField.MinimumKv => limits with { MinimumKv = Number() },
            ProfileField.MaximumKv => limits with { MaximumKv = Number() },
            ProfileField.MaximumA => limits with { MaximumA = Number() },
            ProfileField.VoltageDeviation => limits with { VoltageDeviationPercent = Number() },
            ProfileField.CurrentDeviation => limits with { CurrentDeviationPercent = Number() },
            ProfileField.Unit when Value is "V" or "kV" or "" => limits with { InputInVolts = Value == "V" },
            _ => throw new ArgumentException("请选择 kV 或 V。"),
        };
        return current with { Limits = limits == new FeederLimits() ? null : limits };
    }

    private static bool? ParseFlag(string text) => text switch
    {
        "是" or "允许" => true,
        "否" or "禁止" => false,
        "" => null,
        _ => throw new ArgumentException("请选择有效的档案值。"),
    };

    public static decimal? ParseVoltage(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        if (decimal.TryParse(text.Trim(), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
            out var value) && value > 0) return value;
        throw new ArgumentException("请输入大于零的电压等级（kV），小数点用 . 表示。");
    }
}
