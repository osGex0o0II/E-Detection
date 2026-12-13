using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Phases only move forward.  Batched file events can be flushed after a
/// control event already moved the run to "completing", so a late
/// <c>file_progress</c> must not drag the strip back to "running".
/// </summary>
public static class RunTelemetryPhasePolicy
{
    public static RunTelemetryPhase Advance(
        RunTelemetryPhase current,
        RunTelemetryPhase incoming)
    {
        if (incoming == current)
        {
            return current;
        }

        var currentRank = Rank(current);
        var incomingRank = Rank(incoming);
        if (incomingRank < currentRank)
        {
            return current;
        }

        // Completed, Empty, Failed and Cancelled are all terminal.  Keep the
        // first terminal state instead of letting a later same-rank event
        // replace why the run ended.
        if (incomingRank == FinalRank && currentRank == FinalRank)
        {
            return current;
        }

        return incoming;
    }

    public static bool IsTerminal(RunTelemetryPhase phase) =>
        Rank(phase) >= CompletingRank;

    public static bool IsFinal(RunTelemetryPhase phase) =>
        Rank(phase) == FinalRank;

    private const int FinalRank = 4;
    private const int CompletingRank = 3;

    private static int Rank(RunTelemetryPhase phase) => phase switch
    {
        RunTelemetryPhase.Idle => 0,
        RunTelemetryPhase.Preparing => 1,
        RunTelemetryPhase.Running => 2,
        RunTelemetryPhase.Completing => CompletingRank,
        _ => FinalRank,
    };
}
