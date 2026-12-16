using System.Xml.Linq;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class ReportWorkbookWriterTests
{
    private static readonly XNamespace Spreadsheet =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public void BufferedWorksheetKeepsRowOrderAndEscapingAcrossFlushes()
    {
        var rows = Enumerable.Range(1, 600)
            .Select(i => new object?[] { i, $"采样 & <{i}> 🔌" }).ToArray();
        var xml = ExcelReportWriter.BuildWorksheetXml(rows, CancellationToken.None, autoFilter: true);
        var sheet = XDocument.Parse(xml);
        var written = sheet.Descendants(Spreadsheet + "row").ToList();
        Assert.Equal(rows.Length, written.Count);
        for (var i = 0; i < written.Count; i++)
        {
            var cell = written[i].Elements(Spreadsheet + "c").Last();
            Assert.Equal($"B{i + 1}", (string?)cell.Attribute("r"));
            Assert.Equal(rows[i][1], cell.Value);
        }
        Assert.Equal("A1:B600", (string?)sheet.Descendants(Spreadsheet + "autoFilter").Single().Attribute("ref"));
    }

    [Fact]
    public void InlineStringCellsKeepFormulaLikeTextVerbatim()
    {
        var xml = ExcelReportWriter.BuildWorksheetXml(
            [
                new object?[] { "=1+1", "-1.0", "+N类", "@SUM(A1:A2)" },
                new object?[] { "a<b&c", "\u0001ok", "x\ty", "" },
            ],
            CancellationToken.None);
        var worksheet = XDocument.Parse(xml);
        var cells = worksheet.Descendants(Spreadsheet + "c").ToList();

        Assert.All(cells, cell => Assert.Equal("inlineStr", (string?)cell.Attribute("t")));
        Assert.Equal("=1+1", cells[0].Value);
        Assert.Equal("-1.0", cells[1].Value);
        Assert.Equal("+N类", cells[2].Value);
        Assert.Equal("@SUM(A1:A2)", cells[3].Value);
        Assert.Equal("a<b&c", cells[4].Value);
        Assert.Equal("ok", cells[5].Value);
        Assert.Empty(worksheet.Descendants(Spreadsheet + "f"));
        Assert.DoesNotContain("'=1+1", xml, StringComparison.Ordinal);
    }

    [Fact]
    public void AutoFilterIsOptInAndOnlyCoversTheSuppliedTable()
    {
        IReadOnlyList<object?>[] rows =
        [
            new object?[] { "指标", "值" },
            new object?[] { "文件总数", 1 },
        ];

        var withoutFilter = ExcelReportWriter.BuildWorksheetXml(
            rows,
            CancellationToken.None);
        var withFilter = ExcelReportWriter.BuildWorksheetXml(
            rows,
            CancellationToken.None,
            autoFilter: true);
        var headerOnly = ExcelReportWriter.BuildWorksheetXml(
            [new object?[] { "指标", "值" }],
            CancellationToken.None,
            autoFilter: true);

        Assert.DoesNotContain("<autoFilter", withoutFilter, StringComparison.Ordinal);
        Assert.Contains("<autoFilter ref=\"A1:B2\"/>", withFilter, StringComparison.Ordinal);
        Assert.DoesNotContain("<autoFilter", headerOnly, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2026/7/12", 2026, 7, 12)]
    [InlineData("2026.07.13", 2026, 7, 13)]
    [InlineData("2026年7月14日", 2026, 7, 14)]
    [InlineData("2026-07-15", 2026, 7, 15)]
    [InlineData("20260716", 2026, 7, 16)]
    [InlineData("2026_07_17", 2026, 7, 17)]
    public void ReportDateTextSupportsFieldSpellings(
        string text,
        int year,
        int month,
        int day)
    {
        Assert.True(ReportDateText.TryParse(text, out var parsed));
        Assert.Equal(new DateTime(year, month, day), parsed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("日期未知")]
    [InlineData("-")]
    [InlineData("2026/13/01")]
    [InlineData("2026-02-30")]
    [InlineData("2026年2月30日")]
    public void ReportDateTextRejectsImpossibleOrUnknownDates(string text)
    {
        Assert.False(ReportDateText.TryParse(text, out _));
    }

    [Fact]
    public void ReportDateTextPrefersTheLastValidDateToken()
    {
        Assert.Equal(
            "2026-07-13",
            ReportDateText.TryExtractLastDate("报告_2026年7月12日_最终_20260713.csv"));
        Assert.Null(ReportDateText.TryExtractLastDate("未知柜_最终.csv"));
    }

    [Fact]
    public void DeviceRowsUseTheFirstAndLastParsedDates()
    {
        var details = new[]
        {
            Detail("1TM4", "2026/7/12", "8"),
            Detail("1TM4", "2026.07.13", "9"),
            Detail("1TM4", "2026年7月14日", "10"),
        };

        var rows = ReportComposer.BuildDeviceRows(ReportComposer.Summarize(details, CancellationToken.None).Devices, CancellationToken.None);

        Assert.Equal(2, rows.Count);
        Assert.Equal("2026-07-12 08:00", rows[1][5]?.ToString() ?? "");
        Assert.Equal("2026-07-14 10:00", rows[1][6]?.ToString() ?? "");
    }

    [Fact]
    public void DeviceRowsDoNotInventUnknownOrUnparsableTimes()
    {
        var details = new[]
        {
            Detail("1TM4", "日期未知", "8:00"),
            Detail("1TM4", "2026-07-12", "上午"),
        };

        var rows = ReportComposer.BuildDeviceRows(ReportComposer.Summarize(details, CancellationToken.None).Devices, CancellationToken.None);

        Assert.Equal(2, rows.Count);
        Assert.Equal("", rows[1][5]?.ToString() ?? "");
        Assert.Equal("", rows[1][6]?.ToString() ?? "");
    }

    private static ReportDetailPreview Detail(string transformer, string date, string time) =>
        new()
        {
            Building = "根目录",
            Transformer = transformer,
            RelativePath = "1TM4.csv",
            SourceFile = "1TM4.csv",
            Date = date,
            Time = time,
            Severity = "中",
            IssueType = "电压过低",
            IssueDetail = "A相电压过低",
            IssueValue = "Uab=320.0",
            RecommendedAction = "复核电压采样",
        };

    [Fact]
    public void ReportUsesFullDetailsAndDefersUnrequestedTables()
    {
        var summary = new DetectionBackendEvent
        {
            DetailPreview = [],
            FullDetails = [new ReportDetailPreview
            {
                IssueType = "电压异常", Severity = "高", ReportValues = new() { ["Uab"] = 320 }
            }],
        };
        var document = ReportComposer.Compose(summary, "2026-12-12", () => throw new InvalidOperationException(),
            () => throw new InvalidOperationException(), CancellationToken.None);
        var rows = document.Details.Rows();
        Assert.Equal(2, rows.Count);
        Assert.Equal("Uab", rows[0][10]);
        Assert.Equal(320d, rows[1][10]);
        Assert.Equal(ReportCellRole.Affected, document.Details.Role!(0, 10));
        Assert.Equal(ReportCellRole.High, document.Details.Role!(0, 11));
    }

    [Fact]
    public void RefuseExportFromTruncatedPreviewAlone()
    {
        Assert.Throws<InvalidDataException>(() => ReportComposer.Compose(
            new DetectionBackendEvent { DetailPreview = [new ReportDetailPreview()] }, "",
            () => [], () => [], CancellationToken.None));
    }
}
