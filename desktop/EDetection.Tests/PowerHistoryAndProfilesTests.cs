using EDetection.Desktop.Services;
using EDetection.Domain;

namespace EDetection.Tests;

public sealed class PowerHistoryAndProfilesTests
{
    private static readonly DateOnly Today = new(2026, 12, 12);
    private static Dictionary<int, double> Series(params int[] reverse) =>
        Enumerable.Range(0, 24).ToDictionary(h => h, h => reverse.Contains(h) ? -1d : 10d);

    [Fact]
    public void HistoryUsesEarlierDaysOnlyAndSeparatesRepeatedAndNewHours()
    {
        var history = new DailyPowerHistory();
        history.Observe("A", Today, Series(8, 9, 10), "F");
        history.Observe("A", Today.AddDays(-1), Series(8), null);
        history.Observe("A", Today.AddDays(-2), Series(8, 9), null);
        history.Observe("A", Today.AddDays(-7), Series(8, 11), null);
        history.Observe("A", Today.AddDays(-8), Series(10), null);
        history.Observe("B", Today.AddDays(-3), Series(10), null);
        var result = Assert.Single(history.Compare((date, id) => date == Today && id == "F" ? Series(9) : null));
        Assert.Equal(3, result.PriorDays);
        Assert.Equal(2, result.MedianReverseHours);
        Assert.Equal(1, result.NewHours);
        Assert.Equal(1, result.RecurringHours);
        Assert.Equal(1, result.SimultaneousUpstreamHours);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void DuplicateOrIncompleteDaysCannotCreateABaseline(int offset)
    {
        var history = new DailyPowerHistory();
        for (var i = 0; i <= 3; i++) history.Observe("A", Today.AddDays(-i), Series(8), null);
        history.Observe("a", Today.AddDays(offset), Series(10), null);
        Assert.Empty(history.Compare((_, _) => null));
        var partial = new DailyPowerHistory();
        for (var i = 0; i <= 3; i++) partial.Observe("A", Today.AddDays(-i), i == -offset ? null : Series(8), null);
        Assert.Empty(partial.Compare((_, _) => null));
    }

    [Fact]
    public void OneFieldEditRetainsIndependentFacts()
    {
        var before = new DeviceProfile(true, false, "F");
        Assert.Equal(before with { ExportAllowed = true }, new ProfileChange(ProfileField.ExportAllowed, "允许").Apply(before));
        Assert.Equal(before with { Photovoltaic = null }, new ProfileChange(ProfileField.Photovoltaic, "").Apply(before));
        Assert.Equal(before with { VerifiedUpstream = "G" }, new ProfileChange(ProfileField.Upstream, " G ").Apply(before));
        Assert.Equal(12m, new ProfileChange(ProfileField.Voltage, "12").Apply(new()).RatedVoltageKv);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("10kV")]
    public void InvalidVoltageIsRejected(string text) =>
        Assert.Throws<ArgumentException>(() => ProfileChange.ParseVoltage(text));

    [Fact]
    public void BatchLimitsPreserveOtherFieldsAndRejectPartialUpdates()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Path, "profiles.json");
        string[] keys = ["高压|A", "高压|B"];
        var profile = new DeviceProfile(RatedVoltageKv: 10, Limits: new(9, 11, 20));
        DeviceProfileStore.Write(path, keys, _ => profile, true);
        DeviceProfileStore.Write(path, [keys[1]], new ProfileChange(ProfileField.MinimumKv, "10").Apply, true);
        var before = File.ReadAllText(path);
        Assert.Throws<ArgumentException>(() =>
            DeviceProfileStore.Write(path, keys, new ProfileChange(ProfileField.MaximumKv, "9.5").Apply, true));
        Assert.Equal(before, File.ReadAllText(path));
        var updated = new ProfileChange(ProfileField.Unit, "V").Apply(profile);
        Assert.Equal(new FeederLimits(9, 11, 20, InputInVolts: true), updated.Limits);
        Assert.Equal(10m, updated.RatedVoltageKv);
        Assert.Null(new ProfileChange(ProfileField.MaximumA, "").Apply(updated).Limits!.MaximumA);
    }

    [Fact]
    public void MixedBatchFailsBeforeWrite() =>
        Assert.Throws<ArgumentException>(() => DeviceProfileStore.ApplyBatch(Path.GetTempPath(),
            ["A", "高压|F"], new ProfileChange(ProfileField.Voltage, "12")));
}
