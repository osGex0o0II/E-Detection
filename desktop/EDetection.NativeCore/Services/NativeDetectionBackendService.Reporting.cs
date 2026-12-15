using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml.Linq;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

public sealed partial class NativeDetectionBackendService : IDetectionBackendService
{
    private static string WriteNativeExcelReport(
        string outputRoot,
        string generatedAt,
        DetectionBackendEvent summary,
        NativeDetectionConfig config,
        IReadOnlyList<ReportDetailPreview> reportDetails,
        IReadOnlyList<NativeSensorStatusRow> sensorRows,
        string? reportFileNameTemplate,
        TimeSpan elapsed,
        CancellationToken cancellationToken)
    {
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
              <Override PartName="/xl/worksheets/sheet2.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet3.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet4.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet5.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/worksheets/sheet6.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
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

                cancellationToken.ThrowIfCancellationRequested();
                AddZipEntry(archive, "xl/worksheets/sheet1.xml", BuildWorksheetXml(BuildOverviewRows(summary, generatedAt), cancellationToken));
                AddZipEntry(archive, "xl/worksheets/sheet2.xml", BuildDetailWorksheetXml(reportDetails, cancellationToken));
                AddZipEntry(archive, "xl/worksheets/sheet3.xml", BuildWorksheetXml(BuildDeviceRows(reportDetails, cancellationToken), cancellationToken, autoFilter: true));
                AddZipEntry(archive, "xl/worksheets/sheet4.xml", BuildWorksheetXml(BuildIssueRows(reportDetails, cancellationToken), cancellationToken, autoFilter: true));
                AddZipEntry(archive, "xl/worksheets/sheet5.xml", BuildWorksheetXml(BuildSensorRows(sensorRows, cancellationToken), cancellationToken, autoFilter: true));
                AddZipEntry(archive, "xl/worksheets/sheet6.xml", BuildWorksheetXml(BuildConfigRows(config, summary, generatedAt), cancellationToken));
                cancellationToken.ThrowIfCancellationRequested();
            }

