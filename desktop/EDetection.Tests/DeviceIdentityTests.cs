using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class DeviceIdentityTests
{
    [Fact]
    public void NumberedTransformersKeepTheirRawId()
    {
        var identity1 = DeviceIdentity.Resolve(
            "20260712_1TM1.csv",
            "A栋/20260712_1TM1.csv",
            "根目录",
            "1TM1");
        var identity2 = DeviceIdentity.Resolve(
            "20260712_1TM2.csv",
            "A栋/20260712_1TM2.csv",
            "根目录",
            "1TM2");

        Assert.Contains("1TM1", identity1, StringComparison.Ordinal);
        Assert.Contains("1TM2", identity2, StringComparison.Ordinal);
        Assert.NotEqual(identity1, identity2);
    }

    [Fact]
    public void SameTransformerInDifferentBusinessLocationsStaysSeparate()
    {
        var dataCenter = DeviceIdentity.Resolve(
            "数据中心1TM4变压器运行日报_2026_12_12.csv",
            "数据中心1TM4变压器运行日报_2026_12_12.csv",
            "根目录",
            "1TM4");
        var office = DeviceIdentity.Resolve(
            "综合楼1TM4变压器运行日报_2026_12_12.csv",
            "综合楼1TM4变压器运行日报_2026_12_12.csv",
            "根目录",
            "1TM4");

        Assert.Contains("数据中心", dataCenter, StringComparison.Ordinal);
        Assert.Contains("综合楼", office, StringComparison.Ordinal);
        Assert.NotEqual(dataCenter, office);
    }

    [Fact]
    public void NumberedTransformersInDeepDifferentDirectoriesStaySeparate()
    {
        var first = DeviceIdentity.Resolve(
            "1TM4.csv",
            "A/B/C/1TM4.csv",
            "根目录",
            "1TM4");
        var second = DeviceIdentity.Resolve(
            "1TM4.csv",
            "A/B/D/1TM4.csv",
            "根目录",
            "1TM4");

        Assert.Contains("A/B/C", first, StringComparison.Ordinal);
        Assert.Contains("A/B/D", second, StringComparison.Ordinal);
        Assert.NotEqual(first, second);
    }

    [Fact]
    public void TopLevelDatedPrefixKeepsSameIdentityAcrossDays()
    {
        var first = DeviceIdentity.Resolve(
            "数据中心_2026-07-12_1TM4变压器运行日报.csv",
            "数据中心_2026-07-12_1TM4变压器运行日报.csv",
            "根目录",
            "1TM4");
        var second = DeviceIdentity.Resolve(
            "数据中心_2026-07-13_1TM4变压器运行日报.csv",
            "数据中心_2026-07-13_1TM4变压器运行日报.csv",
            "根目录",
            "1TM4");

        Assert.Equal(first, second);
        Assert.Equal(
            "数据中心 - 1TM4",
            LocationDisplayFormatter.FormatBusinessDevice(
                "数据中心_2026-07-12_1TM4变压器运行日报.csv",
                "数据中心_2026-07-12_1TM4变压器运行日报.csv",
                "根目录",
                "1TM4"));
    }

    [Fact]
    public void InvalidEightDigitSerialIsNotStrippedFromIdentity()
    {
        var first = DeviceIdentity.Resolve(
            "00000001_高压柜.csv",
            "00000001_高压柜.csv",
            "根目录",
            "00000001_高压柜");
        var second = DeviceIdentity.Resolve(
            "00000002_高压柜.csv",
            "00000002_高压柜.csv",
            "根目录",
            "00000002_高压柜");

        Assert.NotEqual(first, second);
        Assert.Equal("00000001_高压柜", ReportDateText.StripDateTokens("00000001_高压柜"));
        Assert.Equal("00000002_高压柜", ReportDateText.StripDateTokens("00000002_高压柜"));
    }

    [Theory]
    [InlineData("20260712", "2026-07-13")]
    [InlineData("2026_07_12", "2026/07/13")]
    [InlineData("2026.07.12", "2026年7月13日")]
    [InlineData("2026年7月12日", "20260713")]
    public void StripDateTokensRemovesEveryValidDateSpellingAnywhere(string firstToken, string secondToken)
    {
        Assert.Equal(
            ReportDateText.StripDateTokens($"数据中心_{firstToken}_1TM4"),
            ReportDateText.StripDateTokens($"数据中心_{secondToken}_1TM4"));
        Assert.Equal("数据中心_1TM4", ReportDateText.StripDateTokens($"数据中心_{firstToken}_1TM4"));
    }

    [Fact]
    public void ChargingPilesInTheSameFolderStaySeparate()
    {
        var pileA = DeviceIdentity.Resolve(
            "20260712_充电桩A.csv",
            "1号配电房/20260712_充电桩A.csv",
            "根目录",
            "充电桩");
        var pileB = DeviceIdentity.Resolve(
            "20260712_充电桩B.csv",
            "1号配电房/20260712_充电桩B.csv",
            "根目录",
            "充电桩");

        Assert.NotEqual(pileA, pileB);
        Assert.Contains("1号配电房", pileA, StringComparison.Ordinal);
        Assert.Contains("充电桩A", pileA, StringComparison.Ordinal);
        Assert.Contains("充电桩B", pileB, StringComparison.Ordinal);
    }

    [Fact]
    public void UnknownDeviceKeepsOneIdentityAcrossDailyExports()
    {
        var firstDay = DeviceIdentity.Resolve(
            "20260712_未知柜.csv",
            "20260712_未知柜.csv",
            "根目录",
            "20260712_未知柜");
        var secondDay = DeviceIdentity.Resolve(
            "20260713_未知柜.csv",
            "20260713_未知柜.csv",
            "根目录",
            "20260713_未知柜");

        Assert.Equal(firstDay, secondDay);
    }

    [Theory]
    [InlineData("20260712_未知柜.csv", "未知柜_20260712.csv")]
    [InlineData("2026-07-12_未知柜.csv", "2026-07-13_未知柜.csv")]
    [InlineData("2026年7月12日_未知柜.csv", "2026_07_13_未知柜.csv")]
    public void DateStrippingIgnoresSupportedSpellings(string firstFile, string secondFile)
    {
        var first = DeviceIdentity.Resolve(firstFile, firstFile, "根目录", "未知");
        var second = DeviceIdentity.Resolve(secondFile, secondFile, "根目录", "未知");

        Assert.Equal(first, second);
        Assert.Contains("未知柜", first, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildDeviceSummaries_KeepsTwoChargingPilesAtOneLocationSeparate()
    {
        var details = new[]
        {
            Detail("1号配电房/20260712_充电桩A.csv", "充电桩", "2026-07-12"),
            Detail("1号配电房/20260712_充电桩B.csv", "充电桩", "2026-07-12"),
        };

        var summaries = ReportComposer.Summarize(details, CancellationToken.None).Devices.Select(g => g.Summary).ToList();

        Assert.Equal(2, summaries.Count);
        Assert.All(summaries, summary =>
        {
            Assert.Equal("1号配电房", summary.Building);
            Assert.Equal("1号配电房", summary.BusinessLocation);
            Assert.Equal("充电桩", summary.Transformer);
        });
    }

    [Fact]
    public void BuildDeviceSummaries_MergesOneUnknownDeviceAcrossTwoDays()
    {
        var details = new[]
        {
            Detail("20260712_未知柜.csv", "20260712_未知柜", "2026-07-12"),
            Detail("20260713_未知柜.csv", "20260713_未知柜", "2026-07-13"),
        };

        var summary = Assert.Single(
            ReportComposer.Summarize(details, CancellationToken.None).Devices.Select(g => g.Summary).ToList());

        Assert.Equal(2, summary.AnomalyRecords);
        Assert.Equal("根目录", summary.Building);
        Assert.Equal("根目录", summary.BusinessLocation);
    }

    [Fact]
    public void BuildDeviceSummaries_DoesNotMergeNumberedTransformers()
    {
        var details = new[]
        {
            Detail("20260712_1TM1.csv", "1TM1", "2026-07-12"),
            Detail("20260712_1TM2.csv", "1TM2", "2026-07-12"),
        };

        var summaries = ReportComposer.Summarize(details, CancellationToken.None).Devices.Select(g => g.Summary).ToList();

        Assert.Equal(2, summaries.Count);
        Assert.Equal(["1TM1", "1TM2"], summaries.Select(summary => summary.Transformer));
        Assert.All(summaries, summary =>
        {
            Assert.Equal("根目录", summary.Building);
            Assert.Equal("根目录", summary.BusinessLocation);
        });
    }

    [Fact]
    public void BuildDeviceSummaries_RootTitleShowsOnlyTheDeviceId()
    {
        var details = new[]
        {
            Detail("20260712_1TM4.csv", "1TM4", "2026-07-12"),
        };

        var summary = Assert.Single(
            ReportComposer.Summarize(details, CancellationToken.None).Devices.Select(g => g.Summary).ToList());

        Assert.Equal("1TM4", summary.Title);
        Assert.DoesNotContain("根目录", summary.Title, StringComparison.Ordinal);
    }

    [Fact]
    public void ReportDeviceSummary_TitleIgnoresRootAndEmptyBusinessLocation()
    {
        var root = new ReportDeviceSummary
        {
            Building = "根目录",
            BusinessLocation = "根目录",
            Transformer = "1TM4",
        };
        var empty = new ReportDeviceSummary
        {
            Building = "根目录",
            BusinessLocation = "",
            Transformer = "1TM4",
        };
        var nested = new ReportDeviceSummary
        {
            Building = "1号配电房",
            BusinessLocation = "1号配电房",
            Transformer = "1TM4",
        };

        Assert.Equal("1TM4", root.Title);
        Assert.Equal("1TM4", empty.Title);
        Assert.Equal("1号配电房 - 1TM4", nested.Title);

        var legacyBuildingOnly = new ReportDeviceSummary
        {
            Building = "数据中心",
            BusinessLocation = "",
            Transformer = "1TM4",
        };
        var rootBuilding = new ReportDeviceSummary
        {
            Building = "根目录",
            BusinessLocation = "根目录",
            Transformer = "1TM4",
        };

        Assert.Equal("数据中心 - 1TM4", legacyBuildingOnly.Title);
        Assert.Equal("1TM4", rootBuilding.Title);
    }

    [Fact]
    public void OverviewHighRiskRowKeepsOnlyValidLocationSegments()
    {
        var summary = new DetectionBackendEvent
        {
            HighRiskDevices =
            [
                new ReportDeviceSummary
                {
                    Building = "根目录",
                    BusinessLocation = "根目录",
                    DevicePath = "根目录",
                    Transformer = "1TM4",
                    AnomalyRecords = 1,
                },
                new ReportDeviceSummary
                {
                    Building = "数据中心/1号配电房",
                    BusinessLocation = "数据中心/1号配电房",
                    DevicePath = "数据中心/1号配电房/深层",
                    Transformer = "2TM1",
                    AnomalyRecords = 2,
                },
                new ReportDeviceSummary
                {
                    Building = "数据中心/1号配电房",
                    BusinessLocation = "数据中心/1号配电房",
                    DevicePath = "数据中心/1号配电房",
                    Transformer = "3TM1",
                    AnomalyRecords = 3,
                },
            ],
        };

        var rows = ReportComposer.BuildOverviewRows(summary, "2026-07-14 10:00:00");
        var deviceRows = rows.Skip(12).Select(row => row[0]?.ToString() ?? "").ToList();

        Assert.Equal(
            [
                "1TM4",
                "数据中心/1号配电房 / 2TM1 (数据中心/1号配电房/深层)",
                "数据中心/1号配电房 / 3TM1",
            ],
            deviceRows);
        Assert.DoesNotContain(deviceRows, row => row.Contains("根目录", StringComparison.Ordinal));
    }

    private static ReportDetailPreview Detail(
        string relativePath,
        string transformer,
        string date) =>
        new()
        {
            Building = "根目录",
            Transformer = transformer,
            RelativePath = relativePath,
            SourceFile = Path.GetFileName(relativePath),
            Date = date,
            Time = "01:00",
            Severity = "中",
            IssueType = "电压过低",
            IssueDetail = "A相电压过低",
            IssueValue = "Uab=320.0",
            RecommendedAction = "复核电压采样",
        };
}
