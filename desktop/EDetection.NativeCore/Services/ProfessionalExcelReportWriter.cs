using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;
using EDetection.NativeCore.Models;

namespace EDetection.NativeCore.Services;

/// <summary>
/// Direct OpenXML writer for the professional report.  It writes no formulas,
/// images, macros or external links, keeps every table rectangular, hides the
/// gridlines and configures print titles and fit-to-width page setup.
/// </summary>
public static class ProfessionalExcelReportWriter
{
    private const int BodyStyle = 0;
    private const int HeaderStyle = 1;
    private const int DateStyle = 2;
    private const int CenterStyle = 3;
    private const int BodyWrapStyle = 4;
    private const int TitleStyle = 5;
    private const int SectionStyle = 6;
    private const int LabelStyle = 7;
    private const int NoteStyle = 8;
    private const int AnomalyValueStyle = 9;
    private const int NormalStatusStyle = 10;
    private const int HighStatusStyle = 11;
    private const int MediumStatusStyle = 12;
    private const int LowStatusStyle = 13;
    private const int IntegerStyle = 14;
    private const int DecimalStyle = 15;
    private const int ZebraBodyStyle = 16;
    private const int ZebraCenterStyle = 17;
    private const int ZebraDateStyle = 18;
    private const int EndStyle = 19;
    private const int SubtitleStyle = 20;
    private const int SummaryValueStyle = 21;
    private const int ZebraIntegerStyle = 22;
    private const int ZebraDecimalStyle = 23;
    private const int IncompleteStatusStyle = 24;
    private const int ZebraLabelStyle = 25;
    private const int ZebraAnomalyValueStyle = 26;

    private static readonly string[] ColumnNames =
    [
        "A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M",
        "N", "O", "P", "Q", "R", "S", "T", "U", "V", "W", "X", "Y", "Z",
    ];

    public static void Write(
        string reportPath,
        ProfessionalReport report,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reportPath);
        ArgumentNullException.ThrowIfNull(report);

        var directory = Path.GetDirectoryName(reportPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var temporaryPath = Path.Combine(
            string.IsNullOrWhiteSpace(directory) ? "." : directory,
            $".{Path.GetFileName(reportPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            using (var archive = ZipFile.Open(temporaryPath, ZipArchiveMode.Create))
            {
                WritePackage(archive, report, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();
            ProfessionalReportArchiveValidator.Validate(temporaryPath, report);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporaryPath, reportPath);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    private static void WritePackage(
        ZipArchive archive,
        ProfessionalReport report,
        CancellationToken cancellationToken)
    {
        AddEntry(archive, "[Content_Types].xml", BuildContentTypesXml());
        AddEntry(archive, "_rels/.rels", BuildRootRelationshipsXml());
        AddEntry(archive, "docProps/core.xml", BuildCorePropertiesXml(report));
        AddEntry(archive, "docProps/app.xml", BuildAppPropertiesXml(report));
        AddEntry(archive, "xl/workbook.xml", BuildWorkbookXml());
        AddEntry(archive, "xl/_rels/workbook.xml.rels", BuildWorkbookRelationshipsXml());
        AddEntry(archive, "xl/styles.xml", BuildStylesXml());
        AddEntry(archive, "xl/worksheets/sheet1.xml", BuildSummarySheet(report));
        cancellationToken.ThrowIfCancellationRequested();
        AddEntry(archive, "xl/worksheets/sheet2.xml", BuildDailySheet(report));
        cancellationToken.ThrowIfCancellationRequested();
        AddEntry(archive, "xl/worksheets/sheet3.xml", BuildDetailSheet(report));
        cancellationToken.ThrowIfCancellationRequested();
        AddEntry(archive, "xl/worksheets/sheet4.xml", BuildDeviceSheet(report));
        cancellationToken.ThrowIfCancellationRequested();
        AddEntry(archive, "xl/worksheets/sheet5.xml", BuildRunSheet(report));
        cancellationToken.ThrowIfCancellationRequested();
        AddEntry(archive, "xl/worksheets/sheet6.xml", BuildNotesSheet(report));
        cancellationToken.ThrowIfCancellationRequested();
    }

    private static string BuildContentTypesXml()
    {
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">""");
        builder.AppendLine("""  <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>""");
        builder.AppendLine("""  <Default Extension="xml" ContentType="application/xml"/>""");
        builder.AppendLine("""  <Override PartName="/docProps/core.xml" ContentType="application/vnd.openxmlformats-package.core-properties+xml"/>""");
        builder.AppendLine("""  <Override PartName="/docProps/app.xml" ContentType="application/vnd.openxmlformats-officedocument.extended-properties+xml"/>""");
        builder.AppendLine("""  <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>""");
        for (var index = 1; index <= ProfessionalReportContract.SheetNames.Length; index++)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"""  <Override PartName="/xl/worksheets/sheet{index}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>""");
        }

        builder.AppendLine("""  <Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>""");
        builder.AppendLine("</Types>");
        return builder.ToString();
    }

