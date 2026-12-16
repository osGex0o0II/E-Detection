#nullable enable
namespace EDetection.Domain;

/// <summary>Optional, explicitly configured facts keyed by the complete relative file stem without its date.</summary>
public sealed record DeviceProfile(bool? Photovoltaic = null, bool? ExportAllowed = null, string? VerifiedUpstream = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    decimal? RatedVoltageKv = null)
{
    public ReversePowerReview ReviewReversePower() => ExportAllowed switch
    {
        true => ReversePowerReview.Permitted,
        false => ReversePowerReview.VerifyRestriction,
        _ => ReversePowerReview.VerifyAgreement,
    };
}

public enum ReversePowerReview { VerifyAgreement, Permitted, VerifyRestriction }
