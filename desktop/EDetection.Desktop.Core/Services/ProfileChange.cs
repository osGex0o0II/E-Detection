using EDetection.Domain;
using System.Globalization;

namespace EDetection.Desktop.Services;

public enum ProfileField { Voltage, Photovoltaic, ExportAllowed, Upstream }

public sealed record ProfileChange(ProfileField Field, string Value)
{
    public bool IsFeeder => Field == ProfileField.Voltage;

    public DeviceProfile Apply(DeviceProfile current) => Field switch
    {
        ProfileField.Voltage => current with { RatedVoltageKv = ParseVoltage(Value) },
        ProfileField.Photovoltaic => current with { Photovoltaic = ParseFlag(Value) },
        ProfileField.ExportAllowed => current with { ExportAllowed = ParseFlag(Value) },
        ProfileField.Upstream => current with { VerifiedUpstream = string.IsNullOrWhiteSpace(Value) ? null : Value.Trim() },
        _ => throw new ArgumentOutOfRangeException(nameof(Field)),
    };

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