    private static string BuildRootRelationshipsXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
          <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
          <Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/core-properties" Target="docProps/core.xml"/>
          <Relationship Id="rId3" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/extended-properties" Target="docProps/app.xml"/>
        </Relationships>
        """;

    private static string BuildWorkbookXml()
    {
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        builder.AppendLine("""  <bookViews><workbookView xWindow="0" yWindow="0" windowWidth="24000" windowHeight="12000" activeTab="0"/></bookViews>""");
        builder.AppendLine("  <sheets>");
        for (var index = 0; index < ProfessionalReportContract.SheetNames.Length; index++)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"""    <sheet name="{EscapeXml(ProfessionalReportContract.SheetNames[index])}" sheetId="{index + 1}" r:id="rId{index + 1}"/>""");
        }

        builder.AppendLine("  </sheets>");
        builder.AppendLine("  <definedNames>");
        for (var index = 1; index <= ProfessionalReportContract.PrintedTitleSheetCount; index++)
        {
            var sheetName = ProfessionalReportContract.SheetNames[index];
            builder.AppendLine(CultureInfo.InvariantCulture, $"""    <definedName name="_xlnm.Print_Titles" localSheetId="{index}">&apos;{EscapeXml(sheetName)}&apos;!$1:$1</definedName>""");
        }

        builder.AppendLine("  </definedNames>");
        builder.AppendLine("</workbook>");
        return builder.ToString();
    }

    private static string BuildWorkbookRelationshipsXml()
    {
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">""");
        for (var index = 1; index <= ProfessionalReportContract.SheetNames.Length; index++)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"""  <Relationship Id="rId{index}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{index}.xml"/>""");
        }

        builder.AppendLine(CultureInfo.InvariantCulture, $"""  <Relationship Id="rId{ProfessionalReportContract.SheetNames.Length + 1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>""");
        builder.AppendLine("</Relationships>");
        return builder.ToString();
    }

    private static string BuildStylesXml() =>
        """
        <?xml version="1.0" encoding="UTF-8"?>
        <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
          <numFmts count="1">
            <numFmt numFmtId="164" formatCode="yyyy-mm-dd"/>
          </numFmts>
          <fonts count="11">
            <font><sz val="11"/><color rgb="FF1A1A1A"/><name val="Microsoft YaHei"/></font>
            <font><b/><sz val="11"/><color rgb="FFFFFFFF"/><name val="Microsoft YaHei"/></font>
            <font><b/><sz val="20"/><color rgb="FF1A1A1A"/><name val="Microsoft YaHei"/></font>
            <font><b/><sz val="12"/><color rgb="FF1A1A1A"/><name val="Microsoft YaHei"/></font>
            <font><sz val="9"/><color rgb="FF595959"/><name val="Microsoft YaHei"/></font>
            <font><b/><sz val="11"/><color rgb="FF1A1A1A"/><name val="Microsoft YaHei"/></font>
            <font><sz val="11"/><color rgb="FF375623"/><name val="Microsoft YaHei"/></font>
            <font><b/><sz val="11"/><color rgb="FFA4262C"/><name val="Microsoft YaHei"/></font>
            <font><b/><sz val="11"/><color rgb="FF6B4E00"/><name val="Microsoft YaHei"/></font>
            <font><b/><sz val="11"/><color rgb="FF1F3864"/><name val="Microsoft YaHei"/></font>
            <font><sz val="11"/><color rgb="FF595959"/><name val="Microsoft YaHei"/></font>
          </fonts>
          <fills count="10">
            <fill><patternFill patternType="none"/></fill>
            <fill><patternFill patternType="gray125"/></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FF262626"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFF7F7F7"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFFF1CC"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFE2EFDA"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFDE7E9"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFFFF4CE"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFE8EEF7"/><bgColor indexed="64"/></patternFill></fill>
            <fill><patternFill patternType="solid"><fgColor rgb="FFF2F2F2"/><bgColor indexed="64"/></patternFill></fill>
          </fills>
          <borders count="3">
            <border><left/><right/><top/><bottom/><diagonal/></border>
            <border><left style="thin"><color rgb="FFD0D0D0"/></left><right style="thin"><color rgb="FFD0D0D0"/></right><top style="thin"><color rgb="FFD0D0D0"/></top><bottom style="thin"><color rgb="FFD0D0D0"/></bottom><diagonal/></border>
            <border><left/><right/><top/><bottom style="thin"><color rgb="FFBFBFBF"/></bottom><diagonal/></border>
          </borders>
          <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
          <cellXfs count="27">
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment vertical="center"/></xf>
            <xf numFmtId="0" fontId="3" fillId="0" borderId="2" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment vertical="center"/></xf>
            <xf numFmtId="0" fontId="5" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="4" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="4" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="6" fillId="5" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="7" fillId="6" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="8" fillId="7" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="9" fillId="8" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="1" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="2" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="0" fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="3" borderId="1" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="164" fontId="0" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="0" fontId="5" fillId="0" borderId="2" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="4" fillId="0" borderId="0" xfId="0" applyFont="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="top" wrapText="1"/></xf>
            <xf numFmtId="1" fontId="0" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="2" fontId="0" fillId="3" borderId="1" xfId="0" applyNumberFormat="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
            <xf numFmtId="0" fontId="10" fillId="9" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="5" fillId="3" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
            <xf numFmtId="0" fontId="0" fillId="4" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center" wrapText="1"/></xf>
          </cellXfs>
          <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        </styleSheet>
        """;

    private static string BuildCorePropertiesXml(ProfessionalReport report)
    {
        var created = report.GeneratedAt.ToUniversalTime()
            .ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<cp:coreProperties xmlns:cp="http://schemas.openxmlformats.org/package/2006/metadata/core-properties" xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:dcterms="http://purl.org/dc/terms/" xmlns:dcmitype="http://purl.org/dc/dcmitype/" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance">""");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  <dc:title>{EscapeXml($"电气异常检测报告 {report.ReportNumber}")}</dc:title>");
        builder.AppendLine("""  <dc:subject>设备日检与异常明细</dc:subject>""");
        builder.AppendLine("""  <dc:creator>E-Detection</dc:creator>""");
        builder.AppendLine("""  <cp:keywords>E-Detection;电气异常;检测报告</cp:keywords>""");
        builder.AppendLine("""  <dc:description>由 E-Detection 原生检测后端自动生成的专业 Excel 检测报告。</dc:description>""");
        builder.AppendLine("""  <cp:lastModifiedBy>E-Detection</cp:lastModifiedBy>""");
        builder.AppendLine("""  <cp:revision>1</cp:revision>""");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  <dcterms:created xsi:type=\"dcterms:W3CDTF\">{created}</dcterms:created>");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  <dcterms:modified xsi:type=\"dcterms:W3CDTF\">{created}</dcterms:modified>");
        builder.AppendLine("</cp:coreProperties>");
        return builder.ToString();
    }

    private static string BuildAppPropertiesXml(ProfessionalReport report)
    {
        var version = typeof(ProfessionalExcelReportWriter).Assembly
            .GetName()
            .Version?
            .ToString(3) ?? "2.0.4";
        var builder = new StringBuilder();
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<Properties xmlns="http://schemas.openxmlformats.org/officeDocument/2006/extended-properties" xmlns:vt="http://schemas.openxmlformats.org/officeDocument/2006/docPropsVTypes">""");
        builder.AppendLine("""  <Application>E-Detection</Application>""");
        builder.AppendLine("""  <DocSecurity>0</DocSecurity>""");
        builder.AppendLine("""  <ScaleCrop>false</ScaleCrop>""");
        builder.AppendLine("""  <HeadingPairs><vt:vector size="2" baseType="variant"><vt:variant><vt:lpstr>工作表</vt:lpstr></vt:variant><vt:variant><vt:i4>6</vt:i4></vt:variant></vt:vector></HeadingPairs>""");
        builder.AppendLine("""  <TitlesOfParts><vt:vector size="6" baseType="lpstr">""");
        foreach (var name in ProfessionalReportContract.SheetNames)
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"    <vt:lpstr>{EscapeXml(name)}</vt:lpstr>");
        }

        builder.AppendLine("  </vt:vector></TitlesOfParts>");
        builder.AppendLine("""  <Company>E-Detection</Company>""");
        builder.AppendLine("""  <LinksUpToDate>false</LinksUpToDate>""");
        builder.AppendLine("""  <SharedDoc>false</SharedDoc>""");
        builder.AppendLine("""  <HyperlinksChanged>false</HyperlinksChanged>""");
        builder.AppendLine(CultureInfo.InvariantCulture, $"  <AppVersion>{EscapeXml(version)}</AppVersion>");
        builder.AppendLine("</Properties>");
        return builder.ToString();
    }

    private static string BuildSummarySheet(ProfessionalReport report)
    {
        var lastRow = Math.Max(1, report.SummaryEntries.Count);
        var builder = new StringBuilder();
        AppendWorksheetStart(
            builder,
            $"A1:B{lastRow}",
            freezeTopLeftCell: null,
            xSplit: 0,
            selected: true,
            widths: [24, 110]);
        for (var index = 0; index < report.SummaryEntries.Count; index++)
        {
            var entry = report.SummaryEntries[index];
            var row = index + 1;
            var height = entry.Kind switch
            {
                ReportSummaryRowKind.Title => 34,
                ReportSummaryRowKind.Section => 24,
                ReportSummaryRowKind.Note => EstimateHeight(entry.Value, 110, 42, 210),
                ReportSummaryRowKind.End => 26,
                _ => EstimateHeight(
                    string.IsNullOrWhiteSpace(entry.Value) ? entry.Label : entry.Value,
                    110,
                    20,
                    180),
            };
            AppendRowStart(builder, row, height);
            switch (entry.Kind)
            {
                case ReportSummaryRowKind.Title:
                    AppendTextCell(builder, entry.Label, "A", row, TitleStyle);
                    AppendTextCell(builder, entry.Value, "B", row, SubtitleStyle);
                    break;
                case ReportSummaryRowKind.Section:
                    AppendTextCell(builder, entry.Label, "A", row, SectionStyle);
                    AppendBlankCell(builder, "B", row, SectionStyle);
                    break;
                case ReportSummaryRowKind.Note:
                    AppendTextCell(builder, entry.Label, "A", row, LabelStyle);
                    AppendTextCell(builder, entry.Value, "B", row, NoteStyle);
                    break;
                case ReportSummaryRowKind.End:
                    AppendTextCell(builder, entry.Label, "A", row, EndStyle);
                    AppendTextCell(builder, entry.Value, "B", row, EndStyle);
                    break;
                default:
                    AppendTextCell(builder, entry.Label, "A", row, LabelStyle);
                    AppendTextCell(builder, entry.Value, "B", row, SummaryValueStyle);
                    break;
            }

            builder.AppendLine("</row>");
        }

        AppendWorksheetEnd(
            builder,
            autoFilter: null,
            paperSize: 9,
            orientation: "portrait",
            headerTitle: ProfessionalReportContract.SummarySheet,
            reportNumber: report.ReportNumber);
        return builder.ToString();
    }

    private static string BuildDailySheet(ProfessionalReport report)
    {
        var lastRow = 1 + report.DailyRows.Count;
        var builder = new StringBuilder();
        AppendWorksheetStart(
            builder,
            $"A1:L{lastRow}",
            freezeTopLeftCell: "D2",
            xSplit: 3,
            selected: false,
            widths: [14, 12, 10, 60, 12, 30, 10, 9, 18, 12, 46, 42]);
        AppendHeaderRow(builder, ProfessionalReportContract.DailyHeaders);
        for (var index = 0; index < report.DailyRows.Count; index++)
        {
            var row = report.DailyRows[index];
            var rowIndex = index + 2;
            var zebra = index % 2 == 1;
            AppendRowStart(builder, rowIndex, 30);
            AppendTextCell(builder, row.Device, "A", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
            AppendDateCell(builder, row.Date, "B", rowIndex, zebra ? ZebraDateStyle : DateStyle);
            var conclusionStyle = string.Equals(
                row.Conclusion,
                DailyReportComposer.FaultConclusion,
                StringComparison.Ordinal)
                ? SeverityStatusStyle(row.Severity)
                : NormalStatusStyle;
            AppendTextCell(builder, row.Conclusion, "C", rowIndex, conclusionStyle);
            AppendTextCell(builder, row.Summary, "D", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
            AppendTextCell(builder, row.DeviceId, "E", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
            AppendTextCell(builder, row.Location, "F", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
            AppendTextCell(builder, SeverityText(row.Severity), "G", rowIndex, SeverityStatusStyle(row.Severity));
            AppendNumberCell(builder, row.AnomalyCount, "H", rowIndex, zebra ? ZebraIntegerStyle : IntegerStyle);
            AppendTextCell(builder, row.AnomalyTimeRange, "I", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
            AppendTextCell(builder, row.DataQuality, "J", rowIndex, DataQualityStyle(row.DataQuality));
            AppendTextCell(builder, row.KeyMetrics, "K", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
            AppendTextCell(
                builder,
                string.IsNullOrWhiteSpace(row.SourceFiles) ? "—" : row.SourceFiles,
                "L",
                rowIndex,
                zebra ? ZebraBodyStyle : BodyStyle);
            builder.AppendLine("</row>");
        }

        AppendWorksheetEnd(
            builder,
            autoFilter: $"A1:L{lastRow}",
            paperSize: 9,
            orientation: "landscape",
            headerTitle: ProfessionalReportContract.DailySheet,
            reportNumber: report.ReportNumber);
        return builder.ToString();
    }

    private static string BuildDetailSheet(ProfessionalReport report)
    {
        var dataRowCount = Math.Max(1, report.DetailRows.Count);
        var lastRow = 1 + dataRowCount;
        var builder = new StringBuilder();
        AppendWorksheetStart(
            builder,
            $"A1:Q{lastRow}",
            freezeTopLeftCell: "A2",
            xSplit: 0,
            selected: false,
            widths: [6, 30, 16, 28, 24, 44, 12, 30, 26, 24, 24, 10, 10, 8, 24, 34, 8]);
        AppendHeaderRow(builder, ProfessionalReportContract.DetailHeaders);
        if (report.DetailRows.Count == 0)
        {
            AppendRowStart(builder, 2, 30);
            for (var column = 0; column < ProfessionalReportContract.DetailColumnCount; column++)
            {
                var value = column == 1 ? "本次检测未发现异常明细" : "—";
                var style = column == 1 ? BodyWrapStyle : CenterStyle;
                AppendTextCell(builder, value, ColumnNames[column], 2, style);
            }

            builder.AppendLine("</row>");
        }
        else
        {
            for (var index = 0; index < report.DetailRows.Count; index++)
            {
                var row = report.DetailRows[index];
                var rowIndex = index + 2;
                var zebra = index % 2 == 1;
                AppendRowStart(builder, rowIndex, 36);
                AppendTextCell(builder, row.Severity, "A", rowIndex, SeverityStatusStyle(row.Severity));
                AppendTextCell(builder, row.Device, "B", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.Time, "C", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.Issue, "D", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(
                    builder,
                    row.IssueValue,
                    "E",
                    rowIndex,
                    zebra ? ZebraAnomalyValueStyle : AnomalyValueStyle);
                AppendTextCell(builder, row.Recommendation, "F", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.DeviceId, "G", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.Location, "H", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.IssueType, "I", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.Detail, "J", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(
                    builder,
                    row.ActualValue,
                    "K",
                    rowIndex,
                    string.Equals(row.ActualValue, ReportMetricCatalog.UnknownValue, StringComparison.Ordinal)
                        ? zebra ? ZebraCenterStyle : CenterStyle
                        : zebra ? ZebraAnomalyValueStyle : AnomalyValueStyle);
                AppendTextCell(builder, row.LowerBound, "L", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.UpperBound, "M", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.Unit, "N", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.Basis, "O", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.SourceFile, "P", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.SourceLine, "Q", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                builder.AppendLine("</row>");
            }
        }

        AppendWorksheetEnd(
            builder,
            autoFilter: $"A1:Q{lastRow}",
            paperSize: 8,
            orientation: "landscape",
            headerTitle: ProfessionalReportContract.DetailSheet,
            reportNumber: report.ReportNumber);
        return builder.ToString();
    }

    private static string BuildDeviceSheet(ProfessionalReport report)
    {
        var dataRowCount = Math.Max(1, report.DeviceRows.Count);
        var lastRow = 1 + dataRowCount;
        var builder = new StringBuilder();
        AppendWorksheetStart(
            builder,
            $"A1:M{lastRow}",
            freezeTopLeftCell: "A2",
            xSplit: 0,
            selected: false,
            widths: [32, 12, 16, 16, 9, 12, 10, 30, 9, 24, 14, 40, 40]);
        AppendHeaderRow(builder, ProfessionalReportContract.DeviceHeaders);
        if (report.DeviceRows.Count == 0)
        {
            AppendRowStart(builder, 2, 30);
            for (var column = 0; column < ProfessionalReportContract.DeviceColumnCount; column++)
            {
                AppendTextCell(
                    builder,
                    column == 2 ? "无设备记录" : "—",
                    ColumnNames[column],
                    2,
                    column == 2 ? BodyWrapStyle : CenterStyle);
            }

            builder.AppendLine("</row>");
        }
        else
        {
            for (var index = 0; index < report.DeviceRows.Count; index++)
            {
                var row = report.DeviceRows[index];
                var rowIndex = index + 2;
                var zebra = index % 2 == 1;
                AppendRowStart(builder, rowIndex, 42);
                AppendTextCell(builder, row.Location, "A", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.DeviceId, "B", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.Name, "C", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.Status, "D", rowIndex, StatusStyle(row.StatusKind));
                AppendNumberCell(builder, row.DeviceDays, "E", rowIndex, zebra ? ZebraIntegerStyle : IntegerStyle);
                AppendTextCell(builder, row.DayCounts, "F", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendNumberCell(builder, row.AnomalyRecords, "G", rowIndex, zebra ? ZebraIntegerStyle : IntegerStyle);
                AppendTextCell(builder, row.MainIssueTypes, "H", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(
                    builder,
                    string.IsNullOrWhiteSpace(row.HighestSeveritySymbol)
                        ? "—"
                        : $"{row.HighestSeveritySymbol} {row.HighestSeverity}",
                    "I",
                    rowIndex,
                    SeverityStatusStyle(row.HighestSeverity));
                AppendTextCell(builder, row.FirstLastAnomaly, "J", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.PriorityCounts, "K", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(builder, row.Sources, "L", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.Recommendation, "M", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                builder.AppendLine("</row>");
            }
        }

        AppendWorksheetEnd(
            builder,
            autoFilter: $"A1:M{lastRow}",
            paperSize: 8,
            orientation: "landscape",
            headerTitle: ProfessionalReportContract.DeviceSheet,
            reportNumber: report.ReportNumber);
        return builder.ToString();
    }

    private static string BuildRunSheet(ProfessionalReport report)
    {
        var dataRowCount = Math.Max(1, report.RunRows.Count);
        var lastRow = 1 + dataRowCount;
        var builder = new StringBuilder();
        AppendWorksheetStart(
            builder,
            $"A1:O{lastRow}",
            freezeTopLeftCell: "A2",
            xSplit: 0,
            selected: false,
            widths: [12, 30, 12, 10, 10, 10, 10, 8, 8, 8, 10, 10, 8, 12, 32]);
        AppendHeaderRow(builder, ProfessionalReportContract.RunHeaders);
        if (report.RunRows.Count == 0)
        {
            AppendRowStart(builder, 2, 26);
            for (var column = 0; column < ProfessionalReportContract.RunColumnCount; column++)
            {
                AppendTextCell(
                    builder,
                    column == 2 ? "无可用运行指标" : "—",
                    ColumnNames[column],
                    2,
                    column == 2 ? BodyWrapStyle : CenterStyle);
            }

            builder.AppendLine("</row>");
        }
        else
        {
            for (var index = 0; index < report.RunRows.Count; index++)
            {
                var row = report.RunRows[index];
                var rowIndex = index + 2;
                var zebra = index % 2 == 1;
                AppendRowStart(builder, rowIndex, 26);
                AppendTextCell(builder, row.Device, "A", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendDateCell(builder, row.Date, "B", rowIndex, zebra ? ZebraDateStyle : DateStyle);
                AppendTextCell(builder, row.Metric, "C", rowIndex, zebra ? ZebraBodyStyle : BodyStyle);
                AppendTextCell(builder, row.Unit, "D", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendOptionalNumber(builder, row.Minimum, "E", rowIndex, zebra);
                AppendOptionalNumber(builder, row.Average, "F", rowIndex, zebra);
                AppendOptionalNumber(builder, row.Maximum, "G", rowIndex, zebra);
                AppendNumberCell(builder, row.SampleCount, "H", rowIndex, zebra ? ZebraIntegerStyle : IntegerStyle);
                AppendNumberCell(builder, row.InvalidCount, "I", rowIndex, zebra ? ZebraIntegerStyle : IntegerStyle);
                AppendNumberCell(builder, row.MissingCount, "J", rowIndex, zebra ? ZebraIntegerStyle : IntegerStyle);
                AppendOptionalNumber(builder, row.LowerThreshold, "K", rowIndex, zebra);
                AppendOptionalNumber(builder, row.UpperThreshold, "L", rowIndex, zebra);
                AppendNumberCell(builder, row.OutOfRangeCount, "M", rowIndex, zebra ? ZebraIntegerStyle : IntegerStyle);
                AppendTextCell(builder, row.Verdict, "N", rowIndex, zebra ? ZebraCenterStyle : CenterStyle);
                AppendTextCell(
                    builder,
                    string.IsNullOrWhiteSpace(row.SourceFile) ? "—" : row.SourceFile,
                    "O",
                    rowIndex,
                    zebra ? ZebraBodyStyle : BodyStyle);
                builder.AppendLine("</row>");
            }
        }

        AppendWorksheetEnd(
            builder,
            autoFilter: $"A1:O{lastRow}",
            paperSize: 8,
            orientation: "landscape",
            headerTitle: ProfessionalReportContract.RunSheet,
            reportNumber: report.ReportNumber);
        return builder.ToString();
    }

    private static string BuildNotesSheet(ProfessionalReport report)
    {
        var entries = BuildNotesEntries(report);
        var lastRow = Math.Max(1, entries.Count);
        var builder = new StringBuilder();
        AppendWorksheetStart(
            builder,
            $"A1:B{lastRow}",
            freezeTopLeftCell: null,
            xSplit: 0,
            selected: false,
            widths: [24, 110]);
        for (var index = 0; index < entries.Count; index++)
        {
            var entry = entries[index];
            var row = index + 1;
            var height = entry.Kind switch
            {
                ReportSummaryRowKind.Title => 34,
                ReportSummaryRowKind.Section => 24,
                ReportSummaryRowKind.Note => EstimateHeight(entry.Value, 110, 42, 210),
                ReportSummaryRowKind.End => 26,
                _ => EstimateHeight(
                    string.IsNullOrWhiteSpace(entry.Value) ? entry.Label : entry.Value,
                    110,
                    20,
                    180),
            };
            AppendRowStart(builder, row, height);
            switch (entry.Kind)
            {
                case ReportSummaryRowKind.Title:
                    AppendTextCell(builder, entry.Label, "A", row, TitleStyle);
                    AppendTextCell(builder, entry.Value, "B", row, SubtitleStyle);
                    break;
                case ReportSummaryRowKind.Section:
                    AppendTextCell(builder, entry.Label, "A", row, SectionStyle);
                    AppendBlankCell(builder, "B", row, SectionStyle);
                    break;
                case ReportSummaryRowKind.Note:
                    AppendTextCell(builder, entry.Label, "A", row, LabelStyle);
                    AppendTextCell(builder, entry.Value, "B", row, NoteStyle);
                    break;
                case ReportSummaryRowKind.End:
                    AppendTextCell(builder, entry.Label, "A", row, EndStyle);
                    AppendTextCell(builder, entry.Value, "B", row, EndStyle);
                    break;
                default:
                    AppendTextCell(builder, entry.Label, "A", row, LabelStyle);
                    AppendTextCell(builder, entry.Value, "B", row, SummaryValueStyle);
                    break;
            }

            builder.AppendLine("</row>");
        }

        AppendWorksheetEnd(
            builder,
            autoFilter: null,
            paperSize: 9,
            orientation: "portrait",
            headerTitle: ProfessionalReportContract.NotesSheet,
            reportNumber: report.ReportNumber);
        return builder.ToString();
    }

    private static List<ReportSummaryEntry> BuildNotesEntries(ProfessionalReport report)
    {
        var issueTypes = report.IssueTypeCounts.Count == 0
            ? "—"
            : string.Join(
                "；",
                report.IssueTypeCounts.Take(20).Select(static issue => $"{issue.Name}({issue.Count})"));
        return
        [
            new("检测说明", "方法、阈值、统计口径与限制", ReportSummaryRowKind.Title),
            new("一、方法与规则", "", ReportSummaryRowKind.Section),
            new("方法 / 规则版本", report.MethodVersion, ReportSummaryRowKind.Field),
            new("检测步骤", "枚举 CSV → 解析列名 → 行级规则 → 冻结/离线/传感器判定 → 聚合设备日 → 生成工作簿。", ReportSummaryRowKind.Field),
            new("阈值摘要", report.ThresholdSummary, ReportSummaryRowKind.Field),
            new("规则开关", report.RuleSwitches, ReportSummaryRowKind.Field),
            new("二、统计口径", "", ReportSummaryRowKind.Section),
            new("异常类型统计", issueTypes, ReportSummaryRowKind.Field),
            new("数据质量", "正常 / 异常 / 数据不完整；数据不完整表示存在缺失或无法解析的测点，不代表设备正常。", ReportSummaryRowKind.Field),
            new("有效处理文件", "有效处理 = 正常文件 + 异常文件；跳过文件不计入设备日。", ReportSummaryRowKind.Field),
            new("设备日", "同一设备同一日期的一个或多个 CSV 合并为一个设备日。", ReportSummaryRowKind.Field),
            new("跳过文件数", report.SkippedFiles.ToString(CultureInfo.InvariantCulture), ReportSummaryRowKind.Field),
            new("三、限制与术语", "", ReportSummaryRowKind.Section),
            new("限制", report.Disclaimers, ReportSummaryRowKind.Note),
            new("术语", "设备：由原始设备标识识别的变压器或充电桩；异常记录：规则命中的行/文件级问题；异常明细：可报告的逐条异常。", ReportSummaryRowKind.Note),
            new("— 说明结束 —", $"报告编号 {report.ReportNumber}", ReportSummaryRowKind.End),
        ];
    }

    private static void AppendWorksheetStart(
        StringBuilder builder,
        string dimension,
        string? freezeTopLeftCell,
        int xSplit,
        bool selected,
        int[] widths)
    {
        builder.AppendLine("""<?xml version="1.0" encoding="UTF-8"?>""");
        builder.AppendLine("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">""");
        builder.AppendLine("""<sheetPr><pageSetUpPr fitToPage="1"/></sheetPr>""");
        builder.AppendLine(CultureInfo.InvariantCulture, $"<dimension ref=\"{dimension}\"/>");
        var selectedAttribute = selected ? " tabSelected=\"1\"" : "";
        builder.Append(CultureInfo.InvariantCulture, $"<sheetViews><sheetView showGridLines=\"0\"{selectedAttribute} workbookViewId=\"0\">");
        if (freezeTopLeftCell is not null)
        {
            if (xSplit > 0)
            {
                builder.Append(CultureInfo.InvariantCulture, $"<pane xSplit=\"{xSplit}\" ySplit=\"1\" topLeftCell=\"{freezeTopLeftCell}\" activePane=\"bottomRight\" state=\"frozen\"/><selection pane=\"bottomRight\" activeCell=\"{freezeTopLeftCell}\" sqref=\"{freezeTopLeftCell}\"/>");
            }
            else
            {
                builder.Append(CultureInfo.InvariantCulture, $"<pane ySplit=\"1\" topLeftCell=\"{freezeTopLeftCell}\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\" activeCell=\"{freezeTopLeftCell}\" sqref=\"{freezeTopLeftCell}\"/>");
            }
        }
        else
        {
            builder.Append("""<selection activeCell="A1" sqref="A1"/>""");
        }

        builder.AppendLine("</sheetView></sheetViews>");
        builder.AppendLine("""<sheetFormatPr defaultRowHeight="18"/>""");
        builder.Append("<cols>");
        for (var index = 0; index < widths.Length; index++)
        {
            builder.Append(CultureInfo.InvariantCulture, $"<col min=\"{index + 1}\" max=\"{index + 1}\" width=\"{widths[index]}\" customWidth=\"1\"/>");
        }

        builder.AppendLine("</cols>");
        builder.AppendLine("<sheetData>");
    }

    private static void AppendWorksheetEnd(
        StringBuilder builder,
        string? autoFilter,
        int paperSize,
        string orientation,
        string headerTitle,
        string reportNumber)
    {
        builder.AppendLine("</sheetData>");
        if (!string.IsNullOrWhiteSpace(autoFilter))
        {
            builder.AppendLine(CultureInfo.InvariantCulture, $"<autoFilter ref=\"{autoFilter}\"/>");
        }

        builder.AppendLine("""<printOptions horizontalCentered="0" verticalCentered="0"/>""");
        builder.AppendLine("""<pageMargins left="0.4" right="0.4" top="0.6" bottom="0.6" header="0.3" footer="0.3"/>""");
        builder.AppendLine(CultureInfo.InvariantCulture, $"<pageSetup paperSize=\"{paperSize}\" orientation=\"{orientation}\" fitToWidth=\"1\" fitToHeight=\"0\"/>");
        var number = string.IsNullOrWhiteSpace(reportNumber) ? "—" : reportNumber;
        var header = $"&L&\"Microsoft YaHei,Bold\"&9电气异常检测报告 · {headerTitle}&R&\"Microsoft YaHei\"&9报告编号：{number}";
        var footer = "&L&\"Microsoft YaHei\"&9E-Detection&C&\"Microsoft YaHei\"&9第 &P 页 / 共 &N 页";
        builder.AppendLine(CultureInfo.InvariantCulture, $"<headerFooter><oddHeader>{EscapeXml(header)}</oddHeader><oddFooter>{EscapeXml(footer)}</oddFooter></headerFooter>");
        builder.AppendLine("</worksheet>");
    }

    private static void AppendHeaderRow(StringBuilder builder, IReadOnlyList<string> headers)
    {
        AppendRowStart(builder, 1, 32);
        for (var index = 0; index < headers.Count; index++)
        {
            AppendTextCell(builder, headers[index], ColumnNames[index], 1, HeaderStyle);
        }

        builder.AppendLine("</row>");
    }

    private static void AppendRowStart(StringBuilder builder, int rowIndex, double height)
    {
        builder.Append(CultureInfo.InvariantCulture, $"<row r=\"{rowIndex}\" ht=\"{height.ToString("0.#", CultureInfo.InvariantCulture)}\" customHeight=\"1\">");
    }

    private static void AppendTextCell(
        StringBuilder builder,
        string? value,
        string column,
        int rowIndex,
        int styleIndex)
    {
        var reference = $"{column}{rowIndex}";
        var text = EscapeXml(PrepareText(value ?? ""));
        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{styleIndex}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{text}</t></is></c>");
    }

    private static void AppendBlankCell(
        StringBuilder builder,
        string column,
        int rowIndex,
        int styleIndex)
    {
        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{column}{rowIndex}\" s=\"{styleIndex}\"/>");
    }

    private static void AppendNumberCell(
        StringBuilder builder,
        double value,
        string column,
        int rowIndex,
        int styleIndex)
    {
        var reference = $"{column}{rowIndex}";
        builder.Append(CultureInfo.InvariantCulture, $"<c r=\"{reference}\" s=\"{styleIndex}\"><v>{value.ToString("R", CultureInfo.InvariantCulture)}</v></c>");
    }

    private static void AppendOptionalNumber(
        StringBuilder builder,
        double? value,
        string column,
        int rowIndex,
        bool zebra)
    {
        if (value.HasValue)
        {
            AppendNumberCell(
                builder,
                value.Value,
                column,
                rowIndex,
                zebra ? ZebraDecimalStyle : DecimalStyle);
            return;
        }

        AppendTextCell(
            builder,
            ReportMetricCatalog.UnknownValue,
            column,
            rowIndex,
            zebra ? ZebraCenterStyle : CenterStyle);
    }

    private static void AppendDateCell(
        StringBuilder builder,
        DateTime? value,
        string column,
        int rowIndex,
        int styleIndex)
    {
        if (value.HasValue)
        {
            AppendNumberCell(builder, value.Value.Date.ToOADate(), column, rowIndex, styleIndex);
            return;
        }

        AppendTextCell(builder, DailyReportComposer.UnknownDate, column, rowIndex, styleIndex);
    }

    private static int SeverityStatusStyle(string? severity) =>
        severity?.Trim() switch
        {
            "高" => HighStatusStyle,
            "中" => MediumStatusStyle,
            "低" => LowStatusStyle,
            _ => CenterStyle,
        };

    private static int StatusStyle(ReportStatusKind kind) =>
        kind switch
        {
            ReportStatusKind.High => HighStatusStyle,
            ReportStatusKind.Medium => MediumStatusStyle,
            ReportStatusKind.Low => LowStatusStyle,
            ReportStatusKind.Incomplete => IncompleteStatusStyle,
            _ => NormalStatusStyle,
        };

    private static int DataQualityStyle(string? quality) =>
        quality switch
        {
            DailyReportComposer.DataQualityNormal => NormalStatusStyle,
            DailyReportComposer.DataQualityIncomplete => IncompleteStatusStyle,
            DailyReportComposer.DataQualityAnomaly => HighStatusStyle,
            _ => CenterStyle,
        };

    private static string SeverityText(string? severity) =>
        severity?.Trim() switch
        {
            "高" => "▲ 高",
            "中" => "◆ 中",
            "低" => "○ 低",
            _ => "—",
        };

    private static double EstimateHeight(string value, int columnWidth, double minimum, double maximum)
    {
        var lines = value
            .Split('\n')
            .Sum(line => Math.Max(1, (int)Math.Ceiling(DisplayWidth(line) / Math.Max(1.0, columnWidth - 1.0))));
        return Math.Clamp((lines * 15.0) + 6.0, minimum, maximum);
    }

    private static int DisplayWidth(string value) =>
        value.Sum(static character => character > 0x2E80 ? 2 : 1);

    private static string PrepareText(string value) =>
        ProfessionalReportText.PrepareCellText(value);

    private static string EscapeXml(string value) =>
        SecurityElement.Escape(RemoveInvalidXmlCharacters(value)) ?? "";

    private static string RemoveInvalidXmlCharacters(string value) =>
        ProfessionalReportText.RemoveInvalidXmlCharacters(value);

    private static void AddEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static void TryDelete(string path)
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
}
