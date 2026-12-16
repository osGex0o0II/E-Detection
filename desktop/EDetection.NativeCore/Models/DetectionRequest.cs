namespace EDetection.NativeCore.Models;

public sealed class DetectionRequest
{
    public required string InputDirectory { get; init; }

    public string? OutputDirectory { get; init; }

    public string? ConfigPath { get; init; }

    public string? DeviceProfilePath { get; init; }

    public EDetection.Domain.IDeviceHistory? History { get; init; }

    public bool WriteReport { get; init; } = true;

    public string? ReportFileNameTemplate { get; init; }
}
