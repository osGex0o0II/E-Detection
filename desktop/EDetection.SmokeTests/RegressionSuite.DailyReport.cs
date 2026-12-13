using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

internal static partial class RegressionSuite
{
    private static async Task DailyDeviceReportAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("DailyDeviceReport_20260801");
        var output = Path.Combine(root, "reports");
        try
        {
            WriteDailyFixtureCsv(root, "20260710_20260712_1TM.csv", "time,Uab,Ubc,Uca\n0,320,320,320\n");
            WriteDailyFixtureCsv(root, "20260712_1TM_b.csv", "time,Uab,Ubc,Uca\n0,380,381,379\n1,379,380,381\n");
            WriteDailyFixtureCsv(root, "20260713_1TM.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n1,380,380,380\n");
            WriteDailyFixtureCsv(root, "20260713_2TM.csv", "time,Uab,Ubc,Uca\n0,NaN,NaN,NaN\n1,NaN,NaN,NaN\n");
            WriteDailyFixtureCsv(root, "2026_07_14_充电桩.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");
            WriteDailyFixtureCsv(root, "normal.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");
            WriteDailyFixtureCsv(
                root,
                "2026-07-15_1TM.csv",
                "time,Uab,Ubc,Uca,Ia,Ib,Ic,有功功率\n"
                + "0,450,450,450,10,10,10,100\n"
                + "1,380,380,380,10,10,10,-5\n");
            WriteDailyFixtureCsv(root, "empty.csv", "");

            var configPath = Path.Combine(root, "config.json");
            File.WriteAllText(configPath, "{\"detail_output\":true}", Encoding.UTF8);

            var (exitCode, events) = await RunBackendAsync(
                root,
                configPath: configPath,
                outputDirectory: output,
                writeReport: true);
            TestSupport.Equal(0, exitCode, "The daily report fixture must produce a report.");
            var reportPath = events.Single(e => e.EventName == "report_written").ReportPath
                ?? throw new InvalidOperationException("The report-written event must include a path.");

            using var archive = ZipFile.OpenRead(reportPath);
            TestSupport.Equal(
                6,
                archive.Entries.Count(static entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)),
                "The professional report must contain six worksheets.");
            TestSupport.True(
                archive.GetEntry("docProps/core.xml") is not null
                && archive.GetEntry("docProps/app.xml") is not null,
                "The professional report must contain document properties.");

            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var workbook = LoadArchiveXml(archive, "xl/workbook.xml");
            var sheetNames = workbook
                .Descendants(spreadsheet + "sheet")
                .Select(static sheet => (string?)sheet.Attribute("name"))
                .ToArray();
            TestSupport.Equal(6, sheetNames.Length, "The professional report must declare six sheets.");
            TestSupport.True(
                sheetNames.SequenceEqual(
                    ["报告摘要", "设备日检", "异常明细", "设备汇总", "运行数据", "检测说明"],
                    StringComparer.Ordinal),
                "The professional sheet order must stay stable.");
            TestSupport.Equal(
                4,
                workbook.Descendants(spreadsheet + "definedName")
                    .Count(static name => string.Equals(
                        (string?)name.Attribute("name"),
                        "_xlnm.Print_Titles",
                        StringComparison.Ordinal)),
                "Every data table must repeat its first row when printed.");

            var styles = LoadArchiveXml(archive, "xl/styles.xml");
            var numberFormat = styles.Descendants(spreadsheet + "numFmt").Single();
            TestSupport.Equal("164", (string?)numberFormat.Attribute("numFmtId"), "The date style must use numFmt 164.");
            TestSupport.Equal("yyyy-mm-dd", (string?)numberFormat.Attribute("formatCode"), "The date style must be yyyy-mm-dd.");
            TestSupport.True(
                styles.Descendants(spreadsheet + "fgColor")
                    .Any(static color => string.Equals((string?)color.Attribute("rgb"), "FF262626", StringComparison.Ordinal)),
                "The header fill must be #262626.");

