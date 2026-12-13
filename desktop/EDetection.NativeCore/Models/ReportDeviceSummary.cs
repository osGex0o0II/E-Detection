using System.Text.Json.Serialization;

namespace EDetection.NativeCore.Models;

public sealed class ReportDeviceSummary
{
    [JsonPropertyName("building")]
    public string Building { get; set; } = "";

    [JsonPropertyName("device_path")]
    public string DevicePath { get; set; } = "根目录";

    [JsonPropertyName("transformer")]
    public string Transformer { get; set; } = "";

    [JsonPropertyName("business_location")]
    public string BusinessLocation { get; set; } = "";

    [JsonPropertyName("anomaly_records")]
    public int AnomalyRecords { get; set; }

    [JsonPropertyName("main_issue_types")]
    public string MainIssueTypes { get; set; } = "";

    [JsonPropertyName("highest_severity")]
    public string HighestSeverity { get; set; } = "";

    [JsonPropertyName("priority")]
    public string Priority { get; set; } = "";

    [JsonIgnore]
    public string Title
    {
        get
        {
            var location = (BusinessLocation ?? "").Trim();
            if (location.Length == 0
                && !string.IsNullOrWhiteSpace(Building)
                && !string.Equals(Building, "根目录", StringComparison.Ordinal))
            {
                location = Building.Trim();
            }

            var device = EDetection.NativeCore.Services.LocationDisplayFormatter.FormatDevice(Transformer);
            return location.Length == 0 ? device : $"{location} - {device}";
        }
    }

    [JsonIgnore]
    public string Subtitle => $"{Priority} · {HighestSeverity} · {AnomalyRecords} 条";
}
