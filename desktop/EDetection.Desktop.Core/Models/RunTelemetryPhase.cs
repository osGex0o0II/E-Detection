namespace EDetection.Desktop.Models;

/// <summary>
/// The phase shown by the run telemetry strip.  The backend reports events,
/// not this phase: <see cref="EDetection.Desktop.Services.RunEventService"/>
/// maps each event to the phase that best explains what the UI should claim
/// at that moment.
/// </summary>
public enum RunTelemetryPhase
{
    Idle,
    Preparing,
    Running,
    Completing,
    Completed,
    Empty,
    Failed,
    Cancelled,
}
