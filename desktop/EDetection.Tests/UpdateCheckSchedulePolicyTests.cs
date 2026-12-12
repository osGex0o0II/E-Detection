using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdateCheckSchedulePolicyTests
{
    [Fact]
    public void StartupAndIntervalsMatchTheDocumentedDefaults()
    {
        Assert.Equal(TimeSpan.FromSeconds(60), UpdateCheckSchedulePolicy.StartupDelay);
        Assert.Equal(TimeSpan.FromMinutes(15), UpdateCheckSchedulePolicy.BusyDelay);
        Assert.Equal(TimeSpan.FromHours(1), UpdateCheckSchedulePolicy.FailureRetryDelay);
        Assert.Equal(TimeSpan.FromHours(24), UpdateCheckSchedulePolicy.GetInterval(0));
        Assert.Equal(TimeSpan.FromDays(3), UpdateCheckSchedulePolicy.GetInterval(1));
        Assert.Equal(TimeSpan.FromDays(7), UpdateCheckSchedulePolicy.GetInterval(2));
    }

    [Theory]
    [InlineData(-1, 24)]
    [InlineData(0, 24)]
    [InlineData(1, 72)]
    [InlineData(2, 168)]
    [InlineData(3, 168)]
    public void IntervalSelectionIsClampedToTheSupportedRange(int index, int expectedHours)
    {
        Assert.Equal(TimeSpan.FromHours(expectedHours), UpdateCheckSchedulePolicy.GetInterval(index));
    }

    [Fact]
    public void FailedAttemptRetriesAfterOneHour()
    {
        Assert.Equal(
            TimeSpan.FromHours(1),
            UpdateCheckSchedulePolicy.ResolveAfterAutomaticAttempt(
                UpdateCheckAttemptOutcome.Failure,
                selectedIntervalIndex: 0));
    }

    [Fact]
    public void BusyAttemptPostponesForFifteenMinutes()
    {
        Assert.Equal(
            TimeSpan.FromMinutes(15),
            UpdateCheckSchedulePolicy.ResolveAfterAutomaticAttempt(
                UpdateCheckAttemptOutcome.Busy,
                selectedIntervalIndex: 2));
    }

    [Fact]
    public void CanceledAttemptDoesNotScheduleARetry()
    {
        Assert.Equal(
            Timeout.InfiniteTimeSpan,
            UpdateCheckSchedulePolicy.ResolveAfterAutomaticAttempt(
                UpdateCheckAttemptOutcome.Canceled,
                selectedIntervalIndex: 0));
    }

    [Fact]
    public void SuccessfulAttemptUsesTheSelectedInterval()
    {
        Assert.Equal(
            TimeSpan.FromDays(3),
            UpdateCheckSchedulePolicy.ResolveAfterAutomaticAttempt(
                UpdateCheckAttemptOutcome.Success,
                selectedIntervalIndex: 1));
    }

    [Fact]
    public void ManualCheckReplansAgainstTheLastCheckTimestamp()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal(
            TimeSpan.FromHours(24),
            UpdateCheckSchedulePolicy.ResolveAfterManualCheck(
                now,
                now,
                selectedIntervalIndex: 0));
        Assert.Equal(
            TimeSpan.FromHours(23),
            UpdateCheckSchedulePolicy.ResolveAfterManualCheck(
                now - TimeSpan.FromHours(1),
                now,
                selectedIntervalIndex: 0));
        Assert.Equal(
            TimeSpan.FromDays(7),
            UpdateCheckSchedulePolicy.ResolveAfterManualCheck(
                now - TimeSpan.FromDays(8),
                now,
                selectedIntervalIndex: 2));
    }
}
