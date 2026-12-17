using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml.Linq;

namespace EDetection.NativeCore.Services;

internal static class ExcelReportWriter
{
    // Keep the current table for column sizing, then stream its XML into the archive.
    internal static string Write(string outputRoot, string? reportFileNameTemplate, TimeSpan elapsed,
        ReportDocument document, CancellationToken cancellationToken)
    {
        ReportTable[] sheets = [document.Overview, document.Details, document.Devices,
            document.Statistics, document.Sensors, document.Configuration];
        var includeFeeders = document.Feeders != null;
        if (document.Feeders is { } feeders) sheets = [.. sheets, feeders];
        cancellationToken.ThrowIfCancellationRequested();
        Directory.CreateDirectory(outputRoot);
        if (!ReportFileNamePolicy.TryResolveTemplate(
                reportFileNameTemplate,
                DateTime.Now,
                elapsed,
                out var reportBaseName,
                out var templateError))
        {
            throw new ArgumentException(templateError ?? "报告文件名模板无效。");
        }

        if (!ReportFileNamePolicy.TryBuildUniquePath(
                outputRoot,
                reportBaseName,
                out var reportPath,
                out var pathError))
        {
            throw new ArgumentException(pathError ?? "报告文件路径过长。");
        }

        var temporaryPath = BuildTemporaryReportPath(outputRoot);
        var created = false;
        try
        {
            var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            created = true;
            using (stream)
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                AddZipEntry(
                    archive,
                    "[Content_Types].xml",
                    $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet3.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet4.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet5.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet6.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>{(includeFeeders ? "<Override PartName=\"/xl/worksheets/sheet7.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" : "")}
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
                AddZipEntry(archive, "xl/workbook.xml", BuildWorkbookXml(includeFeeders));
                AddZipEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRelationshipsXml(includeFeeders));
                AddZipEntry(archive, "xl/styles.xml", BuildStylesXml());

                cancellationToken.ThrowIfCancellationRequested();
                for (var index = 0; index < sheets.Length; index++)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var table = sheets[index];
                    var rows = table.Rows();
                    var entry = archive.CreateEntry($"xl/worksheets/sheet{index + 1}.xml");
                    using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false), 16 * 1024);
                    WriteWorksheetXml(writer, rows, cancellationToken,
                        table.Role is null ? null : (row, column, _) => table.Role(row - 2, column - 1) switch
                        {
                            ReportCellRole.High => 2,
                            ReportCellRole.Medium => 3,
                            ReportCellRole.Low => 4,
                            ReportCellRole.Affected => 5,
                            _ => 0,
                        }, autoFilter: index is >= 1 and <= 4);
                }
                cancellationToken.ThrowIfCancellationRequested();
            }

            ValidateWorkbookArchive(temporaryPath, cancellationToken, includeFeeders);
            cancellationToken.ThrowIfCancellationRequested();
            reportPath = PublishReportFile(
                temporaryPath,
                outputRoot,
                reportBaseName,
                reportPath);
            return reportPath;
        }
        catch
        {
            if (created)
            {
                TryDeleteFile(temporaryPath);
            }
            throw;
        }
    }

    private static string BuildTemporaryReportPath(string outputRoot)
    {
        // Even a one-character report name has six characters available including ".xlsx".
        var budget = ReportFileNamePolicy.MaxFullPathLength - Path.TrimEndingDirectorySeparator(outputRoot).Length - 1;
        if (budget >= 6)
        {
            var suffix = budget >= 16 ? ".tmp" : "";
            var token = Guid.NewGuid().ToString("N")[..Math.Min(32, budget - suffix.Length - 1)];
            return Path.Combine(outputRoot, "." + token + suffix);
        }
        throw new ArgumentException("报告临时文件路径过长。");
    }

    internal static string PublishReportFile(
        string temporaryPath,
        string outputRoot,
        string baseName,
        string initialPath)
    {
        var reportPath = initialPath;
        for (var attempt = 0; attempt < 100; attempt++)
        {
            try
            {
                File.Move(temporaryPath, reportPath);
                return reportPath;
            }
            catch (IOException) when (File.Exists(reportPath) || Directory.Exists(reportPath))
            {
                // Another process or app instance published the same name
                // between BuildUniquePath and Move.  Pick the next free name
                // and retry instead of failing a completed analysis.
                if (!ReportFileNamePolicy.TryBuildUniquePath(
                        outputRoot,
                        baseName,
                        out reportPath,
                        out var error))
                {
                    throw new IOException(error ?? "报告文件路径过长。");
                }
            }
        }

        throw new IOException("报告文件重名冲突过多，无法写入。");
    }

    private static void ValidateWorkbookArchive(string path, CancellationToken cancellationToken, bool includeFeeders)
    {
        string[] requiredEntries =
        [
            "[Content_Types].xml",
            "_rels/.rels",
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
        using var archive = ZipFile.OpenRead(path);
        if (includeFeeders) requiredEntries = [.. requiredEntries, "xl/worksheets/sheet7.xml"];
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
                using var reader = System.Xml.XmlReader.Create(stream);
                while (reader.Read()) cancellationToken.ThrowIfCancellationRequested();
            }
            catch (System.Xml.XmlException ex)
            {
                throw new InvalidDataException($"报告工作簿条目不是合法 XML: {entryName} ({ex.Message})", ex);
            }
        }

        // The archive gate also pins the published sheet contract: the six
        // business sheets must exist in the documented order, so a refactor
        // cannot silently ship a one-sheet workbook under the report name.
        XNamespace spreadsheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        using var workbookStream = archive.GetEntry("xl/workbook.xml")?.Open()
            ?? throw new InvalidDataException("报告工作簿缺少条目: xl/workbook.xml");
        var sheetNames = XDocument
            .Load(workbookStream)
            .Descendants(spreadsheet + "sheet")
            .Select(static sheet => (string?)sheet.Attribute("name"))
            .ToArray();
        string[] expectedSheetNames =
        [
            "检测概览",
            "异常明细",
            "设备汇总",
            "异常分类统计",
            "传感器状态",
            "检测配置",
        ];
        if (includeFeeders) expectedSheetNames = [.. expectedSheetNames, "高压回路趋势"];
        if (!sheetNames.SequenceEqual(expectedSheetNames, StringComparer.Ordinal))
        {
            throw new InvalidDataException("报告工作簿工作表名称或顺序不符合报告契约。");
        }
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

    private static void AddZipEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string BuildWorkbookXml(bool includeFeeders) =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets>
            <sheet name="检测概览" sheetId="1" r:id="rId1"/>
            <sheet name="异常明细" sheetId="2" r:id="rId2"/>
            <sheet name="设备汇总" sheetId="3" r:id="rId3"/>
            <sheet name="异常分类统计" sheetId="4" r:id="rId4"/>
            <sheet name="传感器状态" sheetId="5" r:id="rId5"/>
            <sheet name="检测配置" sheetId="6" r:id="rId6"/>{(includeFeeders ? "<sheet name=\"高压回路趋势\" sheetId=\"7\" r:id=\"rId8\"/>" : "")}
          </sheets>
        </workbook>
        """;

    private static string BuildWorkbookRelationshipsXml(bool includeFeeders) =>
        $"""
        <?xml version="1.0" encoding="UTF-8"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
          <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet3.xml"/>
          <Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet4.xml"/>
          <Relationship Id="rId5" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet5.xml"/>
          <Relationship Id="rId6" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet6.xml"/>{(includeFeeders ? "<Relationship Id=\"rId8\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet7.xml\"/>" : "")}
          <Relationship Id="rId7" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
        </Relationships>
        """;

    private static string BuildStylesXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <fonts count="2">
            <font><sz val="11"/><name val="Calibri"/></font>
            <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/></font>
          </fonts>
          <fills count="7">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF1F4E78"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFF4CCCC"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFCE5CD"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFD9EAD3"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFFF2CC"/><bgColor indexed="64"/></patternFill></fill>
          </fills>
          <borders count="2">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border><left style="thin"><color rgb="FFD9E2F3"/></left><right style="thin"><color rgb="FFD9E2F3"/></right><top style="thin"><color rgb="FFD9E2F3"/></top><bottom style="thin"><color rgb="FFD9E2F3"/></bottom><diagonal/></border>
          </borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="6">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="4" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="5" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="6" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
          </cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    internal static string BuildWorksheetXml(
        IEnumerable<IReadOnlyList<object?>> rows,
        CancellationToken cancellationToken,
        Func<int, int, object?, int?>? styleSelector = null,
        bool autoFilter = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var output = new StringWriter(CultureInfo.InvariantCulture);
        WriteWorksheetXml(output, rows.ToList(), cancellationToken, styleSelector, autoFilter);
        return output.ToString();
    }

    private static void WriteWorksheetXml(
        TextWriter writer,
        IReadOnlyList<IReadOnlyList<object?>> materializedRows,
        CancellationToken cancellationToken,
        Func<int, int, object?, int?>? styleSelector,
        bool autoFilter)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var maxColumns = materializedRows.Count == 0 ? 0 : materializedRows.Max(static row => row.Count);
        var maxRows = materializedRows.Count;
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        builder.AppendLine("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        AppendColumns(builder, materializedRows, maxColumns, cancellationToken);
        builder.AppendLine("<sheetData>");

        var columnNames = Enumerable.Range(1, maxColumns).Select(ColumnName).ToArray();
        var rowIndex = 1;
        Span<char> digits = stackalloc char[10];
        foreach (var row in materializedRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rowIndex.TryFormat(digits, out var length, provider: CultureInfo.InvariantCulture);
            var rowNumber = digits[..length];
            builder.Append("<row r=\"").Append(rowNumber).Append("\">");
            for (var columnIndex = 0; columnIndex < row.Count; columnIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = row[columnIndex];
                var styleIndex = rowIndex == 1
                    ? 1
                    : styleSelector?.Invoke(rowIndex, columnIndex + 1, value) ?? 0;
                AppendCell(builder, value, columnNames[columnIndex], rowNumber, styleIndex);
            }

            builder.AppendLine("</row>");
            if (builder.Length >= 16 * 1024)
            {
                writer.Write(builder);
                builder.Clear();
            }
            rowIndex++;
        }

        builder.AppendLine("</sheetData>");
        // Only contiguous data tables get an auto filter.  The overview and
        // configuration sheets contain spacer rows and section headings, so a
        // whole-sheet filter would expose those as fake columns/rows.
        if (autoFilter && maxColumns > 1 && maxRows > 1)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"<autoFilter ref=\"A1:{ColumnName(maxColumns)}{maxRows}\"/>");
        }

        builder.AppendLine("</worksheet>");
        writer.Write(builder);
    }

    private static void AppendColumns(
        StringBuilder builder,
        IReadOnlyList<IReadOnlyList<object?>> rows,
        int maxColumns,
        CancellationToken cancellationToken)
    {
        if (maxColumns == 0)
        {
            return;
        }

        builder.AppendLine("<cols>");
        var widths = new int[maxColumns];
        Array.Fill(widths, 10);
        foreach (var row in rows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (var i = 0; i < row.Count; i++)
            {
                if (widths[i] == 42 || row[i] == null) continue;
                var length = row[i]?.ToString()?.Length ?? 0;
                widths[i] = Math.Max(widths[i], Math.Min(length + 2, 42));
            }
        }

        for (var columnIndex = 1; columnIndex <= maxColumns; columnIndex++)
        {
            var width = widths[columnIndex - 1];
            builder.AppendLine(CultureInfo.InvariantCulture, $"<col min=\"{columnIndex}\" max=\"{columnIndex}\" width=\"{width}\" customWidth=\"1\"/>");
        }

        builder.AppendLine("</cols>");
    }

    private static readonly string[] StyleAttributes = ["", " s=\"1\"", " s=\"2\"", " s=\"3\"", " s=\"4\"", " s=\"5\""];

    private static void AppendCell(StringBuilder builder, object? value, string columnName, ReadOnlySpan<char> rowNumber, int styleIndex)
    {
        builder.Append("<c r=\"").Append(columnName).Append(rowNumber).Append('"');
        if (styleIndex > 0 && styleIndex < StyleAttributes.Length) builder.Append(StyleAttributes[styleIndex]);
        else if (styleIndex > 0) builder.Append(CultureInfo.InvariantCulture, $" s=\"{styleIndex}\"");
        switch (value)
        {
            case null:
                builder.Append("/>");
                break;
            case int or long or double or float or decimal:
                builder.Append(CultureInfo.InvariantCulture, $"><v>{value}</v></c>");
                break;
            default:
                // Inline text is never evaluated as a formula, even with a leading "=".
                builder.Append(" t=\"inlineStr\"><is><t>").Append(EscapeXml(value.ToString() ?? "")).Append("</t></is></c>");
                break;
        }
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
}
