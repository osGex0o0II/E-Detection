using System.Globalization;
using System.IO.Compression;
using System.Xml.Linq;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Dataset-contract gate for the professional workbook.  A report is published
/// only when every required part parses and the table shapes, headers, freeze
/// panes, filters, print setup, styles and content match the composed data set.
/// </summary>
public static class ProfessionalReportArchiveValidator
{
    private static readonly XNamespace Spreadsheet =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static readonly XNamespace ContentTypes =
        "http://schemas.openxmlformats.org/package/2006/content-types";

    private static readonly XNamespace Relationships =
        "http://schemas.openxmlformats.org/package/2006/relationships";

    private static readonly string[] RequiredEntries =
    [
        "[Content_Types].xml",
        "_rels/.rels",
        "docProps/core.xml",
        "docProps/app.xml",
        "xl/workbook.xml",
        "xl/_rels/workbook.xml.rels",
        "xl/styles.xml",
        "xl/worksheets/sheet1.xml",
        "xl/worksheets/sheet2.xml",
        "xl/worksheets/sheet3.xml",
        "xl/worksheets/sheet4.xml",
        "xl/worksheets/sheet5.xml",
        "xl/worksheets/sheet6.xml",
    ];

    public static void Validate(string path, ProfessionalReport report)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(report);

        using var archive = ZipFile.OpenRead(path);
        foreach (var entryName in RequiredEntries)
        {
            var entry = archive.GetEntry(entryName)
                ?? throw new InvalidDataException($"报告工作簿缺少条目: {entryName}");
            try
            {
                using var stream = entry.Open();
                _ = XDocument.Load(stream);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new InvalidDataException(
                    $"报告工作簿条目不是合法 XML: {entryName} ({ex.Message})",
                    ex);
            }
        }