            ValidateWorkbookArchive(temporaryPath);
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
            TryDeleteFile(temporaryPath);
            throw;
        }
    }

    private static string BuildTemporaryReportPath(string outputRoot)
    {
        // Keep the temporary name independent of the final file name and short
        // enough that a legal 259-char final path still has room to publish.
        foreach (var prefix in new[] { ".ed-tmp-", ".t" })
        {
            var candidate = Path.Combine(outputRoot, $"{prefix}{Guid.NewGuid():N}.tmp");
            if (ReportFileNamePolicy.IsFullPathWithinLimit(candidate))
            {
                return candidate;
            }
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

    private static void ValidateWorkbookArchive(string path)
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
        if (!sheetNames.SequenceEqual(expectedSheetNames, StringComparer.Ordinal))
        {
            throw new InvalidDataException("报告工作簿工作表名称或顺序不符合六表契约。");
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

    private static string BuildWorkbookXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
          <sheets>
            <sheet name="检测概览" sheetId="1" r:id="rId1"/>
            <sheet name="异常明细" sheetId="2" r:id="rId2"/>
            <sheet name="设备汇总" sheetId="3" r:id="rId3"/>
            <sheet name="异常分类统计" sheetId="4" r:id="rId4"/>
            <sheet name="传感器状态" sheetId="5" r:id="rId5"/>
            <sheet name="检测配置" sheetId="6" r:id="rId6"/>
          </sheets>
        </workbook>
        """;

    private static string BuildWorkbookRelationshipsXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet2.xml"/>
          <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet3.xml"/>
          <Relationship Id="rId4" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet4.xml"/>
          <Relationship Id="rId5" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet5.xml"/>
          <Relationship Id="rId6" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet6.xml"/>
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
        var materializedRows = rows.ToList();
        cancellationToken.ThrowIfCancellationRequested();
        var maxColumns = materializedRows.Count == 0 ? 0 : materializedRows.Max(static row => row.Count);
        var maxRows = materializedRows.Count;
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">""");
        builder.AppendLine("""<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>""");
        AppendColumns(builder, materializedRows, maxColumns, cancellationToken);
        builder.AppendLine("<sheetData>");

        var rowIndex = 1;
        foreach (var row in materializedRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            builder.Append(CultureInfo.InvariantCulture, $"<row r=\"{rowIndex}\">");
            for (var columnIndex = 0; columnIndex < row.Count; columnIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var value = row[columnIndex];
                var styleIndex = rowIndex == 1
                    ? 1
                    : styleSelector?.Invoke(rowIndex, columnIndex + 1, value) ?? 0;
                AppendCell(builder, value, ColumnName(columnIndex + 1), rowIndex, styleIndex);
            }

            builder.AppendLine("</row>");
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
        return builder.ToString();
    }

    private static string BuildDetailWorksheetXml(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        var rows = BuildDetailRows(details, cancellationToken);
        return BuildWorksheetXml(
            rows,
            cancellationToken,
            (rowIndex, columnIndex, _) =>
            {
                if (rowIndex < 2 || rowIndex - 2 >= details.Count)
                {
                    return 0;
                }

                var detail = details[rowIndex - 2];
                var reportValueColumnIndex = columnIndex - 11;
                if (reportValueColumnIndex >= 0
                    && reportValueColumnIndex < ReportValueColumns.Length
                    && IsAffectedReportColumn(detail, ReportValueColumns[reportValueColumnIndex]))
                {
                    return 5;
                }

                return SeverityStyleIndex(detail.Severity);
            },
            autoFilter: true);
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
        for (var columnIndex = 1; columnIndex <= maxColumns; columnIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var width = 10;
            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (columnIndex - 1 < row.Count)
                {
                    var value = row[columnIndex - 1]?.ToString() ?? "";
                    width = Math.Max(width, Math.Min(value.Length + 2, 42));
                }
            }

            builder.AppendLine(CultureInfo.InvariantCulture, $"<col min=\"{columnIndex}\" max=\"{columnIndex}\" width=\"{width}\" customWidth=\"1\"/>");
        }

        builder.AppendLine("</cols>");
    }

    private static void AppendCell(StringBuilder builder, object? value, string columnName, int rowIndex, int styleIndex)
    {
        var cellReference = $"{columnName}{rowIndex}";
        var styleAttribute = styleIndex > 0 ? $" s=\"{styleIndex}\"" : "";
        switch (value)
        {
            case null:
                builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{cellReference}\"{styleAttribute}/>");
                break;
            case int or long or double or float or decimal:
                builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{cellReference}\"{styleAttribute}><v>{Convert.ToString(value, CultureInfo.InvariantCulture)}</v></c>");
                break;
            default:
                // Every text cell is inlineStr, so Excel never evaluates "=",
                // "+", "-" or "@" content as a formula.  The visible apostrophe
                // previously added to those strings corrupted the published
                // value; XML escaping is the only transformation needed.
                builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{cellReference}\"{styleAttribute} t=\"inlineStr\"><is><t>{EscapeXml(value.ToString() ?? "")}</t></is></c>");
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

    private static int SeverityStyleIndex(string? severity) =>
        severity switch
        {
            "高" => 2,
            "中" => 3,
            "低" => 4,
            _ => 0,
        };

    private static bool IsAffectedReportColumn(ReportDetailPreview detail, string column)
    {
        var issueText = $"{detail.IssueType} {detail.IssueDetail} {string.Join(" ", detail.SourceIssueTypes)}";
        if (!detail.ReportValues.ContainsKey(column))
        {
            return false;
        }

        if ((issueText.Contains("电压", StringComparison.Ordinal)
             || issueText.Contains("PT", StringComparison.Ordinal))
            && column is "Uab" or "Ubc" or "Uca")
        {
            return true;
        }

        if (issueText.Contains("电流", StringComparison.Ordinal)
            && column is "Ia" or "Ib" or "Ic")
        {
            return true;
        }

        if ((issueText.Contains("CT", StringComparison.Ordinal)
             || issueText.Contains("有功", StringComparison.Ordinal))
            && column is "Ia" or "Ib" or "Ic" or "有功功率")
        {
            return true;
        }

        if (issueText.Contains("功率因数", StringComparison.Ordinal)
            && column == "功率因数")
        {
            return true;
        }

        if ((issueText.Contains("温度", StringComparison.Ordinal)
             || issueText.Contains("传感器", StringComparison.Ordinal))
            && column is "A相温度" or "B相温度" or "C相温度")
        {
            return true;
        }

        if (issueText.Contains("冻结", StringComparison.Ordinal))
        {
            return true;
        }

        if (issueText.Contains("恒定", StringComparison.Ordinal))
        {
            // The detector records the exact columns that were flat.  Fall back
            // to the default line-voltage scope for historical previews that
            // predate that field.
            return detail.ConstantColumns.Count > 0
                ? detail.ConstantColumns.Contains(column, StringComparer.Ordinal)
                : column is "Uab" or "Ubc" or "Uca";
        }

        return false;
    }

    internal static IReadOnlyList<IReadOnlyList<object?>> BuildOverviewRows(
        DetectionBackendEvent summary,
        string generatedAt)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "指标", "值" },
            new object?[] { "输入目录", LocationDisplayFormatter.FormatRoot(summary.InputDirectory) },
            new object?[] { "输出目录", LocationDisplayFormatter.FormatRoot(summary.OutputDirectory) },
            new object?[] { "文件总数", summary.TotalFiles },
            new object?[] { "已处理文件", summary.ProcessedFiles },
            new object?[] { "正常文件", summary.NormalFiles },
            new object?[] { "异常文件", summary.AnomalyFiles },
            new object?[] { "异常记录", summary.AnomalyRecords },
            new object?[] { "跳过文件", summary.SkippedFiles },
            new object?[] { "生成时间", generatedAt },
            Array.Empty<object?>(),
            new object?[] { "高风险设备 Top 10", "异常记录数" },
        };

        foreach (var device in summary.HighRiskDevices ?? [])
        {
            rows.Add(new object?[] { FormatHighRiskDevice(device), device.AnomalyRecords });
        }

        return rows;
    }

    private static string FormatHighRiskDevice(ReportDeviceSummary device)
    {
        var location = NormalizeReportLocation(device.BusinessLocation);
        if (string.IsNullOrWhiteSpace(device.BusinessLocation))
        {
            location = NormalizeReportLocation(device.Building);
        }

        var display = LocationDisplayFormatter.FormatDevice(device.Transformer);
        var text = location.Length == 0 ? display : $"{location} / {display}";
        var path = NormalizeReportLocation(device.DevicePath);
        if (location.Length > 0
            && path.Length > 0
            && !string.Equals(path, location, StringComparison.Ordinal)
            && !string.Equals(path, display, StringComparison.Ordinal))
        {
            text = $"{text} ({path})";
        }

        return text;
    }

    private static string NormalizeReportLocation(string? value)
    {
        var text = (value ?? "").Trim();
        return string.Equals(text, RootLocation, StringComparison.Ordinal) ? "" : text;
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildDetailRows(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "建筑", "相对路径", "变压器", "来源文件", "日期", "时间", "严重等级", "异常类型", "异常详情", "异常值" }
                .Concat(ReportValueColumns.Cast<object?>())
                .Concat(new object?[] { "建议处置" })
                .ToArray(),
        };
        foreach (var detail in details)
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(new object?[]
                {
                    DetailBusinessLocation(detail),
                    DetailDevicePath(detail),
                    detail.Transformer,
                    detail.SourceFile,
                    detail.Date,
                    TimeDisplayFormatter.Format(detail.Time),
                    detail.Severity,
                    detail.IssueType,
                    detail.IssueDetail,
                    detail.IssueValue,
                }
                .Concat(ReportValueColumns.Select(column =>
                    detail.ReportValues.TryGetValue(column, out var value) ? value : (object?)null))
                .Concat(new object?[] { detail.RecommendedAction })
                .ToArray());
        }

        return rows;
    }

    internal static IReadOnlyList<IReadOnlyList<object?>> BuildDeviceRows(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "建筑", "设备路径", "变压器", "异常记录数", "主要异常类型", "首次异常时间", "末次异常时间", "最高严重等级", "建议优先级" },
        };
        foreach (var group in BuildDeviceGroups(details, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var device = group.Summary;
            rows.Add(new object?[]
            {
                device.Building,
                device.DevicePath,
                device.Transformer,
                device.AnomalyRecords,
                device.MainIssueTypes,
                FirstDetailTime(group.Details),
                LastDetailTime(group.Details),
                device.HighestSeverity,
                device.Priority,
            });
        }

        return rows;
    }

    internal static IReadOnlyList<IReadOnlyList<object?>> BuildIssueRows(
        IReadOnlyList<ReportDetailPreview> details,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "统计维度", "名称", "数量" },
        };
        foreach (var issue in BuildIssueTypeStatistics(details))
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(new object?[] { "异常类型", issue.Name, issue.Count });
        }

        foreach (var group in details
                     .GroupBy(DetailBusinessLocation)
                     .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(new object?[] { "建筑", group.Key, group.Count() });
        }

        foreach (var group in details
                     .GroupBy(static detail => string.IsNullOrWhiteSpace(detail.Transformer) ? "未知" : detail.Transformer)
                     .OrderBy(static group => group.Key, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            rows.Add(new object?[] { "变压器", group.Key, group.Count() });
        }

        return rows;
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildSensorRows(
        IReadOnlyList<NativeSensorStatusRow> sensorRows,
        CancellationToken cancellationToken)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "来源文件", "建筑", "相对路径", "变压器", "是否离线", "传感器故障", "传感器未配置", "状态", "原因" },
        };
        foreach (var row in sensorRows)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var building = LocationDisplayFormatter.FormatBusinessLocation(
                row.SourceFile,
                row.RelativePath,
                row.Building,
                row.Transformer);
            rows.Add(new object?[]
            {
                row.SourceFile,
                string.IsNullOrWhiteSpace(building) ? "根目录" : building,
                row.RelativePath,
                row.Transformer,
                row.IsOffline ? "是" : "否",
                string.Join("；", row.SensorFaults),
                string.Join("；", row.SensorMissing),
                row.Status,
                row.Reason,
            });
        }

        return rows;
    }

    private static IReadOnlyList<IReadOnlyList<object?>> BuildConfigRows(
        NativeDetectionConfig config,
        DetectionBackendEvent summary,
        string generatedAt)
    {
        var rows = new List<IReadOnlyList<object?>>
        {
            new object?[] { "配置项", "值" },
            new object?[] { "backend_mode", "native" },
            new object?[] { "report_backend", nameof(NativeDetectionBackendService) },
            new object?[] { "V_MIN_THRESHOLD", config.VoltageMinThreshold },
            new object?[] { "V_MAX_THRESHOLD", config.VoltageMaxThreshold },
            new object?[] { "V_IMBALANCE_THRESHOLD", config.VoltageImbalanceThreshold },
            new object?[] { "I_MAX_THRESHOLD", config.CurrentMaxThreshold },
            new object?[] { "I_UNBALANCE_MAX_THRESHOLD", config.CurrentUnbalanceMaxThreshold },
            new object?[] { "I_MIN_ACTIVE_THRESHOLD", config.CurrentActiveMinThreshold },
            new object?[] { "P_ACTIVE_MIN_THRESHOLD", config.ActivePowerMinThreshold },
            new object?[] { "PF_MIN_THRESHOLD", config.PowerFactorMinThreshold },
            new object?[] { "T_MIN_THRESHOLD", config.TemperatureMinThreshold },
            new object?[] { "T_MAX_THRESHOLD", config.TemperatureMaxThreshold },
            new object?[] { "current_overload", config.CurrentOverloadEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "current_unbalance", config.CurrentUnbalanceEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "power_factor", config.PowerFactorEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "detail_output", config.DetailOutputEnabled.ToString(CultureInfo.InvariantCulture) },
            new object?[] { "FREEZE_COUNT_THRESHOLD", config.FreezeCountThreshold },
            new object?[] { "FREEZE_STD_THRESHOLD", config.FreezeStdThreshold },
            new object?[] { "FREEZE_CONSTANT_SCOPE", config.FreezeConstantScope },
            Array.Empty<object?>(),
            new object?[] { "运行信息", "值" },
            new object?[] { "input_dir", LocationDisplayFormatter.FormatRoot(summary.InputDirectory) },
            new object?[] { "output_dir", LocationDisplayFormatter.FormatRoot(summary.OutputDirectory) },
            new object?[] { "total_files", summary.TotalFiles },
            new object?[] { "processed_files", summary.ProcessedFiles },
            new object?[] { "normal_files", summary.NormalFiles },
            new object?[] { "anomaly_files", summary.AnomalyFiles },
            new object?[] { "anomaly_records", summary.AnomalyRecords },
            new object?[] { "skipped_files", summary.SkippedFiles },
            new object?[] { "generated_at", generatedAt },
        };
        return rows;
    }

}
