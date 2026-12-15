using System.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.NativeCore.Models;

namespace EDetection.Tests;

public sealed class ReportDetailPreviewModelTests
{
    [Theory]
    [InlineData("2026-11-16", "7", "2026-11-16 07:00")]
    [InlineData("2026-11-16", "07", "2026-11-16 07:00")]
    [InlineData("2026-11-16", "7:30", "2026-11-16 07:30")]
    [InlineData("2026-11-16", "7:30:45", "2026-11-16 07:30")]
    [InlineData("2026-11-16", "13:05", "2026-11-16 13:05")]
    [InlineData("2026-11-16", "8时", "2026-11-16 08:00")]
    [InlineData("2026-11-16", "0时", "2026-11-16 00:00")]
    [InlineData("2026-11-16", "23时", "2026-11-16 23:00")]
    [InlineData("2026-11-16", "8时30分", "2026-11-16 08:30")]
    [InlineData("2026-11-16", "8点", "2026-11-16 08:00")]
    [InlineData("2026-11-16", "8点05分", "2026-11-16 08:05")]
    public void TimeText_NormalizesHourCellsToClockText(string date, string time, string expected)
    {
        var detail = new ReportDetailPreview { Date = date, Time = time };

        Assert.Equal(expected, detail.TimeText);
    }

    [Fact]
    public void TimeText_DropsPlaceholderDateInsteadOfPrintingIt()
    {
        // Files without a date in the name carried the literal 日期未知 and
        // every row read "日期未知 7时".
        var unknown = new ReportDetailPreview { Date = "日期未知", Time = "7" };
        var dash = new ReportDetailPreview { Date = "-", Time = "9" };

        Assert.Equal("07:00", unknown.TimeText);
        Assert.Equal("09:00", dash.TimeText);
    }

    [Fact]
    public void TimeText_FallsBackToSourceFileWhenNothingIsParsable()
    {
        var detail = new ReportDetailPreview
        {
            Date = "日期未知",
            Time = "-",
            SourceFile = "sample.csv",
        };

        Assert.Equal("sample.csv", detail.TimeText);
    }

    [Fact]
    public void TimeText_KeepsUnrecognizedTimeVerbatim()
    {
        var detail = new ReportDetailPreview { Date = "2026-11-16", Time = "上午" };

        Assert.Equal("2026-11-16 上午", detail.TimeText);
    }

    [Fact]
    public void RecentReport_CopyUsesReadableUnits()
    {
        var empty = new RecentReport
        {
            TotalFiles = 0,
            AnomalyRecords = 0,
            AnomalyFiles = 0,
            DurationSeconds = 12.34,
        };
        var completed = new RecentReport
        {
            TotalFiles = 2,
            ProcessedFiles = 2,
            AnomalyRecords = 3,
            AnomalyFiles = 1,
        };

        Assert.Equal("0 异常 · 0 异常文件", empty.Summary);
        Assert.Contains("用时 12秒", empty.RunMetaText, StringComparison.Ordinal);
        Assert.Equal("3 异常 · 1 异常文件 · 2/2 文件", completed.Summary);
    }

