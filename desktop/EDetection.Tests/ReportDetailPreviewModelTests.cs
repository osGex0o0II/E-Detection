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
        Assert.Contains("用时 12.3 秒", empty.RunMetaText, StringComparison.Ordinal);
        Assert.Equal("3 异常 · 1 异常文件 · 2/2 文件", completed.Summary);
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
}