            var worksheet = LoadArchiveXml(archive, "xl/worksheets/sheet2.xml");
            TestSupport.Equal(7, worksheet.Descendants(spreadsheet + "row").Count(), "Header plus six device-days are expected.");
            var dailyHeaders = new[]
            {
                "设备", "日期", "结论", "异常摘要", "设备标识", "业务位置",
                "最高等级", "异常项数", "异常时间范围", "数据质量", "关键指标", "来源文件",
            };
            for (var index = 0; index < dailyHeaders.Length; index++)
            {
                var reference = $"{(char)('A' + index)}1";
                TestSupport.Equal(dailyHeaders[index], ReadWorksheetCell(worksheet, reference), $"{reference} header.");
            }

            var expected = new[]
            {
                ("1TM", new DateTime(2026, 7, 12), "故障", "中｜电压过低（三相电压）", "◆ 中"),
                ("2TM", new DateTime(2026, 7, 13), "故障", "高｜设备离线（电压）", "▲ 高"),
                ("1TM", new DateTime(2026, 7, 13), "正常", "—", "—"),
                ("充电桩", new DateTime(2026, 7, 14), "正常", "—", "—"),
                ("1TM", new DateTime(2026, 7, 15), "故障", "中｜电压过高（三相电压）；高｜功率极性异常（有功功率）", "▲ 高"),
                ("normal", new DateTime(2026, 8, 1), "正常", "—", "—"),
            };
            for (var index = 0; index < expected.Length; index++)
            {
                var row = index + 2;
                var item = expected[index];
                TestSupport.Equal(item.Item1, ReadWorksheetCell(worksheet, $"A{row}"), $"A{row} device.");
                TestSupport.Equal(item.Item3, ReadWorksheetCell(worksheet, $"C{row}"), $"C{row} conclusion.");
                TestSupport.Equal(item.Item4, ReadWorksheetCell(worksheet, $"D{row}"), $"D{row} summary.");
                TestSupport.Equal(item.Item1, ReadWorksheetCell(worksheet, $"E{row}"), $"E{row} raw device id.");
                TestSupport.Equal(item.Item5, ReadWorksheetCell(worksheet, $"G{row}"), $"G{row} severity symbol.");
                var serial = double.Parse(
                    ReadWorksheetCell(worksheet, $"B{row}"),
                    CultureInfo.InvariantCulture);
                TestSupport.Equal(item.Item2.ToOADate(), serial, $"B{row} must be a real Excel date.");
                var location = ReadWorksheetCell(worksheet, $"F{row}");
                TestSupport.True(
                    location.Contains(item.Item1, StringComparison.Ordinal)
                    && location.Contains("（顶层）", StringComparison.Ordinal)
                    && !location.Contains("根目录", StringComparison.Ordinal)
                    && !location.Contains(":\\", StringComparison.Ordinal),
                    $"F{row} location must use the shared formatter: '{location}'.");
                TestSupport.True(
                    int.TryParse(ReadWorksheetCell(worksheet, $"H{row}"), out var anomalyCount)
                    && (item.Item3 == "故障" ? anomalyCount > 0 : anomalyCount == 0),
                    $"H{row} anomaly count must reflect the conclusion.");
                TestSupport.Equal(
                    item.Item3 == "故障" ? "异常" : "正常",
                    ReadWorksheetCell(worksheet, $"J{row}"),
                    $"J{row} data quality.");
                TestSupport.True(
                    ReadWorksheetCell(worksheet, $"L{row}").Contains(".csv", StringComparison.OrdinalIgnoreCase),
                    $"L{row} must list the source file.");
            }

