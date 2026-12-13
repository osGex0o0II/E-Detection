using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class DailyReportComposerTests
{
    [Fact]
    public void MergesFilesOnTheSameDeviceDayAndKeepsFaultConclusion()
    {
        var files = new[]
        {
            File("20260712_1TM.csv", "1TM", "2026-07-12", "anomaly"),
            File("20260712_1TM_b.csv", "1TM", "2026-07-12", "normal"),
        };
        var details = new[]
        {
            Detail("20260712_1TM.csv", "1TM", "2026-07-12", "中", "A相电压过低"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        var row = Assert.Single(rows);
        Assert.Equal("1号变压器", row.Device);
        Assert.Equal(new DateTime(2026, 7, 12), row.Date);
        Assert.Equal("故障", row.Conclusion);
        Assert.Equal("中｜电压过低（A相电压）", row.Summary);
        Assert.Equal("中", row.Severity);
    }

    [Fact]
    public void DeduplicatesTypeAndPointAndKeepsTheHighestSeverity()
    {
        var files = new[] { File("20260712_1TM.csv", "1TM", "2026-07-12", "anomaly") };
        var details = new[]
        {
            Detail("20260712_1TM.csv", "1TM", "2026-07-12", "中", "A相电压过低"),
            Detail("20260712_1TM.csv", "1TM", "2026-07-12", "高", "A相电压过低"),
            Detail("20260712_1TM.csv", "1TM", "2026-07-12", "中", "A相电流过大"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        var row = Assert.Single(rows);
        Assert.Equal("高", row.Severity);
        Assert.Equal("高｜电压过低（A相电压）；中｜电流过大（A相电流）", row.Summary);
    }

    [Fact]
    public void SplitsCompactMultiIssueLabelsIntoDistinctSummaryEntries()
    {
        var files = new[] { File("20260712_1TM.csv", "1TM", "2026-07-12", "anomaly") };
        var details = new[]
        {
            Detail("20260712_1TM.csv", "1TM", "2026-07-12", "中", "电压过低(A相); 电流过大(A相)"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        var row = Assert.Single(rows);
        Assert.Equal("中｜电压过低（A相电压）；中｜电流过大（A相电流）", row.Summary);
    }

    [Fact]
    public void SortsDatesFaultsSeveritiesAndUnknownDates()
    {
        var files = new[]
        {
            File("20260713_1TM.csv", "1TM", "2026-07-13", "normal"),
            File("20260712_2TM.csv", "2TM", "2026-07-12", "anomaly"),
            File("20260712_1TM.csv", "1TM", "2026-07-12", "anomaly"),
            File("normal.csv", "normal", "日期未知", "normal"),
            File("20260713_3TM.csv", "3TM", "2026-07-13", "anomaly"),
        };
        var details = new[]
        {
            Detail("20260712_2TM.csv", "2TM", "2026-07-12", "中", "A相电压过低"),
            Detail("20260712_1TM.csv", "1TM", "2026-07-12", "高", "设备离线(Uab,Ubc,Uca)"),
            Detail("20260713_3TM.csv", "3TM", "2026-07-13", "低", "数据冻结"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        Assert.Equal(
            [
                ("1号变压器", new DateTime(2026, 7, 12), "故障"),
                ("2号变压器", new DateTime(2026, 7, 12), "故障"),
                ("3号变压器", new DateTime(2026, 7, 13), "故障"),
                ("1号变压器", new DateTime(2026, 7, 13), "正常"),
                ("未命名设备", (DateTime?)null, "正常"),
            ],
            rows.Select(row => (row.Device, row.Date, row.Conclusion)).ToArray());
    }

    [Fact]
    public void NormalRowsUseTheDashSummaryAndReportLevelDeviceNames()
    {
        var files = new[]
        {
            File("20260712_1TM.csv", "1TM", "2026-07-12", "normal", building: "A栋"),
            File("20260712_充电桩.csv", "充电桩", "2026-07-12", "normal"),
            File("20260712_unknown.csv", "unknown", "2026-07-12", "normal"),
        };

        var rows = DailyReportComposer.Compose(files, [], TestContext.Current.CancellationToken);

        Assert.Equal(3, rows.Count);
        Assert.Equal("A栋·1号变压器", rows[0].Device);
        Assert.Equal("—", rows[0].Summary);
        Assert.Equal("充电桩", rows[1].Device);
        Assert.Equal("未命名设备", rows[2].Device);
        Assert.All(rows, row => Assert.Equal("正常", row.Conclusion));
    }

    [Fact]
    public void SeparatesUnknownDevicesSharingADayAndKeepsTheFriendlyName()
    {
        var files = new[]
        {
            File("20260712_unknown-a.csv", "20260712_unknown-a", "2026-07-12", "anomaly"),
            File("20260712_unknown-b.csv", "20260712_unknown-b", "2026-07-12", "normal"),
        };
        var details = new[]
        {
            Detail("20260712_unknown-a.csv", "20260712_unknown-a", "2026-07-12", "中", "A相电压过低"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal("未命名设备", row.Device));
        Assert.All(rows, row => Assert.Equal(new DateTime(2026, 7, 12), row.Date));
        Assert.Single(rows, row => row.Conclusion == "故障" && row.Summary == "中｜电压过低（A相电压）");
        Assert.Single(rows, row => row.Conclusion == "正常");
    }

    [Fact]
    public void SeparatesTwoChargingPilesSharingADay()
    {
        var files = new[]
        {
            File("20260712_充电桩A.csv", "充电桩", "2026-07-12", "normal"),
            File("20260712_充电桩B.csv", "充电桩", "2026-07-12", "anomaly"),
        };
        var details = new[]
        {
            Detail("20260712_充电桩B.csv", "充电桩", "2026-07-12", "高", "设备离线(Uab,Ubc,Uca)"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal("充电桩", row.Device));
        Assert.Single(rows, row => row.Conclusion == "正常");
        Assert.Single(rows, row => row.Conclusion == "故障");
    }

    [Fact]
    public void SeparatesNumberedTransformerVariantsButKeepsTheFriendlyName()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "anomaly"),
            File("20260712_1TM2.csv", "1TM2", "2026-07-12", "anomaly"),
        };
        var details = new[]
        {
            Detail("20260712_1TM1.csv", "1TM1", "2026-07-12", "中", "A相电压过低"),
            Detail("20260712_1TM2.csv", "1TM2", "2026-07-12", "高", "A相电压过高"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal("1号变压器", row.Device));
        Assert.All(rows, row => Assert.Equal(new DateTime(2026, 7, 12), row.Date));
        Assert.Contains(rows, row => row.Summary == "中｜电压过低（A相电压）");
        Assert.Contains(rows, row => row.Summary == "高｜电压过高（A相电压）");
    }

    [Fact]
    public void SeparatesTwoChargingPilesSharingADayAndBuilding()
    {
        var files = new[]
        {
            File("A栋/P1/20260712_充电桩.csv", "充电桩", "2026-07-12", "normal", building: "A栋"),
            File("A栋/P2/20260712_充电桩.csv", "充电桩", "2026-07-12", "normal", building: "A栋"),
        };

        var rows = DailyReportComposer.Compose(files, [], TestContext.Current.CancellationToken);

        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.Equal("A栋·充电桩", row.Device));
    }

    [Fact]
    public void MergesSameDeviceFilesEvenWhenTheSourceNameCarriesADuplicateSuffix()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "normal"),
            File("20260712_1TM1_b.csv", "1TM1", "2026-07-12", "anomaly"),
            File("20260712_1TM1_c.csv", "1TM1", "2026-07-12", "normal"),
        };
        var details = new[]
        {
            Detail("20260712_1TM1_b.csv", "1TM1", "2026-07-12", "中", "A相电流过大"),
        };

        var rows = DailyReportComposer.Compose(files, details, TestContext.Current.CancellationToken);

        var row = Assert.Single(rows);
        Assert.Equal("1号变压器", row.Device);
        Assert.Equal("故障", row.Conclusion);
        Assert.Equal("中｜电流过大（A相电流）", row.Summary);
    }

    private static NativeReportFileRow File(
        string sourceFile,
        string transformer,
        string date,
        string status,
        string building = "根目录") =>
        new(sourceFile, sourceFile, building, transformer, date, status);

    private static ReportDetailPreview Detail(
        string sourceFile,
        string transformer,
        string date,
        string severity,
        string issueType) =>
        new()
        {
            SourceFile = sourceFile,
            RelativePath = sourceFile,
            Building = "根目录",
            Transformer = transformer,
            Date = date,
            Severity = severity,
            IssueType = issueType,
        };
}
