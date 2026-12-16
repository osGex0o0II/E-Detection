using EDetection.Desktop.Services;
using EDetection.Domain;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class SqliteHistoryTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private SqliteDeviceHistory Store => new(Path.Combine(_root.FullName, "history.db"));
    private static readonly DateOnly Start = new(2026, 12, 1);
    private static DeviceDay Day(int day, bool fault = false, bool complete = true, double voltage = 380) =>
        new("楼A/1TM1", Start.AddDays(day), fault ? ["电压异常"] : [], complete, 0, voltage, ["Uab"]);

    public void Dispose() => _root.Delete(true);

    [Fact]
    public void SameDayReplacesPreviousResultAndRulesAreIsolated()
    {
        Store.Save("one", [Day(0, true)], TestContext.Current.CancellationToken);
        Store.Save("one", [Day(0)], TestContext.Current.CancellationToken);
        Store.Save("two", [Day(0, true)], TestContext.Current.CancellationToken);
        Assert.Empty(Assert.Single(Store.Read("one", Start, Start, TestContext.Current.CancellationToken)).Issues);
        Assert.Equal("首次记录 · 电压异常", Assert.Single(Store.Recent()).Description);
    }

    [Fact]
    public void OutOfOrderDaysAndMissingReadingsNeverInventRecovery()
    {
        Store.Save("one", [Day(4, true), Day(0, true), Day(1, true), Day(2, false, false), Day(3)], TestContext.Current.CancellationToken);
        Assert.Equal(["首次记录", "持续", "待核实", "已恢复", "再次出现"],
            Store.Recent().Reverse().Select(d => d.Description.Split(' ')[0]).ToArray());
        var gap = DeviceTimeline.Review([Day(0, true), Day(3, true), Day(4) with { Columns = ["Ia"] }]).ToArray();
        Assert.StartsWith("间隔后再见", gap[1].Description);
        Assert.StartsWith("待核实", gap[2].Description);
    }

    [Fact]
    public void BaselineUsesOnlyEarlierCompleteDaysInsideThirtyDays()
    {
        var days = Enumerable.Range(0, 7).Select(i => Day(i, voltage: 380 + i)).ToList();
        days.Add(Day(7, complete: false, voltage: 200));
        days.Add(Day(30, voltage: 450));
        Assert.Equal(383d, DeviceTimeline.Review(days).Last().VoltageBaseline);
        Assert.Null(DeviceTimeline.Review(days.Append(Day(60))).Last().VoltageBaseline);
    }

    [Fact]
    public void CancelledWriteCannotReplaceExistingResult()
    {
        Store.Save("one", [Day(0, true)], TestContext.Current.CancellationToken);
        Assert.Throws<OperationCanceledException>(() => Store.Save("one", [Day(0)], new CancellationToken(true)));
        Assert.Single(Assert.Single(Store.Recent()).Day.Issues);
    }

    private sealed class Events : List<DetectionBackendEvent>, IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => Add(value);
    }

    private async Task<Events> Detect(int day, bool failExport = false)
    {
        var path = Path.Combine(_root.FullName, $"1TM1_202612{day:00}.csv");
        File.WriteAllText(path, "time,Uab,Ubc,Uca,Ia,Ib,Ic,有功功率\n" +
            string.Concat(Enumerable.Range(0, 24).Select(h =>
                $"{h},{380 + h % 4},380,380,{h + 1},{h + 1},{h + 1},{(h == 8 ? -2 : h + 3)}\n")));
        var events = new Events();
        var code = await new NativeDetectionBackendService().RunDetectionAsync(new DetectionRequest
        {
            InputDirectory = _root.FullName,
            History = Store,
            WriteReport = failExport,
            OutputDirectory = failExport ? path : null,
        }, events, TestContext.Current.CancellationToken);
        Assert.Equal(failExport ? 1 : 0, code);
        File.Delete(path);
        return events;
    }

    [Fact]
    public async Task SeparateRunsContributeToBaselineAndRepeatedRunsDoNotCountTwice()
    {
        for (var i = 1; i <= 7; i++) await Detect(i);
        await Detect(8);
        var events = await Detect(8);
        var summary = events.Single(e => e.EventName == "report_summary");
        var sample = Assert.Single(summary.FullDetails!, d => d.SourceIssueTypes.Contains("反向有功功率"));
        Assert.NotNull(sample.PhaseDay);
        Assert.Equal(380d, sample.PhaseDay[0, 0]);
        Assert.Equal(383d, sample.PhaseDay[0, 23]);
        Assert.Contains("7 个有效日", sample.HistoryEvidence);
        var notes = summary.EvidenceNotes;
        Assert.Contains(notes, n => n.Contains("7 个完整日中位数"));
        Assert.Contains(notes, n => n.Contains("每个对照日均为负"));
        Assert.Equal(8, Store.Recent().Count);
        await Detect(9, true);
        Assert.Equal(8, Store.Recent().Count);
    }

    [Fact]
    public async Task DamagedStoreIsNotOverwrittenAndDoesNotPreventDetection()
    {
        var file = Path.Combine(_root.FullName, "history.db");
        File.WriteAllText(file, "damaged");
        var events = await Detect(1);
        Assert.Contains(events.Single(e => e.EventName == "report_summary").EvidenceNotes,
            note => note.Contains("设备历史读取失败"));
        Assert.Equal("damaged", File.ReadAllText(file));
    }

    [Fact]
    public void MultipleIssuesWithSameStatusShareOneLabel()
    {
        var review = Assert.Single(DeviceTimeline.Review([Day(0) with { Issues = ["电压异常", "相电压不平衡"] }]));
        Assert.Equal("首次记录 · 电压异常、相电压不平衡", review.Description);
    }
}
