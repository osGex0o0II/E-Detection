using EDetection.Desktop.Services;
using EDetection.Domain;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class FeederManagementTests
{
    private sealed class TempDirectory : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
        public string FullName => _root.FullName;
        public void Dispose() => _root.Delete(true);
    }

    [Fact]
    public void InheritByFieldAndRejectConflictsAtomically()
    {
        using var directory = new TempDirectory();
        var path = Path.Combine(directory.FullName, "profiles.json");
        DeviceProfileStore.Write(path, [DeviceProfiles.Defaults], _ => new(Limits: new(9, 11, 20)));
        DeviceProfileStore.Write(path, ["高压|A"], _ => new(Limits: new(10, MaximumA: 30, InputInVolts: true)));
        var profiles = DeviceProfiles.Load(path);
        Assert.Equal(new FeederLimits(10, 11, 30, InputInVolts: true), DeviceProfiles.Resolve(profiles, "高压|A"));
        Assert.Equal(new FeederLimits(9, 11, 20), DeviceProfiles.Resolve(profiles, "高压|B"));
        Assert.Throws<ArgumentException>(() => DeviceProfileStore.Write(path, [DeviceProfiles.Defaults], _ => new(Limits: new(8, 10))));
        Assert.Equal(profiles[DeviceProfiles.Defaults], DeviceProfiles.Load(path)[DeviceProfiles.Defaults]);
    }

    [Fact]
    public void DeviceLabelsKeepFoldersAndCircuitsAndDisambiguateCollisions()
    {
        Assert.Equal("宿舍楼3TM1变压器", DeviceProfileStore.DisplayName("宿舍楼3TM1变压器运行日报"));
        Assert.Equal("楼/高压设备  ›  F", DeviceProfileStore.DisplayName("楼/高压设备运行日报|F"));
        Assert.Equal("高压默认阈值", DeviceProfileStore.DisplayName(DeviceProfiles.Defaults));
        Assert.Equal(2, DeviceProfileStore.Labels(["A", "A运行日报"]).Distinct().Count());
    }

    [Fact]
    public void DailyTrendIncludesQuietDaysAndSeparatesCircuits()
    {
        var rows = FeederDay.Rows([
            new("H", "A", "2026-12-02", 4, 1, 3, null, "two"),
            new("H", "B", "2026-12-02", 4, 1, 2, null, "other"),
            new("H", "A", "2026-12-01", 24, 0, 0, null, "one")], TestContext.Current.CancellationToken);
        Assert.Null(rows[1][7]);
        Assert.Equal(25d, rows[2][7]);
        Assert.Null(rows[3][7]);
    }
}
