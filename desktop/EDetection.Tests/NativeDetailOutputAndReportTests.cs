using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class NativeDetailOutputAndReportTests
{
    private static readonly XNamespace Spreadsheet =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    [Fact]
    public async Task ReportsAllHighRiskDevicesWithoutPreviewCap()
    {
        var root = CreateDirectory("all-high-risk");
        try
        {
            for (var i = 1; i <= 12; i++)
                File.WriteAllText(Path.Combine(root, $"20260712_1TM{i}.csv"),
                    "time,Uab,Ubc,Uca\n0,,,\n1,,,\n2,,,\n", Encoding.UTF8);
            var events = new List<DetectionBackendEvent>();
            var code = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest { InputDirectory = root, WriteReport = false },
                new ImmediateProgress(events), TestContext.Current.CancellationToken);
            Assert.Equal(0, code);
            var summary = Assert.Single(events, e => e.EventName == "report_summary");
            Assert.Equal(12, summary.HighRiskDevices?.Count);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task DetailOutputTrueCountsExpandedDetailRowsConsistently()
    {
        var root = CreateDirectory("detail-output-counts");
        try
        {
            var input = Path.Combine(root, "input");
            var output = Path.Combine(root, "output");
            Directory.CreateDirectory(input);
            File.WriteAllText(
                Path.Combine(input, "20260712_1TM4.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic\n0,320,320,320,1500,1500,10\n",
                Encoding.UTF8);
            var configPath = Path.Combine(root, "config.json");
            File.WriteAllText(configPath, """{"detail_output":true}""", Encoding.UTF8);

            var events = new List<DetectionBackendEvent>();
            var exitCode = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = input,
                    OutputDirectory = output,
                    ConfigPath = configPath,
                    WriteReport = true,
                    ReportFileNameTemplate = "计数一致_{date}_{time}",
                },
                new ImmediateProgress(events),
                TestContext.Current.CancellationToken);

            Assert.Equal(0, exitCode);
            var fileResult = Assert.Single(events, e => e.EventName == "file_result");
            var summary = Assert.Single(events, e => e.EventName == "report_summary");
            var completed = Assert.Single(events, e => e.EventName == "run_completed");
            var written = Assert.Single(events, e => e.EventName == "report_written");

            Assert.Equal(3, summary.DetailPreview!.Count);
            Assert.Equal(3, summary.DetailPreviewCount);
            Assert.Equal(3, summary.AnomalyRecords);
            Assert.Equal(3, fileResult.AnomalyCount);
            Assert.Equal(3, completed.AnomalyRecords);
            Assert.Equal(3, written.AnomalyRecords);

            using var archive = ZipFile.OpenRead(written.ReportPath!);
            var overview = LoadWorksheet(archive, "xl/worksheets/sheet1.xml");
            var devices = LoadWorksheet(archive, "xl/worksheets/sheet3.xml");
            var issues = LoadWorksheet(archive, "xl/worksheets/sheet4.xml");

            Assert.Equal("3", ReadCell(overview, "B8"));
            Assert.Equal("3", ReadCell(devices, "D2"));
            var issueCounts = issues.Descendants(Spreadsheet + "row")
                .Skip(1)
                .Select(row => row.Elements(Spreadsheet + "c").ToArray())
                .Where(cells => cells.Length >= 3 && CellText(cells[0]) == "异常类型")
                .Select(cells => int.Parse(CellText(cells[2]), System.Globalization.CultureInfo.InvariantCulture))
                .Sum();
            Assert.Equal(3, issueCounts);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task CompactTruncatedTypeStillMarksConstantColumnsAndFiltersPlusTypes()
    {
        var root = CreateDirectory("compact-constant-marker");
        try
        {
            var input = Path.Combine(root, "input");
            Directory.CreateDirectory(input);
            File.WriteAllText(
                Path.Combine(input, "20260712_1TM4.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic,有功功率,功率因数,A相温度\n"
                + "0,320,320,320,1500,10,10,-100,0.5,110\n"
                + "1,320,320,320,1520,11,11,-101,0.6,111\n"
                + "2,320,320,320,1540,12,12,-102,0.4,112\n",
                Encoding.UTF8);
            var configPath = Path.Combine(root, "config.json");
            File.WriteAllText(
                configPath,
                """{"current_overload":true,"current_unbalance":true,"power_factor":true}""",
                Encoding.UTF8);

            var events = new List<DetectionBackendEvent>();
            var exitCode = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = input,
                    ConfigPath = configPath,
                    WriteReport = false,
                },
                new ImmediateProgress(events),
                TestContext.Current.CancellationToken);

            Assert.Equal(0, exitCode);
            var summary = Assert.Single(events, e => e.EventName == "report_summary");
            var constantPreview = summary.DetailPreview!.Single(preview =>
                preview.SourceIssueTypes.Contains("数据恒定", StringComparer.Ordinal));
            Assert.DoesNotContain("数据恒定", constantPreview.IssueType, StringComparison.Ordinal);
            Assert.Contains("+", constantPreview.IssueType, StringComparison.Ordinal);
            Assert.Contains("Uab", constantPreview.ConstantColumns);
            Assert.Contains("Ubc", constantPreview.ConstantColumns);
            Assert.Contains("Uca", constantPreview.ConstantColumns);
            Assert.DoesNotContain(
                summary.TopIssueTypes ?? [],
                issue => issue.Name.StartsWith('+') || issue.Name.Contains("+", StringComparison.Ordinal) && issue.Name.EndsWith("类", StringComparison.Ordinal));
            Assert.All(
                summary.HighRiskDevices ?? [],
                device => Assert.DoesNotContain("+3类", device.MainIssueTypes, StringComparison.Ordinal));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task ReportTemplateEmptyOrWhitespaceUsesDefaultAndWriteReportFalseSkipsValidation()
    {
        var root = CreateDirectory("template-defaults");
        try
        {
            var input = Path.Combine(root, "input");
            Directory.CreateDirectory(input);
            File.WriteAllText(
                Path.Combine(input, "20260712_1TM4.csv"),
                "time,Uab,Ubc,Uca\n0,320,380,380\n",
                Encoding.UTF8);

            foreach (var template in new[] { null, "", "   " })
            {
                var output = Path.Combine(root, "out-" + Guid.NewGuid().ToString("N"));
                var events = new List<DetectionBackendEvent>();
                var exitCode = await new NativeDetectionBackendService().RunDetectionAsync(
                    new DetectionRequest
                    {
                        InputDirectory = input,
                        OutputDirectory = output,
                        WriteReport = true,
                        ReportFileNameTemplate = template,
                    },
                    new ImmediateProgress(events),
                    TestContext.Current.CancellationToken);

                Assert.Equal(0, exitCode);
                var written = Assert.Single(events, e => e.EventName == "report_written");
                Assert.Matches(
                    @"^电气异常报告_\d{8}_\d{6}\.xlsx$",
                    Path.GetFileName(written.ReportPath!));
                Assert.True(File.Exists(written.ReportPath));
            }

            var invalidEvents = new List<DetectionBackendEvent>();
            var invalidExit = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = input,
                    OutputDirectory = Path.Combine(root, "invalid"),
                    WriteReport = true,
                    ReportFileNameTemplate = "报告_{unknown}",
                },
                new ImmediateProgress(invalidEvents),
                TestContext.Current.CancellationToken);
            Assert.Equal(1, invalidExit);
            Assert.Contains(
                invalidEvents,
                e => e.EventName == "error" && (e.Message?.Contains("模板无效", StringComparison.Ordinal) ?? false));

            var noReportEvents = new List<DetectionBackendEvent>();
            var noReportExit = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = input,
                    OutputDirectory = Path.Combine(root, "no-report"),
                    WriteReport = false,
                    ReportFileNameTemplate = "报告_{unknown}",
                },
                new ImmediateProgress(noReportEvents),
                TestContext.Current.CancellationToken);
            Assert.Equal(0, noReportExit);
            Assert.DoesNotContain(noReportEvents, e => e.EventName == "report_written");
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task ReportWriteFailureMessageHidesAbsoluteOutputAndTemporaryPaths()
    {
        var root = CreateDirectory("report-error-message");
        try
        {
            var input = Path.Combine(root, "input");
            Directory.CreateDirectory(input);
            File.WriteAllText(
                Path.Combine(input, "20260712_1TM4.csv"),
                "time,Uab,Ubc,Uca\n0,320,380,380\n",
                Encoding.UTF8);
            var outputFile = Path.Combine(root, "output-is-a-file");
            File.WriteAllText(outputFile, "blocked", Encoding.UTF8);

            var events = new List<DetectionBackendEvent>();
            var exitCode = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = input,
                    OutputDirectory = outputFile,
                    WriteReport = true,
                    ReportFileNameTemplate = "报告",
                },
                new ImmediateProgress(events),
                TestContext.Current.CancellationToken);

            Assert.Equal(1, exitCode);
            var error = Assert.Single(events, e => e.EventName == "error");
            Assert.Contains("报告写入失败", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(outputFile, error.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(":\\", error.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(".tmp", error.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    [Fact]
    public async Task ReportWithLongLegalFinalPathUsesShortTemporaryName()
    {
        var root = CreateDirectory("report-long-path");
        var outputRoot = Path.Combine(
            Path.GetTempPath(),
            "edetection-long-" + Guid.NewGuid().ToString("N"));
        try
        {
            var input = Path.Combine(root, "input");
            Directory.CreateDirectory(input);
            File.WriteAllText(
                Path.Combine(input, "20260712_1TM4.csv"),
                "time,Uab,Ubc,Uca\n0,320,380,380\n",
                Encoding.UTF8);
            outputRoot = BuildPathOfLength(outputRoot, 214);
            Directory.CreateDirectory(outputRoot);
            var finalPath = Path.Combine(outputRoot, "报告.xlsx");
            Assert.Equal(222, finalPath.Length);

            var events = new List<DetectionBackendEvent>();
            var exitCode = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = input,
                    OutputDirectory = outputRoot,
                    WriteReport = true,
                    ReportFileNameTemplate = "报告",
                },
                new ImmediateProgress(events),
                TestContext.Current.CancellationToken);

            Assert.Equal(0, exitCode);
            var written = Assert.Single(events, e => e.EventName == "report_written");
            Assert.Equal(finalPath, written.ReportPath);
            Assert.True(File.Exists(finalPath));
            Assert.Empty(Directory.EnumerateFiles(outputRoot, "*.tmp"));
        }
        finally
        {
            DeleteDirectory(outputRoot);
            DeleteDirectory(root);
        }
    }

    [Fact]
    public void IssueRowsAndTopTypesIgnoreAggregatePlusTokens()
    {
        var details = new[]
        {
            new ReportDetailPreview
            {
                Building = "根目录",
                Transformer = "1TM4",
                SourceFile = "1TM4.csv",
                RelativePath = "1TM4.csv",
                IssueType = "电压异常; +2类",
                IssueDetail = "电压异常",
                Severity = "中",
            },
        };

        var rows = ReportComposer.BuildIssueRows(details, CancellationToken.None);
        var issueRows = rows.Skip(1)
            .Where(row => row.Count >= 3 && row[0]?.ToString() == "异常类型")
            .Select(row => row[1]?.ToString() ?? "")
            .ToList();
        Assert.Contains("电压异常", issueRows);
        Assert.DoesNotContain("+2类", issueRows);
        Assert.DoesNotContain(issueRows, name => name.StartsWith('+'));
    }

    [Fact]
    public void ConcurrentTargetCollisionRetriesWithUniqueSuffix()
    {
        var root = CreateDirectory("report-collision-retry");
        try
        {
            var outputRoot = Path.Combine(root, "output");
            Directory.CreateDirectory(outputRoot);
            File.WriteAllText(Path.Combine(outputRoot, "报告.xlsx"), "occupied");
            Directory.CreateDirectory(Path.Combine(outputRoot, "报告_1.xlsx"));
            var temporaryPath = Path.Combine(outputRoot, ".ed-tmp-test.tmp");
            File.WriteAllText(temporaryPath, "workbook");

            var initialPath = ReportFileNamePolicy.BuildUniquePath(outputRoot, "报告");
            Assert.Equal(Path.Combine(outputRoot, "报告_2.xlsx"), initialPath);
            // Simulate another publisher taking the initially selected name.
            Directory.CreateDirectory(Path.Combine(outputRoot, "报告_2.xlsx"));

            var published = ExcelReportWriter.PublishReportFile(
                temporaryPath,
                outputRoot,
                "报告",
                initialPath);

            Assert.Equal(Path.Combine(outputRoot, "报告_3.xlsx"), published);
            Assert.True(File.Exists(published));
            Assert.False(File.Exists(temporaryPath));
        }
        finally
        {
            DeleteDirectory(root);
        }
    }

    private static string BuildPathOfLength(string seed, int length)
    {
        var path = seed;
        while (path.Length < length)
        {
            var remaining = length - path.Length;
            var segmentLength = Math.Min(40, remaining - 1);
            if (segmentLength <= 0)
            {
                path += new string('d', remaining);
                break;
            }

            path = Path.Combine(path, new string('d', segmentLength));
        }

        return path;
    }

    private static XDocument LoadWorksheet(ZipArchive archive, string entryName)
    {
        using var stream = archive.GetEntry(entryName)!.Open();
        return XDocument.Load(stream);
    }

    private static string ReadCell(XDocument worksheet, string reference)
    {
        var cell = worksheet
            .Descendants(Spreadsheet + "c")
            .Single(element => string.Equals((string?)element.Attribute("r"), reference, StringComparison.Ordinal));
        return CellText(cell);
    }

    private static string CellText(XElement cell) =>
        cell.Descendants(Spreadsheet + "t").SingleOrDefault()?.Value
        ?? cell.Descendants(Spreadsheet + "v").SingleOrDefault()?.Value
        ?? "";

    private static string CreateDirectory(string name)
    {
        var path = Path.Combine(Path.GetTempPath(), $"edetection-{name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteDirectory(string path)
    {
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    private sealed class ImmediateProgress(List<DetectionBackendEvent> events) : IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => events.Add(value);
    }
}
