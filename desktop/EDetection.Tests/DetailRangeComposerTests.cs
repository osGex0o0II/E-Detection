using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.NativeCore.Models;

namespace EDetection.Tests;

public sealed class DetailRangeComposerTests
{
    private readonly DetailRangeComposer _composer = new();

    [Fact]
    public void ContinuousHoursMergeIntoOneRange()
    {
        var details = BuildHours("1TM4", "电压过低", "2026-11-16", 8, 9, 10, 11, 12, 13);

        var groups = _composer.Compose(details, @"D:\data\电力监控系统临时文件夹");

        var group = Assert.Single(groups);
        Assert.Equal(6, group.OccurrenceCount);
        Assert.Equal("08:00–13:00", group.ClockRangeText);
        Assert.Equal("数据中心 - 1TM4", group.LocationText);
    }

    [Fact]
    public void ATwoHourGapSplitsTheRange()
    {
        var details = BuildHours("1TM4", "电压过低", "2026-11-16", 8, 9, 10, 12, 13);

        var groups = _composer.Compose(details);

        Assert.Equal(2, groups.Count);
        Assert.Equal("08:00–10:00", groups[0].ClockRangeText);
        Assert.Equal(3, groups[0].OccurrenceCount);
        Assert.Equal("12:00–13:00", groups[1].ClockRangeText);
        Assert.Equal(2, groups[1].OccurrenceCount);
    }

