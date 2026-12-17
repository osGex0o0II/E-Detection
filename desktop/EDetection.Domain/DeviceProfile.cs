#nullable enable
namespace EDetection.Domain;

/// <summary>Optional, explicitly configured facts keyed by the complete relative file stem without its date.</summary>
public sealed record DeviceProfile(bool? Photovoltaic = null, bool? ExportAllowed = null, string? VerifiedUpstream = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    decimal? RatedVoltageKv = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    FeederLimits? Limits = null)
{
    public ReversePowerReview ReviewReversePower() => ExportAllowed switch
    {
        true => ReversePowerReview.Permitted,
        false => ReversePowerReview.VerifyRestriction,
        _ => ReversePowerReview.VerifyAgreement,
    };
}

public enum ReversePowerReview { VerifyAgreement, Permitted, VerifyRestriction }

public sealed record FeederLimits(
    decimal? MinimumKv = null, decimal? MaximumKv = null, decimal? MaximumA = null,
    decimal? VoltageDeviationPercent = null, decimal? CurrentDeviationPercent = null,
    bool InputInVolts = false)
{
    public bool IsValid => MinimumKv is not <= 0 && MaximumKv is not <= 0 &&
        !(MinimumKv >= MaximumKv) && MaximumA is not <= 0 &&
        VoltageDeviationPercent is not (<= 0 or > 200) &&
        CurrentDeviationPercent is not (<= 0 or > 200);
}
