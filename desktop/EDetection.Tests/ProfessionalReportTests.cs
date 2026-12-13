using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using System.Xml.Linq;
using EDetection.Desktop.Models;
using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class ProfessionalReportTests
{
    [Fact]
    public void SummaryCarriesCountsDevicesConclusionAndDates()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "anomaly", metrics:
            [
                Metric("Uab", "V", 320, 340, 360, 353, 430),
            ]),
            File("20260713_1TM1.csv", "1TM1", "2026-07-13", "normal", metrics:
            [
                Metric("Uab", "V", 380, 380, 380, 353, 430),
            ]),
            File("20260712_2TM1.csv", "2TM1", "2026-07-12", "normal", metrics:
            [
                Metric("Ubc", "V", 381, 381, 381, 353, 430),
            ]),
        };
        var details = new[]
        {
            Detail(
                "20260712_1TM1.csv",
                "1TM1",
                "2026-07-12",
                "中",
                "A相电压过低",
                issueValue: "Uab=320.0",
                values: new Dictionary<string, double> { ["Uab"] = 320 },
                sourceLine: 3),
        };
        var report = ComposeReport(files, details, totalFiles: 4, skippedFiles: 1, anomalyRecords: 1);

        Assert.Equal("EDR-20261214-100000", report.ReportNumber);
        Assert.Equal("report.xlsx", report.ReportFileName);
        Assert.Equal("site（已脱敏）", report.InputRootDisplay);
        Assert.Equal(4, report.TotalFiles);
        Assert.Equal(3, report.ProcessedFiles);
        Assert.Equal(2, report.NormalFiles);
        Assert.Equal(1, report.AnomalyFiles);
        Assert.Equal(1, report.SkippedFiles);
        Assert.Equal(2, report.DeviceCount);
        Assert.Equal(3, report.DeviceDayCount);
        Assert.Equal(1, report.AbnormalDeviceCount);
        Assert.Equal(1, report.AnomalyRecords);
        Assert.Equal(1, report.DetailCount);
        Assert.Equal("2026-07-12 至 2026-07-13", report.DateRange);
        Assert.Contains("存在", report.OverallConclusion, StringComparison.Ordinal);
        Assert.Contains(
            report.SummaryEntries,
            entry => entry.Label == "总体结论" && entry.Value == report.OverallConclusion);
        Assert.Contains(
            report.SummaryEntries,
            entry => entry.Label == "报告文件名" && entry.Value == "report.xlsx");
        Assert.Contains(
            report.SummaryEntries,
            entry => entry.Label == "编制" && entry.Value.Length == 0);
        Assert.Contains(
            report.SummaryEntries,
            entry => entry.Kind == ReportSummaryRowKind.End);
    }

    [Fact]
    public void NormalOnlyReportUsesTheSuccessConclusion()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "normal", metrics:
            [
                Metric("Uab", "V", 380, 380, 380, 353, 430),
            ]),
        };
        var report = ComposeReport(files, [], totalFiles: 1, anomalyRecords: 0);

        Assert.Equal("✓ 未发现异常：1 个设备日均判定正常。", report.OverallConclusion);
        Assert.Equal(ReportStatusKind.Normal, report.OverallStatus);
        Assert.Equal(0, report.AbnormalDeviceCount);
    }

    [Fact]
    public void DetailRowsCarryActualValuesThresholdsUnitsAndSourceLine()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "anomaly"),
        };
        var details = new[]
        {
            Detail(
                "20260712_1TM1.csv",
                "1TM1",
                "2026-07-12",
                "中",
                "A相电压过低",
                issueValue: "Uab=320.0",
                values: new Dictionary<string, double> { ["Uab"] = 320 },
                sourceLine: 7),
        };
        var report = ComposeReport(files, details);
        var row = Assert.Single(report.DetailRows);

        Assert.Equal("中", row.Severity);
        Assert.Contains("A相电压过低", row.Issue, StringComparison.Ordinal);
        Assert.Contains("320", row.ActualValue, StringComparison.Ordinal);
        Assert.Equal("353", row.LowerBound);
        Assert.Equal("430", row.UpperBound);
        Assert.Equal("V", row.Unit);
        Assert.Contains("超下限", row.Basis, StringComparison.Ordinal);
        Assert.Equal("7", row.SourceLine);
        Assert.Equal("20260712_1TM1.csv", row.SourceFile);
    }

    [Fact]
    public void DeviceSummaryCountsDaysRecordsSeveritiesAndPriorities()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "anomaly"),
            File("20260713_1TM1.csv", "1TM1", "2026-07-13", "normal"),
            File("20260712_2TM1.csv", "2TM1", "2026-07-12", "normal"),
        };
        var details = new[]
        {
            Detail("20260712_1TM1.csv", "1TM1", "2026-07-12", "高", "设备离线(Uab,Ubc,Uca)"),
            Detail("20260712_1TM1.csv", "1TM1", "2026-07-12", "中", "A相电压过低",
                issueValue: "Uab=320", values: new Dictionary<string, double> { ["Uab"] = 320 }),
        };
        var report = ComposeReport(files, details, anomalyRecords: 2);

        var device = Assert.Single(report.DeviceRows, row => row.DeviceId == "1TM1");
        Assert.Equal(2, device.DeviceDays);
        Assert.Equal("1/1", device.DayCounts);
        Assert.Equal(2, device.AnomalyRecords);
        Assert.Equal("高", device.HighestSeverity);
        Assert.Equal("▲ 异常·高", device.Status);
        Assert.Contains("P1 1", device.PriorityCounts, StringComparison.Ordinal);
        Assert.Contains("P2 1", device.PriorityCounts, StringComparison.Ordinal);
        Assert.Contains("设备离线", device.MainIssueTypes, StringComparison.Ordinal);

        var normal = Assert.Single(report.DeviceRows, row => row.DeviceId == "2TM1");
        Assert.Equal("✓ 正常", normal.Status);
        Assert.Equal(0, normal.AnomalyRecords);
    }

    [Fact]
    public void UnknownUnitsAndThresholdsAreNotInvented()
    {
        var rules = new DetectionRuleOptions();
        var power = new ReportDetailPreview
        {
            IssueType = "功率极性异常",
            IssueDetail = "功率方向反向",
            ReportValues = new Dictionary<string, double> { ["有功功率"] = -5 },
        };
        var unknown = new ReportDetailPreview
        {
            IssueType = "电气异常",
            IssueValue = "Custom=1.0",
        };

        var powerEvidence = ReportMetricCatalog.BuildEvidence(power, rules);
        var unknownEvidence = ReportMetricCatalog.BuildEvidence(unknown, rules);

        Assert.Equal("源单位", powerEvidence.Unit);
        Assert.Equal("0", powerEvidence.LowerBound);
        Assert.Equal("—", powerEvidence.UpperBound);
        Assert.Contains("超下限", powerEvidence.Basis, StringComparison.Ordinal);
        Assert.Equal("源单位", unknownEvidence.Unit);
        Assert.Equal("—", unknownEvidence.LowerBound);
        Assert.Equal("—", unknownEvidence.UpperBound);
        Assert.Contains("Custom=1.0", unknownEvidence.ActualValue, StringComparison.Ordinal);
        Assert.Equal("规则判定", unknownEvidence.Basis);
    }

    [Fact]
    public void WorkbookContainsTheSixProfessionalTablesAndPrintContract()
    {
        var report = CreateStandardReport();
        var path = WriteReport(report);
        try
        {
            using var archive = ZipFile.OpenRead(path);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var workbook = Load(archive, "xl/workbook.xml");
            var names = workbook.Descendants(ns + "sheet")
                .Select(static sheet => (string?)sheet.Attribute("name"))
                .ToArray();
            Assert.Equal(
                ["报告摘要", "设备日检", "异常明细", "设备汇总", "运行数据", "检测说明"],
                names);
            Assert.Equal(
                4,
                workbook.Descendants(ns + "definedName")
                    .Count(static name => (string?)name.Attribute("name") == "_xlnm.Print_Titles"));

            var daily = Load(archive, "xl/worksheets/sheet2.xml");
            Assert.Equal("设备", Cell(daily, "A1"));
            Assert.Equal("日期", Cell(daily, "B1"));
            Assert.Equal("结论", Cell(daily, "C1"));
            Assert.Equal("异常摘要", Cell(daily, "D1"));
            Assert.Equal("设备标识", Cell(daily, "E1"));
            Assert.Equal("业务位置", Cell(daily, "F1"));
            Assert.Equal("最高等级", Cell(daily, "G1"));
            Assert.Equal("异常项数", Cell(daily, "H1"));
            Assert.Equal("异常时间范围", Cell(daily, "I1"));
            Assert.Equal("数据质量", Cell(daily, "J1"));
            Assert.Equal("关键指标", Cell(daily, "K1"));
            Assert.Equal("来源文件", Cell(daily, "L1"));
            Assert.Equal("D2", (string?)daily.Descendants(ns + "pane").Single().Attribute("topLeftCell"));
            Assert.Equal("A1:L2", (string?)daily.Descendants(ns + "autoFilter").Single().Attribute("ref"));
            Assert.Empty(daily.Descendants(ns + "f"));
            Assert.Empty(daily.Descendants(ns + "mergeCells"));
            Assert.Equal("0", (string?)daily.Descendants(ns + "sheetView").Single().Attribute("showGridLines"));
            Assert.Equal("1", (string?)daily.Descendants(ns + "pageSetUpPr").Single().Attribute("fitToPage"));
            Assert.Equal("1", (string?)daily.Descendants(ns + "pageSetup").Single().Attribute("fitToWidth"));
            Assert.Equal("0", (string?)daily.Descendants(ns + "pageSetup").Single().Attribute("fitToHeight"));

            var detail = Load(archive, "xl/worksheets/sheet3.xml");
            Assert.Equal("等级", Cell(detail, "A1"));
            Assert.Equal("设备", Cell(detail, "B1"));
            Assert.Equal("时间", Cell(detail, "C1"));
            Assert.Equal("异常", Cell(detail, "D1"));
            Assert.Equal("异常值", Cell(detail, "E1"));
            Assert.Equal("建议", Cell(detail, "F1"));
            Assert.Equal("设备标识", Cell(detail, "G1"));
            Assert.Equal("业务位置", Cell(detail, "H1"));
            Assert.Equal("问题类型", Cell(detail, "I1"));
            Assert.Equal("详情", Cell(detail, "J1"));
            Assert.Equal("实际值", Cell(detail, "K1"));
            Assert.Equal("阈值下限", Cell(detail, "L1"));
            Assert.Equal("阈值上限", Cell(detail, "M1"));
            Assert.Equal("单位", Cell(detail, "N1"));
            Assert.Equal("判定依据", Cell(detail, "O1"));
            Assert.Equal("来源文件", Cell(detail, "P1"));
            Assert.Equal("源行号", Cell(detail, "Q1"));

            var device = Load(archive, "xl/worksheets/sheet4.xml");
            Assert.Equal("位置", Cell(device, "A1"));
            Assert.Equal("设备标识", Cell(device, "B1"));
            Assert.Equal("名称", Cell(device, "C1"));
            Assert.Equal("状态", Cell(device, "D1"));
            Assert.Equal("设备日数", Cell(device, "E1"));
            Assert.Equal("异常/正常日数", Cell(device, "F1"));
            Assert.Equal("异常记录数", Cell(device, "G1"));
            Assert.Equal("主要异常类型", Cell(device, "H1"));
            Assert.Equal("最高等级", Cell(device, "I1"));
            Assert.Equal("首末异常时间", Cell(device, "J1"));
            Assert.Equal("P1/P2/P3", Cell(device, "K1"));
            Assert.Equal("来源", Cell(device, "L1"));
            Assert.Equal("建议", Cell(device, "M1"));

            var run = Load(archive, "xl/worksheets/sheet5.xml");
            Assert.Equal("设备", Cell(run, "A1"));
            Assert.Equal("日期", Cell(run, "B1"));
            Assert.Equal("指标", Cell(run, "C1"));
            Assert.Equal("单位", Cell(run, "D1"));
            Assert.Equal("最小值", Cell(run, "E1"));
            Assert.Equal("平均值", Cell(run, "F1"));
            Assert.Equal("最大值", Cell(run, "G1"));
            Assert.Equal("样本数", Cell(run, "H1"));
            Assert.Equal("无效数", Cell(run, "I1"));
            Assert.Equal("缺失数", Cell(run, "J1"));
            Assert.Equal("阈值下限", Cell(run, "K1"));
            Assert.Equal("阈值上限", Cell(run, "L1"));
            Assert.Equal("超限数", Cell(run, "M1"));
            Assert.Equal("判定", Cell(run, "N1"));
            Assert.Equal("来源文件", Cell(run, "O1"));

            var summary = Load(archive, "xl/worksheets/sheet1.xml");
            Assert.Equal("电气异常检测报告", Cell(summary, "A1"));
            Assert.Contains(
                summary.Descendants(ns + "row")
                    .Select(row => Cell(row, "A"))
                    .ToList(),
                value => value == "— 报告结束 —");

            var styles = Load(archive, "xl/styles.xml");
            Assert.Contains(
                styles.Descendants(ns + "fgColor"),
                color => (string?)color.Attribute("rgb") == "FFFFF1CC");
            Assert.Contains(
                styles.Descendants(ns + "fgColor"),
                color => (string?)color.Attribute("rgb") == "FFF7F7F7");

            var core = Load(archive, "docProps/core.xml");
            Assert.Contains("EDR-20261214-100000", core.Root?.Value ?? "");
            var app = Load(archive, "docProps/app.xml");
            Assert.Equal("E-Detection", app.Descendants().Single(element => element.Name.LocalName == "Application").Value);
            Assert.DoesNotContain(
                archive.Entries,
                static entry => entry.FullName.Contains("externalLink", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public void WorkbookEscapesFormulaTextAndDropsControlCharacters()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "anomaly"),
        };
        var details = new[]
        {
            Detail(
                "20260712_1TM1.csv",
                "1TM1",
                "2026-07-12",
                "高",
                "=cmd|' /C calc'!A0\u0001",
                issueDetail: "+SUM(A1:A2)",
                issueValue: "@test"),
        };
        var report = ComposeReport(files, details, anomalyRecords: 1);
        var path = WriteReport(report);
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var detail = Load(archive, "xl/worksheets/sheet3.xml");
            var issue = Cell(detail, "D2");
            Assert.StartsWith("'=cmd", issue, StringComparison.Ordinal);
            Assert.DoesNotContain('\u0001', issue);
            Assert.StartsWith("'+SUM", Cell(detail, "J2"), StringComparison.Ordinal);
            Assert.StartsWith("'@test", Cell(detail, "E2"), StringComparison.Ordinal);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            Assert.Empty(detail.Descendants(ns + "f"));
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public void EmptyDetailsAndAllInvalidMetricsStillProduceAReadableWorkbook()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "normal", metrics:
            [
                Metric("Uab", "V", null, null, null, 353, 430, sampleCount: 0, invalidCount: 2),
            ]),
        };
        var report = ComposeReport(files, [], totalFiles: 1, anomalyRecords: 0);
        Assert.Empty(report.DetailRows);
        var path = WriteReport(report);
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var daily = Load(archive, "xl/worksheets/sheet2.xml");
            Assert.Equal("数据不完整", Cell(daily, "J2"));
            Assert.Equal("—", Cell(daily, "K2"));
            var detail = Load(archive, "xl/worksheets/sheet3.xml");
            Assert.Equal("本次检测未发现异常明细", Cell(detail, "B2"));
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Fact]
    public void FiveArgumentDailyReportRowConstructorRemainsAvailable()
    {
        var row = new DailyReportRow("1TM1", new DateTime(2026, 7, 12), "正常", "—", "");

        Assert.Equal("1TM1", row.Device);
        Assert.Equal(new DateTime(2026, 7, 12), row.Date);
        Assert.Equal("正常", row.Conclusion);
        Assert.Equal("—", row.Summary);
        Assert.Equal("", row.Severity);
        Assert.Equal("", row.DeviceId);
        Assert.Empty(row.Metrics);
    }

    [Fact]
    public void RecentReportLoadsJsonWrittenBeforeTheProfessionalFields()
    {
        var report = JsonSerializer.Deserialize<RecentReport>(
            """{"Path":"old.xlsx","TotalFiles":3,"ProcessedFiles":2}""");

        Assert.NotNull(report);
        Assert.Equal("old.xlsx", report.Path);
        Assert.Equal(3, report.TotalFiles);
        Assert.Equal("", report.ReportNumber);
        Assert.Equal(0, report.DeviceDays);
        Assert.Equal(0, report.AbnormalDeviceCount);
        Assert.Equal(0, report.DetailCount);
        Assert.Equal("", report.OverallConclusion);
    }

    private static ProfessionalReport ComposeReport(
        IReadOnlyList<NativeReportFileRow> files,
        IReadOnlyList<ReportDetailPreview> details,
        int totalFiles = 1,
        int skippedFiles = 0,
        int anomalyRecords = 0)
    {
        var startedAt = new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero);
        var generatedAt = startedAt.AddSeconds(1.5);
        var context = new ReportRunContext(
            @"D:\data\site",
            totalFiles,
            files.Count,
            files.Count(static file => file.Status == "normal"),
            files.Count(static file => file.Status == "anomaly"),
            skippedFiles,
            anomalyRecords,
            startedAt,
            generatedAt,
            "EDR-20261214-100000",
            @"D:\data\site\report.xlsx",
            new DetectionRuleOptions(),
            "test-rules-v1");
        return ProfessionalReportComposer.Compose(context, files, details);
    }

    private static ProfessionalReport CreateStandardReport()
    {
        var files = new[]
        {
            File("20260712_1TM1.csv", "1TM1", "2026-07-12", "anomaly", metrics:
            [
                Metric("Uab", "V", 320, 340, 360, 353, 430),
            ]),
        };
        var details = new[]
        {
            Detail(
                "20260712_1TM1.csv",
                "1TM1",
                "2026-07-12",
                "中",
                "A相电压过低",
                issueValue: "Uab=320.0",
                values: new Dictionary<string, double> { ["Uab"] = 320 },
                sourceLine: 2),
        };
        return ComposeReport(files, details, anomalyRecords: 1);
    }

    private static string WriteReport(ProfessionalReport report)
    {
        var path = Path.Combine(
            Path.GetTempPath(),
            $"EDetection-ProfessionalReport-{Guid.NewGuid():N}.xlsx");
        ProfessionalExcelReportWriter.Write(path, report, CancellationToken.None);
        return path;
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
        string issueType,
        string issueDetail = "",
        string issueValue = "",
        Dictionary<string, double>? values = null,
        int sourceLine = 0) =>
        new()
        {
            SourceFile = sourceFile,
            RelativePath = sourceFile,
            Building = "根目录",
            Transformer = transformer,
            Date = date,
            Time = "7",
            Severity = severity,
            IssueType = issueType,
            IssueDetail = issueDetail,
            IssueValue = issueValue,
            RecommendedAction = "复核该测点。",
            SourceLine = sourceLine,
            ReportValues = values ?? [],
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
        int missingCount = 0) =>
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
            "07:00",
            "08:00",
            ReportMetricCatalog.EvaluateVerdict(minimum, maximum, lower, upper),
            "20260712_1TM1.csv");

    private static XDocument Load(ZipArchive archive, string entryName)
    {
        using var stream = archive.GetEntry(entryName)!.Open();
        return XDocument.Load(stream);
    }

    private static string Cell(XDocument worksheet, string reference)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cell = worksheet.Descendants(ns + "c")
            .Single(element => (string?)element.Attribute("r") == reference);
        return cell.Descendants(ns + "t").FirstOrDefault()?.Value
            ?? cell.Descendants(ns + "v").FirstOrDefault()?.Value
            ?? "";
    }

    private static string Cell(XElement row, string column)
    {
        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cell = row.Elements(ns + "c")
            .FirstOrDefault(element => string.Equals(
                new string(((string?)element.Attribute("r") ?? "").TakeWhile(char.IsLetter).ToArray()),
                column,
                StringComparison.Ordinal));
        return cell?.Descendants(ns + "t").FirstOrDefault()?.Value
            ?? cell?.Descendants(ns + "v").FirstOrDefault()?.Value
            ?? "";
    }
}
