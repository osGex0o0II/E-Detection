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
        Assert.Equal("1TM", row.Device);
        Assert.Equal("1TM", row.DeviceId);
        Assert.Equal(new DateTime(2026, 7, 12), row.Date);
        Assert.Equal("故障", row.Conclusion);
        Assert.Equal("中｜电压过低（A相电压）", row.Summary);
        Assert.Equal("中", row.Severity);
        Assert.Equal(1, row.AnomalyCount);
        Assert.Equal("异常", row.DataQuality);
        Assert.Contains("1TM", row.Location, StringComparison.Ordinal);
        Assert.Contains("20260712_1TM_b.csv", row.SourceFiles, StringComparison.Ordinal);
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
        Assert.Equal(3, row.AnomalyCount);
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
                ("1TM", new DateTime(2026, 7, 12), "故障"),
                ("2TM", new DateTime(2026, 7, 12), "故障"),
                ("3TM", new DateTime(2026, 7, 13), "故障"),
                ("1TM", new DateTime(2026, 7, 13), "正常"),
                ("normal", (DateTime?)null, "正常"),
            ],
            rows.Select(row => (row.Device, row.Date, row.Conclusion)).ToArray());
    }

    [Fact]
    public void NormalRowsUseTheDashSummaryAndReportRawDeviceIds()
    {
        var files = new[]
        {
            File("20260712_1TM.csv", "1TM", "2026-07-12", "normal", building: "A栋"),
            File("20260712_充电桩.csv", "充电桩", "2026-07-12", "normal"),
            File("20260712_unknown.csv", "unknown", "2026-07-12", "normal"),
        };

        var rows = DailyReportComposer.Compose(files, [], TestContext.Current.CancellationToken);

        Assert.Equal(3, rows.Count);
        Assert.Equal("1TM", rows[0].Device);
        Assert.Equal("—", rows[0].Summary);
        Assert.Contains("A栋", rows[0].Location, StringComparison.Ordinal);
        Assert.Equal("unknown", rows[1].Device);
        Assert.Equal("充电桩", rows[2].Device);
        Assert.All(rows, row => Assert.Equal("正常", row.Conclusion));
        Assert.All(rows, row => Assert.Equal("数据不完整", row.DataQuality));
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
        Assert.Contains(rows, row => row.Device == "unknown-a" && row.FriendlyDevice == "未命名设备");
        Assert.Contains(rows, row => row.Device == "unknown-b" && row.FriendlyDevice == "未命名设备");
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
        Assert.Contains(rows, row => row.Device == "充电桩A");
        Assert.Contains(rows, row => row.Device == "充电桩B");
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
        Assert.Contains(rows, row => row.Device == "1TM1" && row.FriendlyDevice == "1号变压器");
        Assert.Contains(rows, row => row.Device == "1TM2" && row.FriendlyDevice == "1号变压器");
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
        Assert.All(rows, row => Assert.Equal("充电桩", row.Device));
        Assert.Contains(rows, row => row.Location.Contains("P1", StringComparison.Ordinal));
        Assert.Contains(rows, row => row.Location.Contains("P2", StringComparison.Ordinal));
        Assert.Equal(2, rows.Select(row => row.DeviceKey).Distinct(StringComparer.Ordinal).Count());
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
        Assert.Equal("1TM1", row.Device);
        Assert.Equal("故障", row.Conclusion);
        Assert.Equal("中｜电流过大（A相电流）", row.Summary);
        Assert.Equal("20260712_1TM1.csv；20260712_1TM1_b.csv；20260712_1TM1_c.csv", row.SourceFiles);
    }

    [Fact]
    public void DeviceDisplayNamePrefersTheRawIdAndOnlyUsesExplicitAliases()
    {
        Assert.Equal("1TM4", DailyReportComposer.BuildDeviceDisplayName("根目录", "1TM4"));
        Assert.Equal(
            "4号变压器（1TM4）",
            DailyReportComposer.BuildDeviceDisplayName("根目录", "1TM4", alias: "4号变压器"));
        Assert.Equal(
            "充电桩A",
            DailyReportComposer.BuildDeviceDisplayName("根目录", "充电桩", "20260712_充电桩A.csv"));
    }

    [Fact]
    public void LocationUsesTheSharedFormatterAndNeverTheNativeRootMarker()
    {
        var files = new[]
        {
            File(
                "A栋/P1/20260712_1TM4.csv",
                "1TM4",
                "2026-07-12",
                "normal",
                building: "A栋"),
        };

        var rows = DailyReportComposer.Compose(
            files,
            [],
            @"D:\data\site",
            TestContext.Current.CancellationToken);

        var row = Assert.Single(rows);
        Assert.Contains("site", row.Location, StringComparison.Ordinal);
        Assert.Contains("A栋/P1", row.Location, StringComparison.Ordinal);
        Assert.Contains("1TM4", row.Location, StringComparison.Ordinal);
        Assert.DoesNotContain("根目录", row.Location, StringComparison.Ordinal);
        Assert.DoesNotContain(@"D:\", row.Location, StringComparison.Ordinal);
    }

    [Fact]
    public void NormalRowsKeepMinAverageMaxMetricsForTheReport()
    {
        var files = new[]
        {
            File(
                "20260712_1TM1.csv",
                "1TM1",
                "2026-07-12",
                "normal",
                metrics:
                [
                    Metric("Uab", "V", 360, 380, 410, 353, 430, sampleCount: 2),
                ]),
        };

        var rows = DailyReportComposer.Compose(files, [], TestContext.Current.CancellationToken);

        var row = Assert.Single(rows);
        Assert.Equal("正常", row.Conclusion);
        Assert.Equal("正常", row.DataQuality);
        Assert.Equal(0, row.AnomalyCount);
        Assert.Contains("Uab 360/380/410 V", row.KeyMetrics, StringComparison.Ordinal);
        var metric = Assert.Single(row.Metrics);
        Assert.Equal(360, metric.Minimum);
        Assert.Equal(380, metric.Average);
        Assert.Equal(410, metric.Maximum);
        Assert.Equal(2, metric.SampleCount);
        Assert.Equal("正常", metric.Verdict);
    }

    [Fact]
    public void MissingOrInvalidMeasurementsAreReportedAsIncompleteData()
    {
        var files = new[]
        {
            File(
                "20260712_1TM1.csv",
                "1TM1",
                "2026-07-12",
                "normal",
                metrics:
                [
                    Metric("Uab", "V", null, null, null, 353, 430, sampleCount: 0, invalidCount: 1, missingCount: 1),
                ]),
        };

        var rows = DailyReportComposer.Compose(files, [], TestContext.Current.CancellationToken);

        var row = Assert.Single(rows);
        Assert.Equal("数据不完整", row.DataQuality);
        Assert.Equal("—", row.KeyMetrics);
    }

    private static NativeReportFileRow File(
        string sourceFile,
        string transformer,
        string date,
        string status,
        string building = "根目录",
        IReadOnlyList<ReportMetricSummary>? metrics = null) =>
        new(
            sourceFile,
            sourceFile,
            building,
            transformer,
            date,
            status,
            Metrics: metrics);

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

    private static ReportMetricSummary Metric(
        string name,
        string unit,
        double? minimum,
        double? average,
        double? maximum,
        double? lower = null,
        double? upper = null,
        int sampleCount = 1,
        int invalidCount = 0,
        int missingCount = 0,
        string sourceFile = "source.csv") =>
        new(
            name,
            unit,
            minimum,
            average,
            maximum,
            sampleCount,
            invalidCount,
            missingCount,
            0,
            lower,
            upper,
            "",
            "",
            "正常",
            sourceFile);
}
