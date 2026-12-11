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
                1,
                archive.Entries.Count(static entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)),
                "The daily report must contain exactly one worksheet.");
            TestSupport.True(
                archive.GetEntry("xl/worksheets/sheet2.xml") is null
                && archive.GetEntry("xl/worksheets/sheet3.xml") is null
                && archive.GetEntry("xl/worksheets/sheet6.xml") is null,
                "The old six-sheet report parts must not exist.");

            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var workbook = LoadArchiveXml(archive, "xl/workbook.xml");
            var sheetNames = workbook
                .Descendants(spreadsheet + "sheet")
                .Select(static sheet => (string?)sheet.Attribute("name"))
                .ToArray();
            TestSupport.Equal(1, sheetNames.Length, "The daily report must declare one sheet.");
            TestSupport.Equal("设备日检", sheetNames[0], "The sheet must be named 设备日检.");

            var styles = LoadArchiveXml(archive, "xl/styles.xml");
            var numberFormat = styles.Descendants(spreadsheet + "numFmt").Single();
            TestSupport.Equal("164", (string?)numberFormat.Attribute("numFmtId"), "The date style must use numFmt 164.");
            TestSupport.Equal("yyyy-mm-dd", (string?)numberFormat.Attribute("formatCode"), "The date style must be yyyy-mm-dd.");

            var worksheet = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
            TestSupport.Equal(7, worksheet.Descendants(spreadsheet + "row").Count(), "Header plus six device-days are expected.");
            TestSupport.Equal("设备", ReadWorksheetCell(worksheet, "A1"), "A1 header.");
            TestSupport.Equal("日期", ReadWorksheetCell(worksheet, "B1"), "B1 header.");
            TestSupport.Equal("结论", ReadWorksheetCell(worksheet, "C1"), "C1 header.");
            TestSupport.Equal("异常摘要", ReadWorksheetCell(worksheet, "D1"), "D1 header.");

            var expected = new[]
            {
                ("1号变压器", new DateTime(2026, 7, 12), "故障", "中｜电压过低（三相电压）"),
                ("2号变压器", new DateTime(2026, 7, 13), "故障", "高｜设备离线（电压）"),
                ("1号变压器", new DateTime(2026, 7, 13), "正常", "—"),
                ("充电桩", new DateTime(2026, 7, 14), "正常", "—"),
                ("1号变压器", new DateTime(2026, 7, 15), "故障", "中｜电压过高（三相电压）；高｜功率极性异常（有功功率）"),
                ("未命名设备", new DateTime(2026, 8, 1), "正常", "—"),
            };
            for (var index = 0; index < expected.Length; index++)
            {
                var row = index + 2;
                var item = expected[index];
                TestSupport.Equal(item.Item1, ReadWorksheetCell(worksheet, $"A{row}"), $"A{row} device.");
                TestSupport.Equal(item.Item3, ReadWorksheetCell(worksheet, $"C{row}"), $"C{row} conclusion.");
                TestSupport.Equal(item.Item4, ReadWorksheetCell(worksheet, $"D{row}"), $"D{row} summary.");
                var serial = double.Parse(
                    ReadWorksheetCell(worksheet, $"B{row}"),
                    CultureInfo.InvariantCulture);
                TestSupport.Equal(item.Item2.ToOADate(), serial, $"B{row} must be a real Excel date.");
            }

            var pane = worksheet.Descendants(spreadsheet + "pane").Single();
            TestSupport.Equal("B2", (string?)pane.Attribute("topLeftCell"), "The sheet must freeze at B2.");
            TestSupport.Equal("frozen", (string?)pane.Attribute("state"), "The pane must be frozen.");
            var autoFilter = worksheet.Descendants(spreadsheet + "autoFilter").Single();
            TestSupport.Equal("A1:D7", (string?)autoFilter.Attribute("ref"), "The auto filter must cover the data.");
            TestSupport.True(
                !worksheet.Descendants(spreadsheet + "mergeCells").Any(),
                "The daily report must not contain merged cells.");
            var widths = worksheet
                .Descendants(spreadsheet + "col")
                .Select(static column => (string?)column.Attribute("width"))
                .ToArray();
            TestSupport.True(
                widths.SequenceEqual(["28", "12", "10", "70"], StringComparer.Ordinal),
                "The four column widths must match the daily report contract.");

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
            var worksheet = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
            TestSupport.Equal(
                4,
                worksheet.Descendants(XName.Get(
                    "row",
                    "http://schemas.openxmlformats.org/spreadsheetml/2006/main")).Count(),
                "Header plus the two dated rows and one unknown-date row are expected.");
            TestSupport.Equal("2026-07-12", DateText(ReadWorksheetCell(worksheet, "B2")), "First dated row.");
            TestSupport.Equal("2026-07-13", DateText(ReadWorksheetCell(worksheet, "B3")), "Second dated row.");
            TestSupport.Equal("日期未知", ReadWorksheetCell(worksheet, "B4"), "Unknown dates are literal text.");
            TestSupport.Equal("未命名设备", ReadWorksheetCell(worksheet, "A4"), "Unknown-date device.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C4"), "Unknown-date conclusion.");
            TestSupport.Equal("A1:D4", (string?)worksheet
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
            // 1TM1 and 1TM2 share the display name "1号变压器"; the extra
            // _b file proves duplicate files for the same token still merge.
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
            var worksheet = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            TestSupport.Equal(
                7,
                worksheet.Descendants(spreadsheet + "row").Count(),
                "Header plus six device-days are expected; no device may merge with another.");

            TestSupport.Equal("充电桩", ReadWorksheetCell(worksheet, "A2"), "High-severity charging pile row.");
            TestSupport.Equal("高｜设备离线（电压）", ReadWorksheetCell(worksheet, "D2"), "Charging pile fault summary.");
            TestSupport.Equal("1号变压器", ReadWorksheetCell(worksheet, "A3"), "1TM1 keeps its friendly name.");
            TestSupport.Equal("中｜电压过低（三相电压）", ReadWorksheetCell(worksheet, "D3"), "1TM1 detail.");
            TestSupport.Equal("1号变压器", ReadWorksheetCell(worksheet, "A4"), "1TM2 keeps the same friendly name.");
            TestSupport.Equal("中｜电压过高（三相电压）", ReadWorksheetCell(worksheet, "D4"), "1TM2 detail.");
            TestSupport.Equal("充电桩", ReadWorksheetCell(worksheet, "A5"), "Normal charging pile row.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C5"), "Charging piles split by source identity.");
            TestSupport.Equal("未命名设备", ReadWorksheetCell(worksheet, "A6"), "First unknown device.");
            TestSupport.Equal("未命名设备", ReadWorksheetCell(worksheet, "A7"), "Second unknown device.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C6"), "First unknown device conclusion.");
            TestSupport.Equal("正常", ReadWorksheetCell(worksheet, "C7"), "Second unknown device conclusion.");
            TestSupport.Equal("A1:D7", (string?)worksheet
                .Descendants(spreadsheet + "autoFilter")
                .Single()
                .Attribute("ref"), "The filter must cover every split row.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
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
