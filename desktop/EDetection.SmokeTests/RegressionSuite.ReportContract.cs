using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

internal static partial class RegressionSuite
{
    private static async Task ReportWorkbookContractAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("ReportWorkbookContract_20260712");
        var output = Path.Combine(root, "reports");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "20260712_1TM.csv"),
                "time,Uab,Ubc,Uca\n01:00,NaN,NaN,NaN\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(root, "20260712_2TM.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic\n01:00,380,380,380,10,10,10\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(root, "20260712_3TM.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic\n01:00,320,380,380,10,10,10\n",
                Encoding.UTF8);
            File.WriteAllText(
                Path.Combine(root, "20260712_高压柜.csv"),
                "time,Uab\n00:00,10000\n",
                Encoding.UTF8);

            var (exitCode, events) = await RunBackendAsync(
                root,
                outputDirectory: output,
                writeReport: true);
            TestSupport.Equal(0, exitCode, "The report contract fixture must produce a report.");

            var reportPath = events.Single(e => e.EventName == "report_written").ReportPath
                ?? throw new InvalidOperationException("The report-written event must include a path.");
            TestSupport.True(
                Path.GetFileName(reportPath).StartsWith("电气异常报告_", StringComparison.Ordinal)
                && Path.GetFileName(reportPath).EndsWith(".xlsx", StringComparison.Ordinal),
                "The report must keep the published Chinese file name.");

            using var archive = ZipFile.OpenRead(reportPath);
            var worksheetEntries = archive.Entries
                .Where(static entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal))
                .Select(static entry => entry.FullName)
                .OrderBy(static name => name, StringComparer.Ordinal)
                .ToArray();
            TestSupport.True(
                worksheetEntries.SequenceEqual(
                    Enumerable.Range(1, 8).Select(index => $"xl/worksheets/sheet{index}.xml"),
                    StringComparer.Ordinal),
                "The workbook must contain exactly the eight published worksheet parts.");

            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var workbook = LoadArchiveXml(archive, "xl/workbook.xml");
            var sheetNames = workbook
                .Descendants(spreadsheet + "sheet")
                .Select(static sheet => (string?)sheet.Attribute("name"))
                .ToArray();
            TestSupport.True(
                sheetNames.SequenceEqual(
                    ["检测概览", "异常明细", "设备汇总", "异常分类统计", "传感器状态", "检测配置", "文件清单", "设备状态"],
                    StringComparer.Ordinal),
                "The eight sheet names and their order must match the published contract.");

            var styles = LoadArchiveXml(archive, "xl/styles.xml");
            TestSupport.Equal(
                "6",
                (string?)styles.Descendants(spreadsheet + "cellXfs").Single().Attribute("count"),
                "The report must keep the header/severity/emphasis cell styles.");

            var overview = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
            TestSupport.Equal("指标", ReadWorksheetCell(overview, "A1"), "Overview A1 header.");
            TestSupport.Equal("值", ReadWorksheetCell(overview, "B1"), "Overview B1 header.");
            var overviewValues = overview
                .Descendants(spreadsheet + "c")
                .Select(cell => cell.Value)
                .ToArray();
            TestSupport.True(
                overviewValues.Contains("高风险设备", StringComparer.Ordinal),
                "The overview must list the high-risk device top ten.");
            TestSupport.True(
                overviewValues.Any(value => value.Contains("1TM", StringComparison.Ordinal)),
                "The high-risk device row must carry the device identity.");
            TestSupport.Equal(
                "1TM",
                ReadWorksheetCell(overview, "A13"),
                "A root device must not repeat 根目录 or its device path in the overview.");
            TestSupport.True(
                !overview.Descendants(spreadsheet + "autoFilter").Any(),
                "The overview must not auto-filter its spacer row and section heading.");
            TestSupport.Equal(
                Path.GetFileName(Path.TrimEndingDirectorySeparator(root)),
                ReadWorksheetCell(overview, "B2"),
                "The overview input directory must be the leaf name, not an absolute path.");
            TestSupport.True(
                !ReadWorksheetCell(overview, "B2").Contains(':', StringComparison.Ordinal),
                "The report must not publish a drive-qualified input path.");

            var details = LoadArchiveXml(archive, "xl/worksheets/sheet2.xml");
            string[] detailHeaders =
            [
                "建筑", "相对路径", "变压器", "来源文件", "日期", "时间", "严重等级", "异常类型",
                "异常详情", "异常值", "Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "有功功率", "无功功率",
                "功率因数", "A相温度", "B相温度", "C相温度", "建议处置",
            ];
            var actualDetailHeaders = Enumerable.Range(1, detailHeaders.Length)
                .Select(column => ReadWorksheetCell(details, $"{ColumnName(column)}1"))
                .ToArray();
            TestSupport.True(
                actualDetailHeaders.SequenceEqual(detailHeaders, StringComparer.Ordinal),
                "Sheet 2 must keep the 23 published columns.");
            TestSupport.Equal("根目录", ReadWorksheetCell(details, "A2"), "Detail business building fallback.");
            TestSupport.Equal("根目录", ReadWorksheetCell(details, "B2"), "Detail device path fallback.");
            TestSupport.Equal("2026-07-12", ReadWorksheetCell(details, "E3"), "Detail date.");
            TestSupport.Equal("01:00", ReadWorksheetCell(details, "F3"), "Detail time must be normalized.");
            TestSupport.Equal("2", CellStyle(details, "G2"), "High severity rows use the high style.");
            TestSupport.Equal("3", CellStyle(details, "G3"), "Medium severity rows use the medium style.");
            TestSupport.Equal(
                "A1:W3",
                (string?)details.Descendants(spreadsheet + "autoFilter").Single().Attribute("ref"),
                "Sheet 2 auto filter must cover the 23 columns and every detail row.");

            var devices = LoadArchiveXml(archive, "xl/worksheets/sheet3.xml");
            string[] deviceHeaders =
            [
                "建筑", "设备路径", "变压器", "异常记录数", "主要异常类型",
                "首次异常时间", "末次异常时间", "最高严重等级", "建议优先级",
            ];
            var actualDeviceHeaders = Enumerable.Range(1, deviceHeaders.Length)
                .Select(column => ReadWorksheetCell(devices, $"{ColumnName(column)}1"))
                .ToArray();
            TestSupport.True(
                actualDeviceHeaders.SequenceEqual(deviceHeaders, StringComparer.Ordinal),
                "Sheet 3 must keep the nine published columns.");
            TestSupport.Equal("1TM", ReadWorksheetCell(devices, "C2"), "The highest-priority device is first.");
            TestSupport.Equal("P1", ReadWorksheetCell(devices, "I2"), "The offline device is P1.");
            TestSupport.Equal("", ReadWorksheetCell(devices, "F2"), "An unknown detail clock must not be invented.");
            TestSupport.Equal(
                "A1:I3",
                (string?)devices.Descendants(spreadsheet + "autoFilter").Single().Attribute("ref"),
                "Sheet 3 auto filter must cover the device rows.");

            var issues = LoadArchiveXml(archive, "xl/worksheets/sheet4.xml");
            var issueHeaders = new[] { "A1", "B1", "C1" }
                .Select(reference => ReadWorksheetCell(issues, reference))
                .ToArray();
            TestSupport.True(
                issueHeaders.SequenceEqual(["统计维度", "名称", "数量"], StringComparer.Ordinal),
                "Sheet 4 must keep the three published columns.");
            TestSupport.True(
                issues.Descendants(spreadsheet + "c").Any(cell => cell.Value == "异常类型"),
                "Sheet 4 must count anomaly types.");
            TestSupport.True(
                issues.Descendants(spreadsheet + "c").Any(cell => cell.Value == "建筑"),
                "Sheet 4 must count business buildings.");
            TestSupport.True(
                issues.Descendants(spreadsheet + "c").Any(cell => cell.Value == "变压器"),
                "Sheet 4 must count transformers.");
            TestSupport.True(
                ((string?)issues.Descendants(spreadsheet + "autoFilter").Single().Attribute("ref"))
                ?.StartsWith("A1:C", StringComparison.Ordinal) == true,
                "Sheet 4 auto filter must cover only its three data columns.");

            var sensors = LoadArchiveXml(archive, "xl/worksheets/sheet5.xml");
            string[] sensorHeaders =
            [
                "来源文件", "建筑", "相对路径", "变压器", "是否离线", "传感器故障",
                "读数缺失或全零", "状态", "原因",
            ];
            var actualSensorHeaders = Enumerable.Range(1, sensorHeaders.Length)
                .Select(column => ReadWorksheetCell(sensors, $"{ColumnName(column)}1"))
                .ToArray();
            TestSupport.True(
                actualSensorHeaders.SequenceEqual(sensorHeaders, StringComparer.Ordinal),
                "Sheet 5 must keep the nine published columns.");
            var sensorStatuses = Enumerable.Range(2, 4)
                .Select(row => ReadWorksheetCell(sensors, $"H{row}"))
                .ToArray();
            TestSupport.True(
                sensorStatuses.Contains("离线", StringComparer.Ordinal),
                "The offline file must appear in the sensor status sheet.");
            TestSupport.True(
                sensorStatuses.Contains("跳过", StringComparer.Ordinal),
                "A skipped high-voltage file must keep its sensor status row.");
            TestSupport.True(
                sensorStatuses.Contains("正常", StringComparer.Ordinal),
                "A normal file must keep its sensor status row.");
            TestSupport.Equal(
                "A1:I5",
                (string?)sensors.Descendants(spreadsheet + "autoFilter").Single().Attribute("ref"),
                "Sheet 5 auto filter must cover sensor and skipped rows.");

            var config = LoadArchiveXml(archive, "xl/worksheets/sheet6.xml");
            var configValues = config
                .Descendants(spreadsheet + "c")
                .Select(cell => cell.Value)
                .ToArray();
            TestSupport.True(
                configValues.Contains("V_MIN_THRESHOLD", StringComparer.Ordinal)
                && configValues.Contains("FREEZE_STD_THRESHOLD", StringComparer.Ordinal)
                && configValues.Contains("FREEZE_CONSTANT_SCOPE", StringComparer.Ordinal),
                "Sheet 6 must keep the threshold configuration keys.");
            TestSupport.True(
                configValues.Contains("input_dir", StringComparer.Ordinal)
                && configValues.Contains("generated_at", StringComparer.Ordinal),
                "Sheet 6 must keep the run information keys.");
            TestSupport.True(
                configValues.All(value => !value.Contains(":\\", StringComparison.Ordinal)),
                "The configuration sheet must not publish a drive-qualified path.");
            TestSupport.True(
                !config.Descendants(spreadsheet + "autoFilter").Any(),
                "The configuration sheet must not auto-filter its spacer row and section heading.");

            foreach (var entryName in Enumerable.Range(1, 8).Select(index => $"sheet{index}.xml"))
            {
                var worksheet = LoadArchiveXml(archive, $"xl/worksheets/{entryName}");
                TestSupport.Equal("1", CellStyle(worksheet, "A1"), "The header cell must use style 1.");
                var pane = worksheet.Descendants(spreadsheet + "pane").Single();
                TestSupport.Equal("A2", (string?)pane.Attribute("topLeftCell"), "The sheet must freeze at A2.");
                TestSupport.Equal("1", (string?)pane.Attribute("ySplit"), "Only the header row is frozen.");
                TestSupport.Equal("frozen", (string?)pane.Attribute("state"), "The pane must be frozen.");
                TestSupport.True(
                    !worksheet.Descendants(spreadsheet + "mergeCells").Any(),
                    "The published workbook must not contain merged cells.");
            }
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    private static async Task AllSkippedFilesStillProduceWorkbookAsync()
    {
        var root = TestSupport.CreateFixtureDirectory("ReportAllSkipped_20260712");
        var output = Path.Combine(root, "reports");
        try
        {
            File.WriteAllText(
                Path.Combine(root, "20260712_高压柜.csv"),
                "time,Uab\n00:00,10000\n",
                Encoding.UTF8);

            var (exitCode, events) = await RunBackendAsync(
                root,
                outputDirectory: output,
                writeReport: true);
            TestSupport.Equal(0, exitCode, "An all-skipped input must still finish successfully.");
            var reportPath = events.Single(e => e.EventName == "report_written").ReportPath
                ?? throw new InvalidOperationException("An all-skipped input must still publish a workbook.");

            using var archive = ZipFile.OpenRead(reportPath);
            var overview = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
            TestSupport.Equal(
                Path.GetFileName(Path.TrimEndingDirectorySeparator(root)),
                ReadWorksheetCell(overview, "B2"),
                "An all-skipped workbook still carries the overview input leaf.");

            var details = LoadArchiveXml(archive, "xl/worksheets/sheet2.xml");
            XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            TestSupport.Equal(1, details.Descendants(spreadsheet + "row").Count(), "No detail rows are fabricated.");

            var sensors = LoadArchiveXml(archive, "xl/worksheets/sheet5.xml");
            TestSupport.Equal("跳过", ReadWorksheetCell(sensors, "H2"), "The skipped file keeps its status row.");

            var config = LoadArchiveXml(archive, "xl/worksheets/sheet6.xml");
            TestSupport.True(
                config.Descendants(spreadsheet + "c").Any(cell => cell.Value == "V_MIN_THRESHOLD"),
                "The configuration sheet is still generated when every file is skipped.");
        }
        finally
        {
            TestSupport.DeleteFixtureDirectory(root);
        }
    }

    private static string CellStyle(XDocument worksheet, string reference)
    {
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var cell = worksheet
            .Descendants(spreadsheet + "c")
            .Single(element => string.Equals((string?)element.Attribute("r"), reference, StringComparison.Ordinal));
        return (string?)cell.Attribute("s") ?? "0";
    }

    private static string ColumnName(int columnNumber)
    {
        var name = "";
        while (columnNumber > 0)
        {
            columnNumber--;
            name = (char)('A' + columnNumber % 26) + name;
            columnNumber /= 26;
        }

        return name;
    }

    private static XDocument LoadArchiveXml(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName)
            ?? throw new InvalidOperationException($"The report must contain {entryName}.");
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
