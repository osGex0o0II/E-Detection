using EDetection.NativeCore.Detection;
using Xunit;

namespace EDetection.Tests;

public sealed class PhaseDayTests
{
    private static (string, IReadOnlyDictionary<string, double>) Row(string time, double value) =>
        (time, new Dictionary<string, double> { ["Uab"] = value, ["Ia"] = 0, ["Ic"] = double.NaN });

    [Fact]
    public void DuplicatesAndNonHourlyReadingsNeverBridgeGaps()
    {
        var day = PhaseDay.Capture([Row("7", 380), Row("07:00", 381), Row("7时", 382),
            Row("08:30", 400), Row("09:00:00", 395)], new());
        Assert.True(day.HasRejectedTimes);
        Assert.Null(day[0, 7]);
        Assert.Null(day[0, 8]);
        Assert.Equal(395d, day[0, 9]);
        Assert.Null(day[1, 9]);
        Assert.Equal(0d, day[3, 9]);
        Assert.Null(day[5, 9]);
    }

    [Fact]
    public void SnapshotUsesEffectiveLimitsAndOmitsDisabledOverload()
    {
        var day = PhaseDay.Capture([Row("23", 390)], new(345, 415, CurrentOverloadEnabled: false));
        Assert.Equal(345d, day.VoltageLow);
        Assert.Equal(415d, day.VoltageHigh);
        Assert.Null(day.CurrentHigh);
        Assert.False(day.HasRejectedTimes);
    }
}
