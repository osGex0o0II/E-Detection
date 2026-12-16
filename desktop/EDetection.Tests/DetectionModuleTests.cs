using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;
using Xunit;

namespace EDetection.Tests;

public sealed class DetectionModuleTests
{
    [Fact]
    public void TraceCapturesLabelsAtObservationTimeIncludingEmptyRows()
    {
        var trace = new ParityTraceBuilder("local-test");
        var labels = new List<string> { "A相电压过低" };
        trace.RecordRaw(labels);
        trace.RecordReportable(labels);
        labels.Clear();
        trace.RecordRaw(labels);
        var result = trace.Complete([], "");
        Assert.Equal(2, result.DataRowCount);
        Assert.Equal(1, result.RawRowLabelCount);
        Assert.Equal(1, result.ReportableRowLabelCount);
        Assert.NotEqual(result.RawRowLabelHashes[0], result.ReportableRowLabelHashes[0]);
        var reference = new ParityTraceBuilder("local-test");
        reference.RecordRaw(["A相电压过低"]);
        Assert.Equal(reference.Complete([], "").RawRowLabelHashes[0], result.RawRowLabelHashes[0]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RowEvidencePreservesSourceAndConstantChannels(bool detailed)
    {
        var details = new List<ReportDetailPreview>();
        var source = new DetectionSourceInfo("x.csv", "x.csv", "一楼/x.csv", new("一楼", "1TM1"), "2026-12-12");
        var values = new Dictionary<string, double> { ["Uab"] = 382 };
        var row = new NativeRowAnalysis("08:00", [], new(values, values), values);
        RowDetailComposer.Append(details, source, row, new(["数据恒定"], true, ["Uab"]),
            ["数据恒定"], new DetectionRuleOptions(DetailOutputEnabled: detailed), TestContext.Current.CancellationToken);
        var result = Assert.Single(details);
        Assert.Equal(source.RelativePath, result.RelativePath);
        Assert.Equal(source.ReportDate, result.Date);
        Assert.Equal("Uab", Assert.Single(result.ConstantColumns!));
        Assert.Equal(382d, result.ReportValues["Uab"]);
    }
}