    [Theory]
    [InlineData(0.8, "800毫秒")]
    [InlineData(0.001, "1毫秒")]
    [InlineData(0.9999, "999毫秒")]
    [InlineData(1.5, "2秒")]
    public void RecentReport_ShortDurationMatchesTelemetryFormatter(double seconds, string expected)
    {
        var report = new RecentReport
        {
            CreatedAt = "2026-12-15 14:30",
            DurationSeconds = seconds,
        };

        Assert.Contains($"用时 {expected}", report.RunMetaText, StringComparison.Ordinal);
        Assert.DoesNotContain("0.0 秒", report.RunMetaText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(1, "1秒")]
    [InlineData(59.4, "59秒")]
    [InlineData(60, "1分0秒")]
    [InlineData(90, "1分30秒")]
    [InlineData(3600, "1小时0分")]
    [InlineData(3660, "1小时1分")]
    public void RecentReport_LongDurationMatchesTelemetryFormatter(double seconds, string expected)
    {
        var report = new RecentReport
        {
            CreatedAt = "2026-12-15 14:30",
            DurationSeconds = seconds,
        };

        Assert.Contains($"用时 {expected}", report.RunMetaText, StringComparison.Ordinal);
        Assert.DoesNotContain("秒 秒", report.RunMetaText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void RecentReport_InvalidDurationIsOmittedInsteadOfThrowing(double seconds)
    {
        var report = new RecentReport
        {
            CreatedAt = "2026-12-15 14:30",
            SkippedFiles = 2,
            DurationSeconds = seconds,
        };

        Assert.DoesNotContain("用时", report.RunMetaText, StringComparison.Ordinal);
        Assert.Contains("跳过 2", report.RunMetaText, StringComparison.Ordinal);
        Assert.False(report.RunMetaText.StartsWith(" · ", StringComparison.Ordinal));
    }

    [Fact]
    public void RecentReport_DetectionTimePrefersCompletedAtAndFallsBackToCreatedAt()
    {
        var completed = new RecentReport
        {
            CreatedAt = "2026-12-15 14:00",
            CompletedAt = "2026-12-15 14:30:45",
        };
        var createdOnly = new RecentReport { CreatedAt = "2026-12-15 14:00" };
        var missing = new RecentReport();

        Assert.Equal("2026-12-15 14:30", completed.DetectionTimeText);
        Assert.Equal("2026-12-15 14:00", createdOnly.DetectionTimeText);
        Assert.Equal("检测时间未知", missing.DetectionTimeText);
    }

    [Fact]
    public void RecentReport_InvalidCompletedAtFallsBackToCreatedAtAndNeverShowsGarbage()
    {
        var fallback = new RecentReport
        {
            CreatedAt = "2026-12-15 14:00",
            CompletedAt = "not-a-date",
        };
        var bothInvalid = new RecentReport
        {
            CreatedAt = "garbage",
            CompletedAt = "also garbage",
        };

        Assert.Equal("2026-12-15 14:00", fallback.DetectionTimeText);
        Assert.Equal("检测时间未知", bothInvalid.DetectionTimeText);
        Assert.DoesNotContain("garbage", bothInvalid.DetectionTimeText, StringComparison.Ordinal);
    }

    [Fact]
    public void RecentReport_RunIdIsNotSerialized()
    {
        var report = new RecentReport { Path = "report.xlsx", RunId = "run-1" };
        var json = System.Text.Json.JsonSerializer.Serialize(report);

        Assert.DoesNotContain("RunId", json, StringComparison.Ordinal);
    }

    [Fact]
    public void RecentReport_IsLatest_RaisesStatusTextNotification()
    {
        var report = new RecentReport();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)report).PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        report.IsLatest = true;

        // The "最新 · " prefix lives in StatusText, so a notification for
        // IsLatest alone left the label stale in the history list.
        Assert.Contains(nameof(RecentReport.StatusText), changed);
    }

    [Fact]
    public void RecentReport_IsLatest_DoesNotNotifyWhenUnchanged()
    {
        var report = new RecentReport { IsLatest = true };
        var changed = new List<string?>();
        ((INotifyPropertyChanged)report).PropertyChanged += (_, args) => changed.Add(args.PropertyName);

        report.IsLatest = true;

        Assert.Empty(changed);
    }

    [Fact]
    public void RecentReport_StatusText_PrefixesOnlyTheLatestReport()
    {
        var latest = new RecentReport { IsLatest = true };
        var older = new RecentReport();

        Assert.StartsWith("最新 · ", latest.StatusText, StringComparison.Ordinal);
        Assert.DoesNotContain("最新", older.StatusText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(
        "数据恒定; CT极性异常",
        "数据恒定 | CT极性异常",
        "数据恒定 · CT极性异常")]
    [InlineData(
        "电压异常; 相电压不平衡",
        "电压异常: 电压异常, 电压异常 | 相电压不平衡",
        "电压异常 · 相电压不平衡")]
    [InlineData(
        "电压异常; 相电压不平衡; 数据恒定",
        "电压异常: 电压异常, 电压异常 | 相电压不平衡 | 数据恒定",
        "电压异常 · 相电压不平衡 · 数据恒定")]
    public void IssueText_MergesTheThreeScreenshotSegmentsWithoutRepeating(
        string type,
        string detail,
        string expected)
    {
        var row = new ReportDetailPreview { IssueType = type, IssueDetail = detail };

        Assert.Equal(expected, row.IssueText);
        Assert.DoesNotContain(" · 电压异常 · 电压异常", row.IssueText, StringComparison.Ordinal);
        Assert.DoesNotContain(" · CT极性异常 · CT极性异常", row.IssueText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("电压异常", "电压异常: 电压异常, 电压异常", "电压异常")]
    [InlineData("电压异常", "电压异常：电压异常，电压异常", "电压异常")]
    [InlineData("数据恒定", "数据恒定: 数据恒定、数据恒定", "数据恒定")]
    public void IssueText_DropsItemsThatOnlyRepeatTheirLabel(
        string type,
        string detail,
        string expected)
    {
        var row = new ReportDetailPreview { IssueType = type, IssueDetail = detail };

        Assert.Equal(expected, row.IssueText);
    }

    [Theory]
    [InlineData("电流过大", "电流过大: A相 1200.0A", "电流过大: A相 1200.0A")]
    [InlineData("电压过低", "电压过低: A320.0V", "电压过低: A320.0V")]
    [InlineData("A相电压过低", "电压过低: A320.0V", "A相电压过低: 320.0V")]
    [InlineData("电压过低(A/B相)", "电压过低: A320.0V, B360.0V", "电压过低(A/B相): A320.0V, B360.0V")]
    [InlineData(
        "A相电压过低; B相电压过低",
        "电压过低: A320.0V, B360.0V",
        "A相电压过低: 320.0V · B相电压过低: 360.0V")]
    public void IssueText_KeepsPhaseValuesAndMeasurementPoints(
        string type,
        string detail,
        string expected)
    {
        var row = new ReportDetailPreview { IssueType = type, IssueDetail = detail };

        Assert.Equal(expected, row.IssueText);
    }

    [Theory]
    [InlineData("ＣＴ极性异常", "ct极性异常：ＣＴ极性异常", "CT极性异常")]
    [InlineData("CT极性异常", "CT极性异常", "CT极性异常")]
    [InlineData("电压异常", "电压异常: 电压异常", "电压异常")]
    public void IssueText_MatchesFullWidthAndCaseInsensitiveSegments(
        string type,
        string detail,
        string expected)
    {
        var row = new ReportDetailPreview { IssueType = type, IssueDetail = detail };

        Assert.Equal(expected, row.IssueText);
    }

    [Fact]
    public void IssueText_MergesPerPhasePtItemsWithoutLosingTheirDeviations()
    {
        var row = new ReportDetailPreview
        {
            IssueType = "A相电压疑似PT接线异常; B相电压疑似PT接线异常",
            IssueDetail = "电压疑似PT接线异常: A偏差35.0%, B偏差32.0% | 电压过低: A320.0V",
        };

        Assert.Equal(
            "A相电压疑似PT接线异常: 偏差35.0% · B相电压疑似PT接线异常: 偏差32.0% · 电压过低: A320.0V",
            row.IssueText);
    }

    [Fact]
    public void IssueText_KeepsConstantAndFreezeAsSeparateLabels()
    {
        var row = new ReportDetailPreview
        {
            IssueType = "数据恒定; 数据冻结",
            IssueDetail = "数据恒定 | 数据冻结",
        };

        Assert.Equal("数据恒定 · 数据冻结", row.IssueText);
    }

    [Theory]
    [InlineData(
        "电压异常; 相电压不平衡; 数据恒定; +2类",
        "电压异常 | 相电压不平衡 | 数据恒定 | 电流过大 | CT极性异常",
        "电压异常 · 相电压不平衡 · 数据恒定 · 电流过大 · CT极性异常")]
    [InlineData(
        "电压异常; 相电压不平衡; 数据恒定; +2类",
        "电压异常 | 相电压不平衡 | 数据恒定",
        "电压异常 · 相电压不平衡 · 数据恒定 · +2类")]
    public void IssueText_DropsThePlusCountOnlyWhenDetailListsEveryFamily(
        string type,
        string detail,
        string expected)
    {
        var row = new ReportDetailPreview { IssueType = type, IssueDetail = detail };

        Assert.Equal(expected, row.IssueText);
    }

    [Theory]
    [InlineData("电压异常; +2147483648类", "电压异常", "电压异常")]
    [InlineData("电压异常; +999999999999999999999999类", "电压异常", "电压异常")]
    [InlineData("电压异常; +2147483647类", "电压异常", "电压异常 · +2147483647类")]
    public void IssueText_HandlesHugePlusCountsWithoutOverflow(
        string type,
        string detail,
        string expected)
    {
        var row = new ReportDetailPreview { IssueType = type, IssueDetail = detail };

        Assert.Equal(expected, row.IssueText);
    }

    [Fact]
    public void ReportDetailPreview_InternalMarkersAreNotSerialized()
    {
        var row = new ReportDetailPreview
        {
            IssueType = "电压异常; 相电压不平衡; 电流过大; +2类",
            SourceIssueTypes = ["电压异常", "相电压不平衡", "电流过大", "数据恒定"],
            ConstantColumns = ["Uab", "Ubc"],
        };

        var json = System.Text.Json.JsonSerializer.Serialize(row);

        Assert.DoesNotContain("SourceIssueTypes", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ConstantColumns", json, StringComparison.Ordinal);
        Assert.DoesNotContain("数据恒定", json, StringComparison.Ordinal);
    }

    [Fact]
    public void SourceIssueTypes_MarkTruncatedConstantRows()
    {
        var row = new ReportDetailPreview
        {
            IssueType = "电流过大; 电流不平衡; CT极性异常; +3类",
            IssueDetail = "电流过大 | 电流不平衡 | CT极性异常",
            SourceIssueTypes = ["电流过大", "电流不平衡", "CT极性异常", "功率因数过低", "温度异常", "数据恒定"],
        };

        Assert.DoesNotContain("数据恒定", row.IssueType, StringComparison.Ordinal);
        Assert.Equal("电流过大 · 电流不平衡 · CT极性异常 · +3类", row.IssueText);
        Assert.Contains("数据恒定", row.SourceIssueTypes, StringComparer.Ordinal);
    }
}
