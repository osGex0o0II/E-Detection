using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class RunDurationFormatterTests
{
    [Theory]
    [InlineData(0, "0毫秒")]
    [InlineData(-1, "0毫秒")]
    [InlineData(0.4, "1毫秒")]
    [InlineData(1, "1毫秒")]
    [InlineData(499, "499毫秒")]
    [InlineData(999.9, "999毫秒")]
    [InlineData(1000, "1秒")]
    [InlineData(1490, "1秒")]
    [InlineData(1500, "2秒")]
    [InlineData(59600, "1分0秒")]
    [InlineData(3600000, "1小时0分")]
    public void Format_UsesMillisecondsBelowOneSecondAndRoundsSecondsAbove(
        double milliseconds,
        string expected)
    {
        Assert.Equal(expected, RunDurationFormatter.Format(TimeSpan.FromMilliseconds(milliseconds)));
    }

    [Fact]
    public void Format_UsesAHourInsteadOfSixtyMinutes()
    {
        Assert.Equal(
            "2小时5分",
            RunDurationFormatter.Format(TimeSpan.FromMinutes(125)));
    }

    [Fact]
    public void TelemetrySnapshots_UseZeroMillisecondsForEmptyAndCompletedStates()
    {
        var service = new RunTelemetryService();

        Assert.Equal("0毫秒", service.InitialSnapshot.ElapsedText);
        Assert.Equal("0毫秒", service.ResetSnapshot.ElapsedText);
        Assert.Equal(
            "0毫秒",
            service.Build(TimeSpan.Zero, isRunning: false, processedFiles: 0, totalFiles: 0, progressPercent: 0)
                .ElapsedText);
        Assert.Equal(
            "0毫秒",
            service.Build(TimeSpan.FromSeconds(3), isRunning: false, processedFiles: 2, totalFiles: 2, progressPercent: 100)
                .RemainingText);
    }
}
