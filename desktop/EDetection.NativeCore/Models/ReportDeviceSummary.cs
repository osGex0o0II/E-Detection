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
            // The native backend and the published workbook keep "根目录" as a
            // real Building cell value.  It is not a business location, so the
            // workbench title must not print "根目录 - 1TM4".
            var location = (BusinessLocation ?? "").Trim();
            if (location.Length == 0)
            {
                location = (Building ?? "").Trim();
            }

            if (string.Equals(location, "根目录", StringComparison.Ordinal))
            {
                location = "";
            }

            var device = EDetection.NativeCore.Services.LocationDisplayFormatter.FormatDevice(Transformer);
            return location.Length == 0 ? device : $"{location} - {device}";
        }
    }

    [JsonIgnore]
    public string Subtitle => $"{Priority} · {HighestSeverity} · {AnomalyRecords} 条";
}
