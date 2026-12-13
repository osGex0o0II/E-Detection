namespace EDetection.Desktop.Models;

public sealed record RunTelemetrySnapshot(
    string ElapsedText,
    string SpeedText,
    string ProgressDetailText,
    bool IsIndeterminate,
    bool ShowError,
    bool ShowPaused);
