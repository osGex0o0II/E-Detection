using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml.Linq;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private const string DailySheetName = "设备日检";

    private static string WriteNativeExcelReport(
        string outputRoot,
        IReadOnlyList<NativeReportFileRow> reportFiles,
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = DailyReportComposer.Compose(reportFiles, details, cancellationToken);
        if (rows.Count == 0)
        {
            throw new InvalidDataException("没有可写入的设备日检行。");
        }

        Directory.CreateDirectory(outputRoot);
        var reportPath = GetUniqueReportPath(outputRoot);
        var temporaryPath = Path.Combine(
            outputRoot,
            $".{Path.GetFileName(reportPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var archive = ZipFile.Open(temporaryPath, ZipArchiveMode.Create))
            {
                AddZipEntry(
                    archive,
                    "[Content_Types].xml",
                    """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
                      <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
                      <Default Extension="xml" ContentType="application/xml"/>
                      <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
                      <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
                      <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
                    </Types>
                    """);
                AddZipEntry(
                    archive,
                    "_rels/.rels",
                    """
                    <?xml version="1.0" encoding="UTF-8"?>
                    <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
                      <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
                    </Relationships>
                    """);
                AddZipEntry(archive, "xl/workbook.xml", BuildWorkbookXml());
                AddZipEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRelationshipsXml());
                AddZipEntry(archive, "xl/styles.xml", BuildStylesXml());
                AddZipEntry(archive, "xl/worksheets/sheet1.xml", BuildDailyWorksheetXml(rows, cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
            }

            ValidateWorkbookArchive(temporaryPath, rows.Count);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, reportPath);
            return reportPath;
        }
        catch
        {
            TryDeleteFile(temporaryPath);
            throw;
        }
    }

    private static string BuildWorkbookXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets>
            <sheet name="设备日检" sheetId="1" r:id="rId1"/>
          </sheets>
        </workbook>
        """;

    private static string BuildWorkbookRelationshipsXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
        </Relationships>
        """;

    private static string BuildStylesXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="1">
            <numFmt numFmtId="164" formatCode="yyyy-mm-dd"/>
          </numFmts>
          <fonts count="4">
            <font><sz val="11"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><color rgb="FF9C0006"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><color rgb="FF006100"/><name val="Calibri"/></font>
          </fonts>
          <fills count="5">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF1F4E78"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFFC7CE"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFC6EFCE"/><bgColor indexed="64"/></patternFill></fill>
          </fills>
          <borders count="2">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border><left style="thin"><color rgb="FFD9E2F3"/></left><right style="thin"><color rgb="FFD9E2F3"/></right><top style="thin"><color rgb="FFD9E2F3"/></top><bottom style="thin"><color rgb="FFD9E2F3"/></bottom><diagonal/></border>
          </borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="5">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="0" fontId="2" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="0" fontId="3" fillId="4" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
          </cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    private static string BuildDailyWorksheetXml(
        IReadOnlyList<DailyReportRow> rows,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var lastRow = rows.Count + 1;
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        builder.AppendLine("""<sheetViews><sheetView workbookViewId="0"><pane xSplit="1" ySplit="1" topLeftCell="B2" activePane="bottomRight" state="frozen"/><selection pane="bottomRight" activeCell="B2" sqref="B2"/></sheetView></sheetViews>""");
        builder.AppendLine("""<cols><col min="1" max="1" width="28" customWidth="1"/><col min="2" max="2" width="12" customWidth="1"/><col min="3" max="3" width="10" customWidth="1"/><col min="4" max="4" width="70" customWidth="1"/></cols>""");
        builder.AppendLine("<sheetData>");
        AppendHeaderRow(builder);
        for (var index = 0; index < rows.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AppendDailyRow(builder, rows[index], index + 2);
        }

        builder.AppendLine("</sheetData>");
        builder.AppendLine(CultureInfo.InvariantCulture, $"<autoFilter ref=\"A1:D{lastRow}\"/>");
        builder.AppendLine("</worksheet>");
        return builder.ToString();
    }

    private static void AppendHeaderRow(StringBuilder builder)
    {
        builder.AppendLine("""<row r="1" ht="22" customHeight="1">""");
        AppendTextCell(builder, "设备", "A", 1, 1);
        AppendTextCell(builder, "日期", "B", 1, 1);
        AppendTextCell(builder, "结论", "C", 1, 1);
        AppendTextCell(builder, "异常摘要", "D", 1, 1);
        builder.AppendLine("</row>");
    }

    private static void AppendDailyRow(StringBuilder builder, DailyReportRow row, int rowIndex)
    {
        builder.Append(CultureInfo.InvariantCulture, $"<row r=\"{rowIndex}\">");
        AppendTextCell(builder, row.Device, "A", rowIndex, 0);
        if (row.Date.HasValue)
        {
            AppendNumberCell(
                builder,
                row.Date.Value.Date.ToOADate(),
                "B",
                rowIndex,
                2);
        }
        else
        {
            AppendTextCell(builder, DailyReportComposer.UnknownDate, "B", rowIndex, 2);
        }

        AppendTextCell(
            builder,
            row.Conclusion,
            "C",
            rowIndex,
            string.Equals(row.Conclusion, DailyReportComposer.FaultConclusion, StringComparison.Ordinal) ? 3 : 4);
        AppendTextCell(builder, row.Summary, "D", rowIndex, 0);
        builder.AppendLine("</row>");
    }

    private static void AppendTextCell(
        StringBuilder builder,
        string value,
        string columnName,
        int rowIndex,
        int styleIndex)
    {
        var cellReference = $"{columnName}{rowIndex}";
        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{cellReference}\" s=\"{styleIndex}\" t=\"inlineStr\"><is><t>{EscapeXml(EscapeExcelFormulaText(value))}</t></is></c>");
    }

    private static void AppendNumberCell(
        StringBuilder builder,
        double value,
        string columnName,
        int rowIndex,
        int styleIndex)
    {
        var cellReference = $"{columnName}{rowIndex}";
        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{cellReference}\" s=\"{styleIndex}\"><v>{value.ToString("R", CultureInfo.InvariantCulture)}</v></c>");
    }

    private static void ValidateWorkbookArchive(string path, int expectedDataRows)
    {
        string[] requiredEntries =
        [
            "[Content_Types].xml",
            "_rels/.rels",
            "xl/workbook.xml",
            "xl/_rels/workbook.xml.rels",
            "xl/styles.xml",
            "xl/worksheets/sheet1.xml",
        ];
        using var archive = ZipFile.OpenRead(path);
        foreach (var entryName in requiredEntries)
        {
            var entry = archive.GetEntry(entryName);
            if (entry is null)
            {
                throw new InvalidDataException($"报告工作簿缺少条目: {entryName}");
            }

            // Presence is not validity.  Parsing each part is what makes this a
            // gate: a workbook that Excel cannot open must never be published
            // and announced as a completed report.
            try
            {
                using var stream = entry.Open();
                _ = XDocument.Load(stream);
            }
            catch (System.Xml.XmlException ex)
            {
                throw new InvalidDataException($"报告工作簿条目不是合法 XML: {entryName} ({ex.Message})", ex);
            }
        }

        var worksheetEntries = archive.Entries
            .Where(static entry => entry.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal))
            .Select(static entry => entry.FullName)
            .ToList();
        if (worksheetEntries.Count != 1
            || !string.Equals(worksheetEntries[0], "xl/worksheets/sheet1.xml", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿必须只包含一个设备日检工作表。");
        }

        XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        var workbook = LoadArchiveXml(archive, "xl/workbook.xml");
        var sheets = workbook.Descendants(ns + "sheet").ToList();
        if (sheets.Count != 1
            || !string.Equals((string?)sheets[0].Attribute("name"), DailySheetName, StringComparison.Ordinal))
        {
            throw new InvalidDataException($"报告工作簿必须只包含“{DailySheetName}”工作表。");
        }

        var styles = LoadArchiveXml(archive, "xl/styles.xml");
        var numberFormat = styles.Descendants(ns + "numFmt").SingleOrDefault();
        if (numberFormat is null
            || !string.Equals((string?)numberFormat.Attribute("numFmtId"), "164", StringComparison.Ordinal)
            || !string.Equals((string?)numberFormat.Attribute("formatCode"), "yyyy-mm-dd", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿缺少 yyyy-mm-dd 日期格式。");
        }

        var worksheet = LoadArchiveXml(archive, "xl/worksheets/sheet1.xml");
        var rows = worksheet.Descendants(ns + "row").ToList();
        if (rows.Count != expectedDataRows + 1)
        {
            throw new InvalidDataException("报告工作簿行数与设备日检行数不一致。");
        }

        foreach (var row in rows)
        {
            if (row.Elements(ns + "c").Count() != 4)
            {
                throw new InvalidDataException("报告工作簿每行必须恰好包含四列。");
            }
        }

        var header = rows[0]
            .Elements(ns + "c")
            .Select(cell => cell.Descendants(ns + "t").FirstOrDefault()?.Value ?? "")
            .ToArray();
        if (!header.SequenceEqual(["设备", "日期", "结论", "异常摘要"], StringComparer.Ordinal))
        {
            throw new InvalidDataException("报告工作簿表头不符合设备日检契约。");
        }

        var pane = worksheet.Descendants(ns + "pane").SingleOrDefault();
        if (pane is null
            || !string.Equals((string?)pane.Attribute("topLeftCell"), "B2", StringComparison.Ordinal)
            || !string.Equals((string?)pane.Attribute("state"), "frozen", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿必须冻结 B2。");
        }

        var autoFilter = worksheet.Descendants(ns + "autoFilter").SingleOrDefault();
        if (autoFilter is null
            || !string.Equals((string?)autoFilter.Attribute("ref"), $"A1:D{expectedDataRows + 1}", StringComparison.Ordinal))
        {
            throw new InvalidDataException("报告工作簿必须覆盖设备日检数据区自动筛选。");
        }

        if (worksheet.Descendants(ns + "mergeCells").Any())
        {
            throw new InvalidDataException("报告工作簿不得包含合并单元格。");
        }

        var widths = worksheet
            .Descendants(ns + "col")
            .Select(static column => (string?)column.Attribute("width"))
            .ToArray();
        if (!widths.SequenceEqual(["28", "12", "10", "70"], StringComparer.Ordinal))
        {
            throw new InvalidDataException("报告工作簿列宽不符合设备日检契约。");
        }
    }

    private static XDocument LoadArchiveXml(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName)
            ?? throw new InvalidDataException($"报告工作簿缺少条目: {entryName}");
        using var stream = entry.Open();
        return XDocument.Load(stream);
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException)
        {
        }
    }

    private static string GetUniqueReportPath(string outputRoot)
    {
        var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(outputRoot, $"电气异常报告_{timestamp}.xlsx");
        if (!File.Exists(path))
        {
            return path;
        }

        for (var index = 1; index < 100; index++)
        {
            var candidate = Path.Combine(outputRoot, $"电气异常报告_{timestamp}_{index}.xlsx");
            if (!File.Exists(candidate))
            {
                return candidate;
            }
        }

        return Path.Combine(outputRoot, $"电气异常报告_{timestamp}_{Guid.NewGuid():N}.xlsx");
    }

    private static void AddZipEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string EscapeXml(string value) =>
        SecurityElement.Escape(RemoveInvalidXmlCharacters(value)) ?? "";

    // XML 1.0 cannot represent most C0 control characters at all - not even as
    // numeric character references - so escaping them is not an option: a stray
    // 0x01 in a SCADA export produced a workbook Excel refused to open, while
    // the app reported success.  They are dropped instead.  Tab, LF and CR are
    // legal in XML and meaningful inside a cell, so they are preserved.
    private static string RemoveInvalidXmlCharacters(string value)
    {
        var hasInvalid = false;
        foreach (var current in value)
        {
            if (!System.Xml.XmlConvert.IsXmlChar(current))
            {
                hasInvalid = true;
                break;
            }
        }

        if (!hasInvalid)
        {
            return value;
        }

        var builder = new StringBuilder(value.Length);
        for (var index = 0; index < value.Length; index++)
        {
            var current = value[index];
            if (index + 1 < value.Length
                && char.IsHighSurrogate(current)
                && char.IsLowSurrogate(value[index + 1])
                && System.Xml.XmlConvert.IsXmlSurrogatePair(value[index + 1], current))
            {
                // A well-formed astral character (emoji, rare CJK) is kept whole;
                // an unpaired surrogate half is not representable and is dropped.
                builder.Append(current).Append(value[index + 1]);
                index++;
                continue;
            }

            if (System.Xml.XmlConvert.IsXmlChar(current))
            {
                builder.Append(current);
            }
        }

        return builder.ToString();
    }

    private static string EscapeExcelFormulaText(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        var stripped = value.TrimStart(' ');
        return value[0] is '\t' or '\r' or '\n'
               || stripped.StartsWith("=", StringComparison.Ordinal)
               || stripped.StartsWith("+", StringComparison.Ordinal)
               || stripped.StartsWith("-", StringComparison.Ordinal)
               || stripped.StartsWith("@", StringComparison.Ordinal)
            ? $"'{value}"
            : value;
    }
}
