using System.Text;
using System.Security.Cryptography;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

internal sealed class ParityTraceBuilder(string key)
{
    // A value (rather than merely "1") is used as the HMAC key so the hashes
    // cannot be dictionary-reversed from the small, known issue-label
    // vocabulary.  Operators comparing separate backends must supply the same
    // locally held random key to both processes.
    internal static string? GetParityTraceKey()
    {
        var value = Environment.GetEnvironmentVariable("EDETECTION_NATIVE_PARITY_TRACE");
        return string.IsNullOrWhiteSpace(value)
               || value.Equals("0", StringComparison.Ordinal)
               || value.Equals("false", StringComparison.OrdinalIgnoreCase)
               || value.Equals("off", StringComparison.OrdinalIgnoreCase)
            ? null
            : value;
    }

    internal static NativeParityTrace BuildUnavailableParityTrace(string key) =>
        new()
        {
            AnalysisState = "not_analyzed",
            FinalAnomalyTypesHash = ComputeParityTraceHash(key, "not-analyzed"),
        };

    private readonly List<string> _raw = [];
    private readonly List<string> _reportable = [];
    private int _rawCount;
    private int _reportableCount;

    internal void RecordRaw(IReadOnlyList<string> labels)
    {
        _raw.Add(HashRow("raw", _raw.Count, labels));
        _rawCount += labels.Count;
    }

    internal void RecordReportable(IReadOnlyList<string> labels)
    {
        _reportable.Add(HashRow("reportable", _reportable.Count, labels));
        _reportableCount += labels.Count;
    }

    internal NativeParityTrace Complete(IReadOnlyList<string> structuredDetails, string anomalyTypes) =>
        new()
        {
            DataRowCount = _raw.Count,
            RawRowLabelCount = _rawCount,
            ReportableRowLabelCount = _reportableCount,
            StructuredDetailCount = structuredDetails.Count,
            RawRowLabelHashes = _raw,
            ReportableRowLabelHashes = _reportable,
            StructuredDetailHashes = structuredDetails
                .Select((detail, index) => ComputeParityTraceHash(key, $"detail\u001f{index}\u001f{detail}"))
                .ToList(),
            FinalAnomalyTypesHash = ComputeParityTraceHash(key, $"summary\u001f{anomalyTypes}"),
        };

    private string HashRow(string stage, int index, IReadOnlyList<string> labels) =>
        ComputeParityTraceHash(key, $"{stage}\u001f{index}\u001f{string.Join("\u001e", labels)}");

    private static string ComputeParityTraceHash(string key, string payload)
    {
        var keyBytes = Encoding.UTF8.GetBytes(key);
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        try
        {
            return Convert.ToHexStringLower(HMACSHA256.HashData(keyBytes, payloadBytes));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyBytes);
            CryptographicOperations.ZeroMemory(payloadBytes);
        }
    }
}