    [Fact]
    public void VoltageAndCurrentStayInSeparateGroups()
    {
        var details = BuildHours("1TM4", "电压过低", "2026-11-16", 8, 9)
            .Concat(BuildHours("1TM4", "电流过大", "2026-11-16", 8, 9))
            .ToList();

        var groups = _composer.Compose(details);

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, group => group.IssueKey == "电压过低");
        Assert.Contains(groups, group => group.IssueKey == "电流过大");
    }

    [Fact]
    public void DifferentTransformersAreNeverMerged()
    {
        var details = BuildHours("1TM4", "电压过低", "2026-11-16", 8, 9)
            .Concat(BuildHours("1TM5", "电压过低", "2026-11-16", 8, 9))
            .ToList();

        var groups = _composer.Compose(details);

        Assert.Equal(2, groups.Count);
        Assert.Contains(groups, group => group.Device == "1TM4");
        Assert.Contains(groups, group => group.Device == "1TM5");
    }

    [Fact]
    public void DuplicateRowsInTheSameHourCollapseIntoOneGroup()
    {
        var details = BuildHours("1TM4", "电压过低", "2026-11-16", 8, 8, 8);

        var group = Assert.Single(_composer.Compose(details));

        Assert.Equal(3, group.OccurrenceCount);
        Assert.Equal("08:00", group.ClockRangeText);
        Assert.Contains("08:00 · 3 次", group.TimeAndCountText, StringComparison.Ordinal);
    }

    [Fact]
    public void SearchTextStillCarriesTheRawIssueTypeDetailAndValue()
    {
        // IssueText is display-only.  Searching must keep matching the raw
        // native fields, including detail rows whose compact type was deduped.
        var detail = new ReportDetailPreview
        {
            Building = "根目录",
            Transformer = "1TM4",
            RelativePath = "2026-11-16.csv",
            SourceFile = "1TM4.csv",
            Date = "2026-11-16",
            Time = "8",
            Severity = "中",
            IssueType = "电压异常; 相电压不平衡",
            IssueDetail = "电压异常: 电压异常, 电压异常 | 相电压不平衡",
            IssueValue = "Uab=360.0",
        };

        var group = Assert.Single(_composer.Compose([detail]));

        Assert.Contains("电压异常; 相电压不平衡", group.SearchText, StringComparison.Ordinal);
        Assert.Contains(
            "电压异常: 电压异常, 电压异常 | 相电压不平衡",
            group.SearchText,
            StringComparison.Ordinal);
        Assert.Contains("Uab=360.0", group.SearchText, StringComparison.Ordinal);
    }

    [Fact]
    public void DedupedIssueTextKeepsTheOriginalGroupKeyAndOccurrenceCount()
    {
        var details = Enumerable.Range(8, 3)
            .Select(hour => new ReportDetailPreview
            {
                Building = "根目录",
                Transformer = "1TM4",
                RelativePath = "2026-11-16.csv",
                SourceFile = "1TM4.csv",
                Date = "2026-11-16",
                Time = hour.ToString(System.Globalization.CultureInfo.InvariantCulture),
                Severity = "中",
                IssueType = "电压异常; 相电压不平衡",
                IssueDetail = "电压异常: 电压异常, 电压异常 | 相电压不平衡",
                IssueValue = "Uab=360.0",
            })
            .ToList();

        var group = Assert.Single(_composer.Compose(details));

        Assert.Equal("电压异常; 相电压不平衡", group.IssueKey);
        Assert.Equal(3, group.OccurrenceCount);
        Assert.Equal("电压异常 · 相电压不平衡", group.IssueText);
    }

    [Fact]
    public void DifferentDatesAndUnknownTimesStaySeparate()
    {
        var differentDates = BuildHours("1TM4", "电压过低", "2026-11-16", 8, 9)
            .Concat(BuildHours("1TM4", "电压过低", "2026-11-17", 8, 9))
            .ToList();
        var unknownTimes = new[]
        {
            Detail("1TM4", "电压过低", "2026-11-16", "上午"),
            Detail("1TM4", "电压过低", "2026-11-16", "下午"),
        };

        Assert.Equal(2, _composer.Compose(differentDates).Count);
        Assert.Equal(2, _composer.Compose(unknownTimes).Count);
    }

    [Fact]
    public void CompositionIsStableAndDoesNotMutateTheSourceRows()
    {
        var details = BuildHours("1TM4", "电压过低", "2026-11-16", 8, 9, 10).ToList();
        var before = details.Select(detail => detail.Time).ToList();

        var first = _composer.Compose(details, @"D:\data\site");
        var second = _composer.Compose(details, @"D:\data\site");

        Assert.Single(first);
        Assert.Equal(first[0].OccurrenceCount, second[0].OccurrenceCount);
        Assert.Equal(first[0].TimeRangeText, second[0].TimeRangeText);
        Assert.Equal(before, details.Select(detail => detail.Time));
        Assert.Same(details[0], first[0].Details[0]);
    }

    [Fact]
    public void SixCsvRowsProduceOneGroupWithAllSources()
    {
        var details = new[]
        {
            Detail("1TM4", "电压过低", "2026-11-16", "8", "数据中心/1号配电房/08.csv"),
            Detail("1TM4", "电压过低", "2026-11-16", "9", "数据中心/1号配电房/09.csv"),
            Detail("1TM4", "电压过低", "2026-11-16", "10", "数据中心/1号配电房/10.csv"),
            Detail("1TM4", "电压过低", "2026-11-16", "11", "数据中心/1号配电房/11.csv"),
            Detail("1TM4", "电压过低", "2026-11-16", "12", "数据中心/1号配电房/12.csv"),
            Detail("1TM4", "电压过低", "2026-11-16", "13", "数据中心/1号配电房/13.csv"),
        };

        var group = Assert.Single(_composer.Compose(details, @"D:\data\数据中心"));

        Assert.Equal(6, group.OccurrenceCount);
        Assert.Equal("数据中心/1号配电房 - 1TM4", group.LocationText);
        Assert.Equal(6, group.SourceFiles.Count);
        Assert.Contains("等 6 个文件", group.SourceFileText);
        Assert.Equal("08:00–13:00", group.ClockRangeText);
    }

    [Fact]
    public void ChineseHourCellsAreParsedAndMergeIntoOneRange()
    {
        var details = new[]
        {
            Detail("1TM4", "电压过低", "2026-11-16", "8时"),
            Detail("1TM4", "电压过低", "2026-11-16", "9时"),
            Detail("1TM4", "电压过低", "2026-11-16", "10时30分"),
        };

        var group = Assert.Single(_composer.Compose(details));

        Assert.Equal("08:00–10:30", group.ClockRangeText);
        Assert.Equal(3, group.OccurrenceCount);
        Assert.Contains("08:00–10:30 · 3 次", group.TimeAndCountText, StringComparison.Ordinal);
    }

    [Fact]
    public void ChargingPilesAtTheSameLocationDoNotShareADeviceKey()
    {
        var details = new[]
        {
            Detail("充电桩", "电压过低", "2026-07-12", "8", "1号配电房/20260712_充电桩A.csv"),
            Detail("充电桩", "电压过低", "2026-07-12", "8", "1号配电房/20260712_充电桩B.csv"),
        };

        var groups = _composer.Compose(details);

        Assert.Equal(2, groups.Count);
        Assert.NotEqual(groups[0].DeviceKey, groups[1].DeviceKey);
    }

    [Fact]
    public void UnknownDateKeepsNormalizedClockWithoutInventingADate()
    {
        var details = new[]
        {
            Detail("1TM4", "电压过低", "日期未知", "8"),
            Detail("1TM4", "电压过低", "日期未知", "8"),
        };

        var groups = _composer.Compose(details);

        Assert.Equal(2, groups.Count);
        Assert.All(groups, group =>
        {
            Assert.Null(group.Start);
            Assert.Equal("", group.DateText);
            Assert.Equal("08:00", group.ClockRangeText);
            Assert.Equal("08:00", group.TimeRangeText);
            Assert.Equal("08:00 · 1 次", group.TimeAndCountText);
        });
    }

    [Fact]
    public void DescendingSortKeepsUnknownLastAndTiesStable()
    {
        var groups = new[]
        {
            Group("Beta", firstRowIndex: 1),
            Group("Alpha", firstRowIndex: 2),
            Group("", firstRowIndex: 3),
            Group("Alpha", firstRowIndex: 4),
        };

        var ascending = _composer.Sort(groups, "device", descending: false);
        var descending = _composer.Sort(groups, "device", descending: true);

        Assert.Equal([2, 4, 1, 3], ascending.Select(group => group.FirstRowIndex));
        Assert.Equal([1, 2, 4, 3], descending.Select(group => group.FirstRowIndex));
    }

    [Fact]
    public void TimeSortKeepsUnknownLastAndSameTimestampRowsStable()
    {
        var knownA = Group("A", firstRowIndex: 1) with { Start = new DateTime(2026, 11, 16, 8, 0, 0) };
        var knownB = Group("B", firstRowIndex: 2) with { Start = new DateTime(2026, 11, 16, 8, 0, 0) };
        var knownC = Group("C", firstRowIndex: 3) with { Start = new DateTime(2026, 11, 16, 9, 0, 0) };
        var unknown = Group("D", firstRowIndex: 4);
        var groups = new[] { knownA, unknown, knownB, knownC };

        var newestFirst = _composer.Sort(groups, "time", descending: false);
        var oldestFirst = _composer.Sort(groups, "time", descending: true);

        Assert.Equal([3, 1, 2, 4], newestFirst.Select(group => group.FirstRowIndex));
        Assert.Equal([1, 2, 3, 4], oldestFirst.Select(group => group.FirstRowIndex));
    }

    [Fact]
    public void UnknownDeviceKeepsTheSameKeyAcrossDays()
    {
        var details = new[]
        {
            Detail("20260712_未知柜", "电压过低", "2026-07-12", "8", "20260712_未知柜.csv"),
            Detail("20260713_未知柜", "电压过低", "2026-07-13", "8", "20260713_未知柜.csv"),
        };

        var groups = _composer.Compose(details);

        Assert.Equal(2, groups.Count);
        Assert.Equal(groups[0].DeviceKey, groups[1].DeviceKey);
    }

    private static DetailRangeGroup Group(string device, int firstRowIndex) => new()
    {
        Device = device,
        DeviceKey = device,
        IssueKey = "电压过低",
        FirstRowIndex = firstRowIndex,
    };

    private static List<ReportDetailPreview> BuildHours(
        string device,
        string issue,
        string date,
        params int[] hours) =>
        hours.Select(hour => Detail(
                device,
                issue,
                date,
                hour.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .ToList();

    private static ReportDetailPreview Detail(
        string device,
        string issue,
        string date,
        string time,
        string relativePath = "") =>
        new()
        {
            Building = "根目录",
            Transformer = device,
            RelativePath = string.IsNullOrWhiteSpace(relativePath) ? $"{date}.csv" : relativePath,
            SourceFile = $"数据中心{device}变压器运行日报_{date}.csv",
            Date = date,
            Time = time,
            Severity = "中",
            IssueType = issue,
            IssueDetail = issue,
            IssueValue = "Uab=360.0",
            RecommendedAction = "检查电压采样",
        };
}
