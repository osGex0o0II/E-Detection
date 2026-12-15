using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class RunDisplayTimingPolicyTests
{
    [Theory]
    [InlineData(0, 400)]
    [InlineData(1, 399)]
    [InlineData(100, 300)]
    [InlineData(399.5, 0.5)]
    [InlineData(400, 0)]
    [InlineData(688, 0)]
    public void RemainingHoldFillsOnlyTheMissingPartOfTheMinimum(
        double elapsedMilliseconds,
        double expectedMilliseconds)
    {
        Assert.Equal(
            TimeSpan.FromMilliseconds(expectedMilliseconds),
            RunDisplayTimingPolicy.RemainingHold(
                TimeSpan.FromMilliseconds(elapsedMilliseconds)));
    }

    [Fact]
    public void NegativeElapsedStillHoldsTheWholeMinimum()
    {
        Assert.Equal(
            TimeSpan.FromMilliseconds(
                RunDisplayTimingPolicy.MinimumVisibleRunMilliseconds),
            RunDisplayTimingPolicy.RemainingHold(TimeSpan.FromMilliseconds(-50)));
    }

    [Theory]
    [InlineData(RunTelemetryPhase.Preparing, 0, false)]
    [InlineData(RunTelemetryPhase.Empty, 0, false)]
    [InlineData(RunTelemetryPhase.Completing, 0, false)]
    [InlineData(RunTelemetryPhase.Completing, 1, true)]
    [InlineData(RunTelemetryPhase.Completed, 1, true)]
    public void ZeroFileRunsSkipTheCompletingHold(
        RunTelemetryPhase phase,
        int totalFiles,
        bool expected)
    {
        Assert.Equal(expected, RunDisplayTimingPolicy.ShouldHoldCompletion(phase, totalFiles));
    }
}