            TestSupport.True(
                !string.Equals(ReadWorksheetCell(worksheet, "K2"), "—", StringComparison.Ordinal),
                "A fault row with valid measurements must carry key metrics.");
            var normalMetrics = ReadWorksheetCell(worksheet, "K4");
            TestSupport.True(
                normalMetrics.Contains("Uab 380/380/380 V", StringComparison.Ordinal)
                && normalMetrics.Contains("Ubc 380/380/380 V", StringComparison.Ordinal)
                && normalMetrics.Contains("Uca 380/380/380 V", StringComparison.Ordinal),
                $"K4 must expose min/avg/max values for a normal row: '{normalMetrics}'.");
            TestSupport.Equal(
                "00:00–01:00",
                ReadWorksheetCell(worksheet, "I6"),
                "I6 must aggregate the anomaly time range.");

            var pane = worksheet.Descendants(spreadsheet + "pane").Single();
            TestSupport.Equal("D2", (string?)pane.Attribute("topLeftCell"), "The sheet must freeze at D2.");
            TestSupport.Equal("frozen", (string?)pane.Attribute("state"), "The pane must be frozen.");
            TestSupport.Equal("3", (string?)pane.Attribute("xSplit"), "A-D identity columns must stay visible.");
            var autoFilter = worksheet.Descendants(spreadsheet + "autoFilter").Single();
            TestSupport.Equal("A1:L7", (string?)autoFilter.Attribute("ref"), "The auto filter must cover the data.");
            TestSupport.True(
                !worksheet.Descendants(spreadsheet + "mergeCells").Any(),
                "The daily report must not contain merged cells.");
            TestSupport.True(
                !worksheet.Descendants(spreadsheet + "f").Any(),
                "The report must not contain formulas.");
            var widths = worksheet
                .Descendants(spreadsheet + "col")
                .Select(static column => (string?)column.Attribute("width"))
                .ToArray();
            TestSupport.True(
                widths.SequenceEqual(["14", "12", "10", "60", "12", "30", "10", "9", "18", "12", "46", "42"], StringComparer.Ordinal),
                "The twelve daily column widths must match the professional contract.");

            var summaryCells = Enumerable.Range(2, expected.Length)
                .Select(row => ReadWorksheetCell(worksheet, $"D{row}"))
                .ToArray();
            foreach (var summary in summaryCells)
            {
                TestSupport.True(
                    !summary.Any(char.IsAsciiDigit),
                    $"The anomaly summary must not retain measured values: '{summary}'.");
                foreach (var forbidden in new[] { "PT", "CT", "Uab", "Ubc", "Uca", "P1", "P2", "P3", ".csv", "\\", "kV", "%" })
                {
                    TestSupport.True(
                        !summary.Contains(forbidden, StringComparison.OrdinalIgnoreCase),
                        $"The anomaly summary must not retain engineering semantics '{forbidden}': '{summary}'.");
                }
            }

            TestSupport.True(
                Regex.IsMatch(
                    ReadWorksheetCell(worksheet, "D6"),
                    "高｜功率极性异常",
                    RegexOptions.CultureInvariant),
                "High and medium anomalies must merge in one fault row.");

