using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Detection;
using Xunit;

namespace EDetection.Tests;

public sealed class DetailEvidenceTests
{
    [Fact]
    public void HourlyReadingsKeepZeroAndRejectConflictingHours()
    {
        var values = new Dictionary<string, double> { ["Ubc"] = 381, ["Ia"] = 0, ["Ic"] = 17 };
        var day = PhaseDay.Capture([("00:00", values), ("0", values), ("23:00", values)], new());
        var text = DetailEvidence.FormatHourlyReadings(day);
        Assert.StartsWith("00:00", text);
        Assert.Equal(24, text.Split("线电压 (V)").Length - 1);
        var last = text.IndexOf("23:00", StringComparison.Ordinal);
        Assert.DoesNotContain("381", text[..last]);
        Assert.Contains("Uab 缺测   Ubc 381   Uca 缺测", text[last..]);
        Assert.EndsWith("Ia 0   Ib 缺测   Ic 17", text);
    }

    [Fact]
    public void LegacyRowsDoNotInventThresholdsOrValues()
    {
        var text = DetailEvidence.Format(new DetailRangeGroup
        {
            Device = "TM1",
            Details = [new ReportDetailPreview { SourceFile = "TM1.csv", IssueType = "电压异常" }],
        });
        Assert.Contains("未保存判定阈值", text);
        Assert.Contains("无逐点采样快照", text);
        Assert.Contains("暂无可比记录", text);
        Assert.DoesNotContain("353", text);
    }

    [Fact]
    public void IntervalRetainsBothReadingsAndRecordedReference()
    {
        ReportDetailPreview Sample(string hour, double voltage) => new()
        {
            Time = hour,
            SourceFile = "TM4.csv",
            IssueType = "电压异常",
            RuleEvidence = "线电压低于 350 V",
            HistoryEvidence = "中位数 382 V",
            ReportValues = new() { ["Uab"] = voltage },
        };
        var text = DetailEvidence.Format(new DetailRangeGroup
        {
            Device = "TM4",
            Details = [Sample("8", 320), Sample("9", 325)],
        });
        Assert.Contains("线电压低于 350 V", text);
        Assert.Contains("中位数 382 V", text);
        Assert.Contains("Uab = 320", text);
        Assert.Contains("Uab = 325", text);
    }
}