        if (archive.Entries.Any(static entry =>
                entry.FullName.Contains("externalLink", StringComparison.OrdinalIgnoreCase)
                || entry.FullName.Contains("vbaProject", StringComparison.OrdinalIgnoreCase)
                || entry.FullName.Contains("embeddings/", StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("报告工作簿不得包含外链、宏或嵌入对象。");
        }

        ValidateContentTypes(archive);
        ValidateWorkbook(archive, report);
        var styles = ValidateStyles(archive);
        ValidateSummarySheet(archive, report, styles);
        ValidateDailySheet(archive, report, styles);
        ValidateDetailSheet(archive, report, styles);
        ValidateDeviceSheet(archive, report, styles);
        ValidateRunSheet(archive, report, styles);
        ValidateNotesSheet(archive, report);
        ValidateDocumentProperties(archive, report);
    }

    private static void ValidateContentTypes(ZipArchive archive)
    {
        var document = LoadXml(archive, "[Content_Types].xml");
        var overrides = document
            .Descendants(ContentTypes + "Override")
            .Select(static element => (string?)element.Attribute("PartName"))
            .Where(static value => value is not null)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var part in new[]
                 {
                     "/docProps/core.xml",
                     "/docProps/app.xml",
                     "/xl/workbook.xml",
                     "/xl/styles.xml",
                     "/xl/worksheets/sheet1.xml",
                     "/xl/worksheets/sheet2.xml",
                     "/xl/worksheets/sheet3.xml",
                     "/xl/worksheets/sheet4.xml",
                     "/xl/worksheets/sheet5.xml",
                     "/xl/worksheets/sheet6.xml",
                 })
        {
            if (!overrides.Contains(part))
            {
                throw new InvalidDataException($"报告工作簿内容类型缺少部件: {part}");
            }
        }

        var rootRelationships = LoadXml(archive, "_rels/.rels");
        var targets = rootRelationships
            .Descendants(Relationships + "Relationship")
            .Select(static element => ((string?)element.Attribute("Target"))?.TrimStart('/'))
            .Where(static value => value is not null)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!targets.Contains("xl/workbook.xml")
            || !targets.Contains("docProps/core.xml")
            || !targets.Contains("docProps/app.xml"))
        {
            throw new InvalidDataException("报告工作簿根关系缺少工作簿或文档属性部件。");
        }
    }

    private static void ValidateWorkbook(ZipArchive archive, ProfessionalReport report)
    {
        var workbook = LoadXml(archive, "xl/workbook.xml");
        var sheets = workbook.Descendants(Spreadsheet + "sheet").ToList();
        if (sheets.Count != ProfessionalReportContract.SheetNames.Length)
        {
            throw new InvalidDataException("报告工作簿工作表数量不符合专业报告契约。");
        }

        for (var index = 0; index < sheets.Count; index++)
        {
            var expected = ProfessionalReportContract.SheetNames[index];
            var actual = (string?)sheets[index].Attribute("name");
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"报告工作簿第 {index + 1} 个工作表应为“{expected}”，实际为“{actual}”。");
            }
        }

        var definedNames = workbook
            .Descendants(Spreadsheet + "definedName")
            .Where(static element =>
                string.Equals((string?)element.Attribute("name"), "_xlnm.Print_Titles", StringComparison.Ordinal))
            .ToList();
        if (definedNames.Count != ProfessionalReportContract.PrintedTitleSheetCount)
        {
            throw new InvalidDataException("报告工作簿打印标题 definedName 数量不符合契约。");
        }

        foreach (var definedName in definedNames)
        {
            var localSheetId = (string?)definedName.Attribute("localSheetId");
            if (string.IsNullOrWhiteSpace(localSheetId)
                || !definedName.Value.Contains("$1:$1", StringComparison.Ordinal))
            {
                throw new InvalidDataException("报告工作簿打印标题必须重复首行 $1:$1。");
            }
        }

        var workbookRelationships = LoadXml(archive, "xl/_rels/workbook.xml.rels");
        var targets = workbookRelationships
            .Descendants(Relationships + "Relationship")
            .Select(static element => (string?)element.Attribute("Target"))
            .Where(static value => value is not null)
            .ToList();
        for (var index = 1; index <= ProfessionalReportContract.SheetNames.Length; index++)
        {
            if (!targets.Contains($"worksheets/sheet{index}.xml", StringComparer.Ordinal))
            {
                throw new InvalidDataException($"报告工作簿关系缺少 sheet{index}.xml。");
            }
        }

        if (!targets.Contains("styles.xml", StringComparer.Ordinal))
        {
            throw new InvalidDataException("报告工作簿关系缺少 styles.xml。");
        }
    }

    private static XDocument ValidateStyles(ZipArchive archive)
    {
        var styles = LoadXml(archive, "xl/styles.xml");
        var numberFormat = styles
            .Descendants(Spreadsheet + "numFmt")
            .SingleOrDefault(element =>
                string.Equals(
                    (string?)element.Attribute("numFmtId"),
                    ProfessionalReportContract.DateNumberFormatId.ToString(CultureInfo.InvariantCulture),
                    StringComparison.Ordinal));
        if (numberFormat is null
            || !string.Equals(
                (string?)numberFormat.Attribute("formatCode"),
                ProfessionalReportContract.DateNumberFormatCode,
                StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿缺少 yyyy-mm-dd 日期格式。");
        }

        var fonts = styles.Descendants(Spreadsheet + "font").ToList();
        if (!fonts.Any(static font =>
                font.Elements(Spreadsheet + "sz").Any(element => string.Equals((string?)element.Attribute("val"), "11", StringComparison.Ordinal))
                && font.Elements(Spreadsheet + "name").Any(element => string.Equals((string?)element.Attribute("val"), "Microsoft YaHei", StringComparison.Ordinal))
                && font.Elements(Spreadsheet + "color").Any(element => string.Equals((string?)element.Attribute("rgb"), "FF1A1A1A", StringComparison.Ordinal)))
            || !fonts.Any(static font => font.Elements(Spreadsheet + "sz").Any(element => string.Equals((string?)element.Attribute("val"), "20", StringComparison.Ordinal)))
            || !fonts.Any(static font => font.Elements(Spreadsheet + "sz").Any(element => string.Equals((string?)element.Attribute("val"), "12", StringComparison.Ordinal)))
            || !fonts.Any(static font => font.Elements(Spreadsheet + "sz").Any(element => string.Equals((string?)element.Attribute("val"), "9", StringComparison.Ordinal)))
            || !fonts.Any(static font => font.Elements(Spreadsheet + "color").Any(element => string.Equals((string?)element.Attribute("rgb"), "FFFFFFFF", StringComparison.Ordinal))))
        {
            throw new InvalidDataException("报告工作簿字体不符合 Microsoft YaHei 11/20/12/9 与白色表头契约。");
        }

        var fillColors = styles
            .Descendants(Spreadsheet + "fill")
            .Select(static fill => fill
                .Descendants(Spreadsheet + "fgColor")
                .Select(static color => (string?)color.Attribute("rgb"))
                .FirstOrDefault())
            .Where(static color => color is not null)
            .ToHashSet(StringComparer.Ordinal);
        foreach (var required in new[]
                 {
                     "FF262626",
                     "FFF7F7F7",
                     "FFFFF1CC",
                     "FFFDE7E9",
                     "FFFFF4CE",
                     "FFE8EEF7",
                 })
        {
            if (!fillColors.Contains(required))
            {
                throw new InvalidDataException($"报告工作簿缺少样式填充色 {required}。");
            }
        }

        var headerStyle = styles
            .Descendants(Spreadsheet + "cellXfs")
            .Elements(Spreadsheet + "xf")
            .ElementAt(1);
        if (string.IsNullOrWhiteSpace((string?)headerStyle.Attribute("applyFill"))
            || string.IsNullOrWhiteSpace((string?)headerStyle.Attribute("applyFont")))
        {
            throw new InvalidDataException("报告工作簿表头样式必须应用字体与填充。");
        }

        return styles;
    }

    private static void ValidateSummarySheet(
        ZipArchive archive,
        ProfessionalReport report,
        XDocument styles)
    {
        var worksheet = LoadXml(archive, "xl/worksheets/sheet1.xml");
        ValidateNoFormulaOrMerges(worksheet);
        ValidatePageSetup(worksheet, paperSize: 9, orientation: "portrait");
        ValidateHeaderFooter(worksheet, report.ReportNumber);
        ValidateRows(
            worksheet,
            ProfessionalReportContract.SummaryColumnCount,
            report.SummaryEntries.Count);
        var rows = Rows(worksheet);
        for (var index = 0; index < report.SummaryEntries.Count; index++)
        {
            var entry = report.SummaryEntries[index];
            var label = ReadCell(rows[index], 1, index + 1);
            if (!string.Equals(label, ProfessionalReportText.PrepareCellText(entry.Label), StringComparison.Ordinal))
            {
                throw new InvalidDataException($"报告摘要第 {index + 1} 行标签不符合契约。");
            }

            if (!string.IsNullOrWhiteSpace(entry.Value)
                && !string.Equals(
                    ReadCell(rows[index], 2, index + 1),
                    ProfessionalReportText.PrepareCellText(entry.Value),
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException($"报告摘要“{entry.Label}”内容不符合契约。");
            }
        }

        foreach (var required in new[]
                 {
                     "报告编号",
                     "报告文件名",
                     "生成时间",
                     "检测耗时",
                     "输入根目录",
                     "扫描文件数",
                     "有效处理文件数",
                     "正常文件数",
                     "异常文件数",
                     "跳过文件数",
                     "设备总数",
                     "设备日数",
                     "异常设备数",
                     "异常记录数",
                     "异常明细条数",
                     "日期范围",
                     "总体结论",
                     "方法 / 规则版本",
                     "阈值摘要",
                     "声明与限制",
                     "编制",
                     "审核",
                     "批准",
                 })
        {
            if (!report.SummaryEntries.Any(entry => string.Equals(entry.Label, required, StringComparison.Ordinal)))
            {
                throw new InvalidDataException($"报告摘要缺少必填项目: {required}");
            }
        }

        if (!report.SummaryEntries.Any(static entry =>
                entry.Kind == ReportSummaryRowKind.End
                && entry.Label.Contains("报告结束", StringComparison.Ordinal)))
        {
            throw new InvalidDataException("报告摘要缺少报告结束标识。");
        }

        var lastRow = report.SummaryEntries[^1];
        if (lastRow.Kind == ReportSummaryRowKind.End)
        {
            var endCell = ReadCell(rows[^1], 1, rows.Length);
            if (!endCell.Contains("报告结束", StringComparison.Ordinal))
            {
                throw new InvalidDataException("报告摘要结束行内容不符合契约。");
            }
        }

        if (!HasNonEmptyColumns(worksheet, ProfessionalReportContract.SummaryColumnCount))
        {
            throw new InvalidDataException("报告摘要不得包含空列。");
        }
    }

    private static void ValidateDailySheet(
        ZipArchive archive,
        ProfessionalReport report,
        XDocument styles)
    {
        var worksheet = LoadXml(archive, "xl/worksheets/sheet2.xml");
        ValidateNoFormulaOrMerges(worksheet);
        ValidatePageSetup(worksheet, paperSize: 9, orientation: "landscape");
        ValidateHeaderFooter(worksheet, report.ReportNumber);
        var expectedRows = 1 + report.DailyRows.Count;
        ValidateRows(worksheet, ProfessionalReportContract.DailyColumnCount, expectedRows);
        var rows = Rows(worksheet);
        ValidateHeader(rows[0], ProfessionalReportContract.DailyHeaders);
        var pane = worksheet.Descendants(Spreadsheet + "pane").SingleOrDefault();
        if (pane is null
            || !string.Equals((string?)pane.Attribute("topLeftCell"), "D2", StringComparison.Ordinal)
            || !string.Equals((string?)pane.Attribute("state"), "frozen", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿设备日检必须冻结 D2。");
        }

        ValidateAutoFilter(worksheet, $"A1:L{expectedRows}");
        for (var index = 0; index < report.DailyRows.Count; index++)
        {
            var row = report.DailyRows[index];
            var actual = rows[index + 1];
            var rowIndex = index + 2;
            if (!CellEquals(actual, 1, rowIndex, row.Device)
                || !CellEquals(actual, 3, rowIndex, row.Conclusion)
                || !CellEquals(actual, 5, rowIndex, row.DeviceId)
                || !CellEquals(actual, 10, rowIndex, row.DataQuality))
            {
                throw new InvalidDataException($"设备日检第 {rowIndex} 行设备、结论、设备标识或数据质量不符合契约。");
            }

            if (!string.Equals(ReadCell(actual, 8, rowIndex), row.AnomalyCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
            {
                throw new InvalidDataException($"设备日检第 {rowIndex} 行异常项数不是数值。");
            }
        }

        if (!HasNonEmptyColumns(worksheet, ProfessionalReportContract.DailyColumnCount))
        {
            throw new InvalidDataException("设备日检不得包含空列。");
        }

        ValidateHeaderStyle(rows[0], styles);
    }

    private static void ValidateDetailSheet(
        ZipArchive archive,
        ProfessionalReport report,
        XDocument styles)
    {
        var worksheet = LoadXml(archive, "xl/worksheets/sheet3.xml");
        ValidateNoFormulaOrMerges(worksheet);
        ValidatePageSetup(worksheet, paperSize: 8, orientation: "landscape");
        ValidateHeaderFooter(worksheet, report.ReportNumber);
        var dataRows = Math.Max(1, report.DetailRows.Count);
        var expectedRows = 1 + dataRows;
        ValidateRows(worksheet, ProfessionalReportContract.DetailColumnCount, expectedRows);
        var rows = Rows(worksheet);
        ValidateHeader(rows[0], ProfessionalReportContract.DetailHeaders);
        ValidateAutoFilter(worksheet, $"A1:Q{expectedRows}");
        if (report.DetailRows.Count > 0)
        {
            for (var index = 0; index < report.DetailRows.Count; index++)
            {
                var row = report.DetailRows[index];
                var actual = rows[index + 1];
                var rowIndex = index + 2;
                if (!CellEquals(actual, 1, rowIndex, row.Severity)
                    || !CellEquals(actual, 2, rowIndex, row.Device)
                    || !CellEquals(actual, 3, rowIndex, row.Time)
                    || !CellEquals(actual, 4, rowIndex, row.Issue)
                    || !CellEquals(actual, 6, rowIndex, row.Recommendation)
                    || !CellEquals(actual, 7, rowIndex, row.DeviceId)
                    || !CellEquals(actual, 8, rowIndex, row.Location)
                    || !CellEquals(actual, 9, rowIndex, row.IssueType)
                    || !CellEquals(actual, 10, rowIndex, row.Detail)
                    || !CellEquals(actual, 11, rowIndex, row.ActualValue)
                    || !CellEquals(actual, 12, rowIndex, row.LowerBound)
                    || !CellEquals(actual, 13, rowIndex, row.UpperBound)
                    || !CellEquals(actual, 14, rowIndex, row.Unit)
                    || !CellEquals(actual, 15, rowIndex, row.Basis)
                    || !CellEquals(actual, 16, rowIndex, row.SourceFile)
                    || !CellEquals(actual, 17, rowIndex, row.SourceLine))
                {
                    throw new InvalidDataException($"异常明细第 {rowIndex} 行字段不符合数据集契约。");
                }
            }

            if (!HasAnomalyValueFill(worksheet, styles))
            {
                throw new InvalidDataException("异常明细的异常值单元格必须使用浅黄填充。");
            }
        }

        if (!HasNonEmptyColumns(worksheet, ProfessionalReportContract.DetailColumnCount))
        {
            throw new InvalidDataException("异常明细不得包含空列。");
        }
    }

    private static void ValidateDeviceSheet(
        ZipArchive archive,
        ProfessionalReport report,
        XDocument styles)
    {
        var worksheet = LoadXml(archive, "xl/worksheets/sheet4.xml");
        ValidateNoFormulaOrMerges(worksheet);
        ValidatePageSetup(worksheet, paperSize: 8, orientation: "landscape");
        ValidateHeaderFooter(worksheet, report.ReportNumber);
        var dataRows = Math.Max(1, report.DeviceRows.Count);
        var expectedRows = 1 + dataRows;
        ValidateRows(worksheet, ProfessionalReportContract.DeviceColumnCount, expectedRows);
        var rows = Rows(worksheet);
        ValidateHeader(rows[0], ProfessionalReportContract.DeviceHeaders);
        ValidateAutoFilter(worksheet, $"A1:M{expectedRows}");
        if (report.DeviceRows.Count > 0)
        {
            for (var index = 0; index < report.DeviceRows.Count; index++)
            {
                var row = report.DeviceRows[index];
                var actual = rows[index + 1];
                var rowIndex = index + 2;
                if (!CellEquals(actual, 1, rowIndex, row.Location)
                    || !CellEquals(actual, 2, rowIndex, row.DeviceId)
                    || !CellEquals(actual, 3, rowIndex, row.Name)
                    || !CellEquals(actual, 4, rowIndex, row.Status)
                    || !CellEquals(actual, 6, rowIndex, row.DayCounts)
                    || !CellEquals(actual, 8, rowIndex, row.MainIssueTypes)
                    || !CellEquals(actual, 10, rowIndex, row.FirstLastAnomaly)
                    || !CellEquals(actual, 11, rowIndex, row.PriorityCounts)
                    || !CellEquals(actual, 12, rowIndex, row.Sources)
                    || !CellEquals(actual, 13, rowIndex, row.Recommendation))
                {
                    throw new InvalidDataException($"设备汇总第 {rowIndex} 行字段不符合数据集契约。");
                }

                if (!string.Equals(ReadCell(actual, 5, rowIndex), row.DeviceDays.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    || !string.Equals(ReadCell(actual, 7, rowIndex), row.AnomalyRecords.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal))
                {
                    throw new InvalidDataException($"设备汇总第 {rowIndex} 行设备日数或异常记录数不是数值。");
                }
            }
        }

        if (!HasNonEmptyColumns(worksheet, ProfessionalReportContract.DeviceColumnCount))
        {
            throw new InvalidDataException("设备汇总不得包含空列。");
        }
    }

    private static void ValidateRunSheet(
        ZipArchive archive,
        ProfessionalReport report,
        XDocument styles)
    {
        var worksheet = LoadXml(archive, "xl/worksheets/sheet5.xml");
        ValidateNoFormulaOrMerges(worksheet);
        ValidatePageSetup(worksheet, paperSize: 8, orientation: "landscape");
        ValidateHeaderFooter(worksheet, report.ReportNumber);
        var dataRows = Math.Max(1, report.RunRows.Count);
        var expectedRows = 1 + dataRows;
        ValidateRows(worksheet, ProfessionalReportContract.RunColumnCount, expectedRows);
        var rows = Rows(worksheet);
        ValidateHeader(rows[0], ProfessionalReportContract.RunHeaders);
        ValidateAutoFilter(worksheet, $"A1:O{expectedRows}");
        if (report.RunRows.Count > 0)
        {
            for (var index = 0; index < report.RunRows.Count; index++)
            {
                var row = report.RunRows[index];
                var actual = rows[index + 1];
                var rowIndex = index + 2;
                if (!CellEquals(actual, 1, rowIndex, row.Device)
                    || !CellEquals(actual, 3, rowIndex, row.Metric)
                    || !string.Equals(ReadCell(actual, 8, rowIndex), row.SampleCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    || !string.Equals(ReadCell(actual, 9, rowIndex), row.InvalidCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    || !string.Equals(ReadCell(actual, 10, rowIndex), row.MissingCount.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    || !CellEquals(actual, 14, rowIndex, row.Verdict))
                {
                    throw new InvalidDataException($"运行数据第 {rowIndex} 行指标、样本或判定不符合契约。");
                }
            }
        }

        if (!HasNonEmptyColumns(worksheet, ProfessionalReportContract.RunColumnCount))
        {
            throw new InvalidDataException("运行数据不得包含空列。");
        }
    }

    private static void ValidateNotesSheet(ZipArchive archive, ProfessionalReport report)
    {
        var worksheet = LoadXml(archive, "xl/worksheets/sheet6.xml");
        ValidateNoFormulaOrMerges(worksheet);
        ValidatePageSetup(worksheet, paperSize: 9, orientation: "portrait");
        ValidateHeaderFooter(worksheet, report.ReportNumber);
        var rows = Rows(worksheet);
        if (rows.Length < 2)
        {
            throw new InvalidDataException("检测说明不得为空。");
        }

        ValidateRows(worksheet, ProfessionalReportContract.NotesColumnCount, rows.Length);
        var first = ReadCell(rows[0], 1, 1);
        if (!string.Equals(first, ProfessionalReportContract.NotesSheet, StringComparison.Ordinal))
        {
            throw new InvalidDataException("检测说明首行标题不符合契约。");
        }

        if (!HasNonEmptyColumns(worksheet, ProfessionalReportContract.NotesColumnCount))
        {
            throw new InvalidDataException("检测说明不得包含空列。");
        }
    }

    private static void ValidateDocumentProperties(ZipArchive archive, ProfessionalReport report)
    {
        var core = LoadXml(archive, "docProps/core.xml");
        var title = core
            .Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "title")?.Value ?? "";
        if (!title.Contains(report.ReportNumber, StringComparison.Ordinal))
        {
            throw new InvalidDataException("docProps/core.xml 标题缺少报告编号。");
        }

        var app = LoadXml(archive, "docProps/app.xml");
        var application = app
            .Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "Application")?.Value;
        if (!string.Equals(application, "E-Detection", StringComparison.Ordinal))
        {
            throw new InvalidDataException("docProps/app.xml 应用名称不符合契约。");
        }

        var titles = app
            .Descendants()
            .Where(element => element.Name.LocalName == "lpstr")
            .Select(static element => element.Value)
            .ToList();
        if (!ProfessionalReportContract.SheetNames.All(name => titles.Contains(name, StringComparer.Ordinal)))
        {
            throw new InvalidDataException("docProps/app.xml 工作表目录不符合契约。");
        }
    }

    private static void ValidateRows(XDocument worksheet, int expectedColumns, int expectedRows)
    {
        var rows = Rows(worksheet);
        if (rows.Length != expectedRows)
        {
            throw new InvalidDataException(
                $"报告工作表行数不符合数据集契约：期望 {expectedRows}，实际 {rows.Length}。");
        }

        for (var index = 0; index < rows.Length; index++)
        {
            var cells = rows[index].Elements(Spreadsheet + "c").ToList();
            if (cells.Count != expectedColumns)
            {
                throw new InvalidDataException(
                    $"报告工作表第 {index + 1} 行必须恰好包含 {expectedColumns} 列，实际 {cells.Count}。");
            }

            if (!cells.Any(static cell => !string.IsNullOrWhiteSpace(CellText(cell))))
            {
                throw new InvalidDataException($"报告工作表第 {index + 1} 行不得为空行。");
            }
        }
    }

    private static void ValidateHeader(XElement row, IReadOnlyList<string> expected)
    {
        for (var index = 0; index < expected.Count; index++)
        {
            var actual = ReadCell(row, index + 1, 1);
            if (!string.Equals(actual, expected[index], StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"报告工作表第 {index + 1} 列表头应为“{expected[index]}”，实际为“{actual}”。");
            }
        }
    }

    private static void ValidateNoFormulaOrMerges(XDocument worksheet)
    {
        if (worksheet.Descendants(Spreadsheet + "f").Any())
        {
            throw new InvalidDataException("报告工作簿不得包含公式。");
        }

        if (worksheet.Descendants(Spreadsheet + "mergeCells").Any())
        {
            throw new InvalidDataException("报告工作簿不得包含合并单元格。");
        }

        if (worksheet.Descendants(Spreadsheet + "hyperlinks").Any())
        {
            throw new InvalidDataException("报告工作簿不得包含超链接。");
        }
    }

    private static void ValidatePageSetup(XDocument worksheet, int paperSize, string orientation)
    {
        var view = worksheet.Descendants(Spreadsheet + "sheetView").SingleOrDefault();
        if (view is null
            || !string.Equals((string?)view.Attribute("showGridLines"), "0", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿必须隐藏网格线。");
        }

        var fitToPage = worksheet
            .Descendants(Spreadsheet + "pageSetUpPr")
            .SingleOrDefault();
        if (fitToPage is null
            || !string.Equals((string?)fitToPage.Attribute("fitToPage"), "1", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿必须启用 fitToPage。");
        }

        var pageSetup = worksheet.Descendants(Spreadsheet + "pageSetup").SingleOrDefault();
        if (pageSetup is null
            || !string.Equals((string?)pageSetup.Attribute("fitToWidth"), "1", StringComparison.Ordinal)
            || !string.Equals((string?)pageSetup.Attribute("fitToHeight"), "0", StringComparison.Ordinal)
            || !string.Equals((string?)pageSetup.Attribute("paperSize"), paperSize.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            || !string.Equals((string?)pageSetup.Attribute("orientation"), orientation, StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿页面设置不符合打印契约。");
        }
    }

    private static void ValidateHeaderFooter(XDocument worksheet, string reportNumber)
    {
        var header = worksheet.Descendants(Spreadsheet + "oddHeader").SingleOrDefault()?.Value ?? "";
        var footer = worksheet.Descendants(Spreadsheet + "oddFooter").SingleOrDefault()?.Value ?? "";
        if (!header.Contains(reportNumber, StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿页眉缺少报告编号。");
        }

        if (!footer.Contains("&P", StringComparison.Ordinal)
            || !footer.Contains("&N", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿页脚缺少页码。");
        }
    }

    private static void ValidateAutoFilter(XDocument worksheet, string expectedReference)
    {
        var autoFilter = worksheet.Descendants(Spreadsheet + "autoFilter").SingleOrDefault();
        if (autoFilter is null
            || !string.Equals((string?)autoFilter.Attribute("ref"), expectedReference, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"报告工作簿自动筛选必须覆盖 {expectedReference}。");
        }
    }

    private static bool HasNonEmptyColumns(
        XDocument worksheet,
        int expectedColumns)
    {
        var rows = Rows(worksheet);
        for (var column = 1; column <= expectedColumns; column++)
        {
            if (!rows.Any(row => !string.IsNullOrWhiteSpace(ReadCell(row, column, 0))))
            {
                return false;
            }
        }

        return true;
    }

    private static bool HasAnomalyValueFill(XDocument worksheet, XDocument styles)
    {
        var fillColors = GetFillColors(styles);
        var cellXfs = styles.Descendants(Spreadsheet + "cellXfs")
            .Elements(Spreadsheet + "xf")
            .ToList();
        foreach (var cell in worksheet.Descendants(Spreadsheet + "c"))
        {
            var styleIndex = (string?)cell.Attribute("s");
            if (!int.TryParse(styleIndex, NumberStyles.None, CultureInfo.InvariantCulture, out var index)
                || index < 0
                || index >= cellXfs.Count)
            {
                continue;
            }

            var fillId = (string?)cellXfs[index].Attribute("fillId");
            if (int.TryParse(fillId, NumberStyles.None, CultureInfo.InvariantCulture, out var fillIndex)
                && fillIndex >= 0
                && fillIndex < fillColors.Count
                && string.Equals(fillColors[fillIndex], "FFFFF1CC", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static void ValidateHeaderStyle(XElement row, XDocument styles)
    {
        var cell = row.Elements(Spreadsheet + "c").FirstOrDefault();
        if (cell is null)
        {
            throw new InvalidDataException("报告工作表缺少表头单元格。");
        }

        var styleIndex = (string?)cell.Attribute("s");
        if (!int.TryParse(styleIndex, NumberStyles.None, CultureInfo.InvariantCulture, out var index))
        {
            throw new InvalidDataException("报告工作表表头缺少样式。");
        }

        var xfs = styles.Descendants(Spreadsheet + "cellXfs").Elements(Spreadsheet + "xf").ToList();
        if (index < 0 || index >= xfs.Count)
        {
            throw new InvalidDataException("报告工作表表头样式索引无效。");
        }

        var fillId = (string?)xfs[index].Attribute("fillId");
        var fills = GetFillColors(styles);
        if (!int.TryParse(fillId, NumberStyles.None, CultureInfo.InvariantCulture, out var fillIndex)
            || fillIndex < 0
            || fillIndex >= fills.Count
            || !string.Equals(fills[fillIndex], "FF262626", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作表表头必须使用 #262626 填充。");
        }
    }

    private static List<string?> GetFillColors(XDocument styles) =>
        styles.Descendants(Spreadsheet + "fill")
            .Select(static fill => fill
                .Descendants(Spreadsheet + "fgColor")
                .Select(static color => (string?)color.Attribute("rgb"))
                .FirstOrDefault())
            .ToList();

    private static XElement[] Rows(XDocument worksheet) =>
        worksheet
            .Descendants(Spreadsheet + "sheetData")
            .Elements(Spreadsheet + "row")
            .ToArray();

    private static bool CellEquals(
        XElement row,
        int columnIndex,
        int rowIndex,
        string expected) =>
        string.Equals(
            ReadCell(row, columnIndex, rowIndex),
            ProfessionalReportText.PrepareCellText(expected),
            StringComparison.Ordinal);

    private static string ReadCell(XElement row, int columnIndex, int rowIndex)
    {
        var referenceSuffix = rowIndex > 0 ? rowIndex.ToString(CultureInfo.InvariantCulture) : "";
        var cell = row
            .Elements(Spreadsheet + "c")
            .FirstOrDefault(element =>
            {
                var reference = (string?)element.Attribute("r") ?? "";
                var column = new string(reference.TakeWhile(char.IsLetter).ToArray());
                return string.Equals(column, ColumnName(columnIndex), StringComparison.Ordinal)
                       && (referenceSuffix.Length == 0
                           || reference.EndsWith(referenceSuffix, StringComparison.Ordinal));
            });
        return cell is null ? "" : CellText(cell);
    }

    private static string CellText(XElement cell) =>
        cell.Descendants(Spreadsheet + "t").FirstOrDefault()?.Value
        ?? cell.Elements(Spreadsheet + "v").FirstOrDefault()?.Value
        ?? "";

    private static string ColumnName(int columnIndex)
    {
        if (columnIndex < 1 || columnIndex > 26)
        {
            throw new ArgumentOutOfRangeException(nameof(columnIndex));
        }

        return ((char)('A' + columnIndex - 1)).ToString();
    }

    private static XDocument LoadXml(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName)
            ?? throw new InvalidDataException($"报告工作簿缺少条目: {entryName}");
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }
}