            var summarySheet = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
            TestSupport.Equal("报告编号", ReadWorksheetCell(summarySheet, "A3"), "Summary sheet starts with the report number.");
            TestSupport.True(
                ReadWorksheetCell(summarySheet, "B3").StartsWith("EDR-", StringComparison.Ordinal),
                "Summary sheet must carry a report number.");
            TestSupport.Equal("6", ReadSummaryValue(summarySheet, "设备日数"), "Summary device-day count.");
            TestSupport.Equal("2", ReadSummaryValue(summarySheet, "异常设备数"), "Summary abnormal device count.");
            TestSupport.True(
                ReadSummaryValue(summarySheet, "总体结论").Contains("存在", StringComparison.Ordinal),
                "Summary conclusion must report the anomaly.");
            TestSupport.True(
                ReadSummaryValue(summarySheet, "输入根目录").Contains("已脱敏", StringComparison.Ordinal)
                && !ReadSummaryValue(summarySheet, "输入根目录").Contains(":\\", StringComparison.Ordinal),
                "Summary input root must be sanitized.");
            TestSupport.True(
                ReadSummaryValue(summarySheet, "报告文件名").EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase),
                "Summary must carry the report file name.");
            TestSupport.True(
                summarySheet.Descendants(spreadsheet + "row")
                    .Any(row => row.Elements(spreadsheet + "c").Select(CellText).FirstOrDefault() == "— 报告结束 —"),
                "Summary must end with the report-end marker.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    private static async Task DailyDeviceReportUnknownDateAsync()
    {
        // A fixed, digit-free path makes the input root genuinely date-free;
        // the shared fixture helper appends a GUID whose hex digits can form a
        // date by accident.
        var root = Path.Combine(Path.GetTempPath(), "EDetection-DailyReportUnknownDate");
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        var output = Path.Combine(root, "reports");
        try
        {
            Directory.CreateDirectory(root);
            WriteDailyFixtureCsv(root, "20260712_1TM.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");
            WriteDailyFixtureCsv(root, "20260713_2TM.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");
            WriteDailyFixtureCsv(root, "normal.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");

            var (exitCode, events) = await RunBackendAsync(
                root,
                outputDirectory: output,
                writeReport: true);
            TestSupport.Equal(0, exitCode, "The unknown-date fixture must produce a report.");
            var reportPath = events.Single(e => e.EventName == "report_written").ReportPath
                ?? throw new InvalidOperationException("The report-written event must include a path.");

            using var archive = ZipFile.OpenRead(reportPath);
            var worksheet = LoadArchiveXml(archive, "xl/worksheets/sheet2.xml");
            TestSupport.Equal(
                4,
                worksheet.Descendants(XName.Get(
                    "row",
                    "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Count(),
                "Header plus the two dated rows and one unknown-date row are expected.");
            TestSupport.Equal("2026-07-12", DateText(ReadWorksheetCell(worksheet, "B2")), "First dated row.");
            TestSupport.Equal("2026-07-13", DateText(ReadWorksheetCell(worksheet, "B3")), "Second dated row.");
            TestSupport.Equal("日期未知", ReadWorksheetCell(worksheet, "B4"), "Unknown dates are literal text.");
            TestSupport.Equal("normal", ReadWorksheetCell(worksheet, "A4"), "Unknown-date device raw id.");
            TestSupport.Equal("normal", ReadWorksheetCell(worksheet, "E4"), "Unknown-date device identifier.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C4"), "Unknown-date conclusion.");
            TestSupport.Equal("A1:L4", (string?)worksheet
                .Descendants(XName.Get(
                    "autoFilter",
                    "http://schemas.openxmlformats.org/spreadsheetml/2006/main"))
                .Single()
                .Attribute("ref"), "The filter must include the unknown-date row.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    private static async Task DailyDeviceReportDeviceIdentityAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("DailyDeviceReportIdentity_20260712");
        var output = Path.Combine(root, "reports");
        try
        {
            // 1TM1 and 1TM2 keep the same friendly name but different raw ids.
            WriteDailyFixtureCsv(root, "20260712_1TM1.csv", "time,Uab,Ubc,Uca\n0,320,320,320\n");
            WriteDailyFixtureCsv(root, "20260712_1TM1_b.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");
            WriteDailyFixtureCsv(root, "20260712_1TM2.csv", "time,Uab,Ubc,Uca\n0,450,450,450\n");
            // Both files match the backend's "充电桩" token, so only the
            // relative path distinguishes the two piles.
            WriteDailyFixtureCsv(root, "20260712_充电桩A.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");
            WriteDailyFixtureCsv(root, "20260712_充电桩B.csv", "time,Uab,Ubc,Uca\n0,NaN,NaN,NaN\n");
            // Two unrecognised devices must not collapse into one "未命名设备".
            WriteDailyFixtureCsv(root, "20260713_unknown-a.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");
            WriteDailyFixtureCsv(root, "20260713_unknown-b.csv", "time,Uab,Ubc,Uca\n0,380,380,380\n");

            var configPath = Path.Combine(root, "config.json");
            File.WriteAllText(configPath, "{\"detail_output\":true}", Encoding.UTF8);

            var (exitCode, events) = await RunBackendAsync(
                root,
                configPath: configPath,
                outputDirectory: output,
                writeReport: true);
            TestSupport.Equal(0, exitCode, "The device-identity fixture must produce a report.");
            var reportPath = events.Single(e => e.EventName == "report_written").ReportPath
                ?? throw new InvalidOperationException("The report-written event must include a path.");

            using var archive = ZipFile.OpenRead(reportPath);
            var worksheet = LoadArchiveXml(archive, "xl/worksheets/sheet2.xml");
            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            TestSupport.Equal(
                7,
                worksheet.Descendants(spreadsheet + "row").Count(),
                "Header plus six device-days are expected; no device may merge with another.");

            TestSupport.Equal("充电桩B", ReadWorksheetCell(worksheet, "A2"), "High-severity charging pile row.");
            TestSupport.Equal("高｜设备离线（电压）", ReadWorksheetCell(worksheet, "D2"), "Charging pile fault summary.");
            TestSupport.Equal("1TM1", ReadWorksheetCell(worksheet, "A3"), "1TM1 raw id.");
            TestSupport.Equal("中｜电压过低（三相电压）", ReadWorksheetCell(worksheet, "D3"), "1TM1 detail.");
            TestSupport.Equal("1TM2", ReadWorksheetCell(worksheet, "A4"), "1TM2 raw id must differ from 1TM1.");
            TestSupport.Equal("中｜电压过高（三相电压）", ReadWorksheetCell(worksheet, "D4"), "1TM2 detail.");
            TestSupport.Equal("充电桩A", ReadWorksheetCell(worksheet, "A5"), "Normal charging pile row.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C5"), "Charging piles split by source identity.");
            TestSupport.Equal("unknown-a", ReadWorksheetCell(worksheet, "A6"), "First unknown device.");
            TestSupport.Equal("unknown-b", ReadWorksheetCell(worksheet, "A7"), "Second unknown device.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C6"), "First unknown device conclusion.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C7"), "Second unknown device conclusion.");
            TestSupport.True(
                !string.Equals(ReadWorksheetCell(worksheet, "E3"), ReadWorksheetCell(worksheet, "E4"), StringComparison.Ordinal),
                "1TM1 and 1TM2 must remain distinguishable by device id.");
            TestSupport.Equal("A1:L7", (string?)worksheet
                .Descendants(spreadsheet + "autoFilter")
                .Single()
                .Attribute("ref"), "The filter must cover every split row.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    private static string ReadSummaryValue(XDocument summarySheet, string label)
    {
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var row = summarySheet
            .Descendants(spreadsheet + "row")
            .Single(element => element
                .Elements(spreadsheet + "c")
                .Select(CellText)
                .FirstOrDefault() == label);
        var cells = row.Elements(spreadsheet + "c").ToArray();
        return cells.Length > 1 ? CellText(cells[1]) : "";
    }

    private static string CellText(XElement cell)
    {
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        return cell.Descendants(spreadsheet + "t").FirstOrDefault()?.Value
            ?? cell.Descendants(spreadsheet + "v").FirstOrDefault()?.Value
            ?? "";
    }

    private static string DateText(string serial) =>
        DateTime.FromOADate(double.Parse(serial, CultureInfo.InvariantCulture))
            .ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static void WriteDailyFixtureCsv(string root, string fileName, string content)
    {
        File.WriteAllText(Path.Combine(root, fileName), content, Encoding.UTF8);
    }

    private static XDocument LoadArchiveXml(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName)
            ?? throw new InvalidOperationException($"The report must contain {entryName}.");
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
