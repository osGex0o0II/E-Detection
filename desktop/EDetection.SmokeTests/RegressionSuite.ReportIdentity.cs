using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

internal static partial class RegressionSuite
{
    private static async Task ReportIdentityAndFormulaTextAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("ReportIdentity");
        var output = Path.Combine(root, "reports");
        try
        {
            WriteAnomalyCsv(root, "20260712_1TM4.csv", "01:00,NaN,NaN,NaN");
            WriteAnomalyCsv(root, "2026-07-12_充电桩A.csv", "01:00,320,380,380");
            WriteAnomalyCsv(root, "2026-07-12_充电桩B.csv", "02:00,320,380,380");
            WriteAnomalyCsv(root, "2026年7月12日_未知柜.csv", "01:00,320,380,380");
            WriteAnomalyCsv(root, "2026.07.13_未知柜.csv", "02:00,320,380,380");
            WriteAnomalyCsv(root, "=1+1.csv", "01:00,320,380,380");
            WriteAnomalyCsv(root, "-1.0.csv", "01:00,320,380,380");
            WriteAnomalyCsv(root, "+N类.csv", "01:00,320,380,380");

            var (exitCode, events) = await RunBackendAsync(
                root,
                outputDirectory: output,
                writeReport: true);
            TestSupport.Equal(0, exitCode, "The report identity fixture must produce a report.");
            var reportPath = events.Single(e => e.EventName == "report_written").ReportPath
                ?? throw new InvalidOperationException("The report-written event must include a path.");

            using var archive = ZipFile.OpenRead(reportPath);
            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var overview = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
            var details = LoadArchiveXml(archive, "xl/worksheets/sheet2.xml");
            var devices = LoadArchiveXml(archive, "xl/worksheets/sheet3.xml");
            var issues = LoadArchiveXml(archive, "xl/worksheets/sheet4.xml");
            var sensors = LoadArchiveXml(archive, "xl/worksheets/sheet5.xml");
            var config = LoadArchiveXml(archive, "xl/worksheets/sheet6.xml");

            TestSupport.Equal(
                "1TM4",
                ReadWorksheetCell(overview, "A13"),
                "A root high-risk device must be shown by device id, without the 根目录 marker or path.");
            TestSupport.True(
                overview.Descendants(spreadsheet + "c")
                    .All(cell => !cell.Value.Contains("根目录", StringComparison.Ordinal)),
                "The overview high-risk list must not repeat the root marker.");

            var deviceNames = Enumerable.Range(2, 7)
                .Select(row => ReadWorksheetCell(devices, $"C{row}"))
                .ToList();
            TestSupport.Equal(
                2,
                deviceNames.Count(name => string.Equals(name, "充电桩", StringComparison.Ordinal)),
                "Two charging piles in the same location must keep two device summary rows.");
            TestSupport.Equal(
                1,
                deviceNames.Count(name => name.Contains("未知柜", StringComparison.Ordinal)),
                "One unknown device exported on two days must keep one device summary row.");
            TestSupport.True(
                deviceNames.Contains("=1+1", StringComparer.Ordinal)
                && deviceNames.Contains("-1.0", StringComparer.Ordinal)
                && deviceNames.Contains("+N类", StringComparer.Ordinal),
                "Formula-like device names must be published verbatim.");
            TestSupport.True(
                deviceNames.All(name => !name.StartsWith('\'')),
                "The published text must not carry a visible formula apostrophe.");

            var rootRow = Enumerable.Range(2, 7)
                .First(row => string.Equals(ReadWorksheetCell(devices, $"C{row}"), "1TM4", StringComparison.Ordinal));
            TestSupport.Equal(
                "根目录",
                ReadWorksheetCell(devices, $"A{rootRow}"),
                "The report device summary Building column keeps the 根目录 marker.");

            var unknownRow = Enumerable.Range(2, 7)
                .First(row => ReadWorksheetCell(devices, $"C{row}").Contains("未知柜", StringComparison.Ordinal));
            TestSupport.Equal(
                "2026-07-12 01:00",
                ReadWorksheetCell(devices, $"F{unknownRow}"),
                "The first anomaly time must parse the Chinese date spelling in the file name.");
            TestSupport.Equal(
                "2026-07-13 02:00",
                ReadWorksheetCell(devices, $"G{unknownRow}"),
                "The last anomaly time must parse the dotted date spelling in the file name.");

            string[] formulaLikeNames = ["=1+1", "-1.0", "+N类"];
            var formulaCells = devices
                .Descendants(spreadsheet + "c")
                .Where(cell => formulaLikeNames.Contains(cell.Value, StringComparer.Ordinal))
                .ToList();
            TestSupport.Equal(
                formulaLikeNames.Length,
                formulaCells.Count,
                "Every formula-like device name must appear once in the device summary.");
            TestSupport.True(
                formulaCells.All(cell => string.Equals((string?)cell.Attribute("t"), "inlineStr", StringComparison.Ordinal)),
                "Formula-like text must stay an inline string cell.");
            TestSupport.True(
                !details.Descendants(spreadsheet + "f").Any() && !devices.Descendants(spreadsheet + "f").Any(),
                "The workbook must not contain executable formula cells.");

            TestSupport.True(
                !overview.Descendants(spreadsheet + "autoFilter").Any(),
                "The overview must not auto-filter spacer rows and section headings.");
            TestSupport.True(
                !config.Descendants(spreadsheet + "autoFilter").Any(),
                "The configuration sheet must not auto-filter spacer rows and section headings.");
            foreach (var worksheet in new[] { details, devices, issues, sensors })
            {
                TestSupport.Equal(
                    1,
                    worksheet.Descendants(spreadsheet + "autoFilter").Count(),
                    "Each contiguous data sheet must keep exactly one auto filter.");
            }
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    private static void WriteAnomalyCsv(string root, string fileName, string row)
    {
        File.WriteAllText(
            Path.Combine(root, fileName),
            $"time,Uab,Ubc,Uca\n{row}\n",
            Encoding.UTF8);
    }
}
