using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.NativeCore.Models;
using Xunit;

namespace EDetection.Tests;

public sealed class DetailEvidenceTests
{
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
