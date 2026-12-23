using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;
using Xunit;

namespace EDetection.Tests;

public sealed class FieldDataRegressionTests
{
    [Theory]
    [InlineData("正常_20261212.csv", "time,Uab,Ubc,Uca,Ia,Ib,Ic\n0,380,381,382,10,11,12\n1,381,382,383,11,12,13", "正常")]
    [InlineData("缺失.csv", "time,Uab,Ubc,Uca,Ia,Ib,Ic\n0,380,,382,10,11,12\n1,381,382,383,11,12,13", "数据不足")]
    [InlineData("无效.csv", "nothing,other\n0,1", "未检测")]
    [InlineData("配电_20261212.csv", FeederHeader + "0,10,10,10,1,1,1,0,0\n", "未检测")]
    public async Task InventoryPreservesEveryInput(string name, string data, string expected)
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, name), data);
        var events = new Events();
        var result = await new NativeDetectionBackendService().RunDetectionAsync(new DetectionRequest
        {
            InputDirectory = directory.Path,
            OutputDirectory = directory.Path,
            WriteReport = true
        }, events, TestContext.Current.CancellationToken);
        Assert.Equal(0, result);
        using var archive = System.IO.Compression.ZipFile.OpenRead(Assert.Single(Directory.GetFiles(directory.Path, "*.xlsx")));
        using var workbook = archive.GetEntry("xl/workbook.xml")!.Open();
        var sheets = System.Xml.Linq.XDocument.Load(workbook).Descendants().Where(x => x.Name.LocalName == "sheet").ToList();
        foreach (var title in new[] { "文件清单", "设备状态" })
        {
            var number = sheets.FindIndex(x => x.Attribute("name")!.Value == title) + 1;
            using var stream = archive.GetEntry($"xl/worksheets/sheet{number}.xml")!.Open();
            var cells = System.Xml.Linq.XDocument.Load(stream).Descendants().Where(x => x.Name.LocalName == "c")
                .ToDictionary(x => x.Attribute("r")!.Value, x => x.Value);
            Assert.Equal(expected, cells["B2"]);
            if (title == "文件清单") Assert.Equal(name, cells["A2"]);
            if (title == "设备状态" && name.StartsWith("配电", StringComparison.Ordinal)) Assert.EndsWith("|F", cells["A2"]);
        }
    }

    [Fact]
    public async Task TwoDailyFilesWithDifferentDatePositionsProduceOneDevice()
    {
        using var root = new TemporaryDirectory();
        foreach (var name in new[] { "20261212_1TM1.csv", "1TM1_20261213.csv" })
            File.WriteAllText(Path.Combine(root.Path, name), "time,Uab,Ubc,Uca,Ia,Ib,Ic\n0,380,381,382,10,11,12");
        var result = await new NativeDetectionBackendService().RunDetectionAsync(new DetectionRequest
        {
            InputDirectory = root.Path,
            OutputDirectory = root.Path,
            WriteReport = true
        }, new Events(), TestContext.Current.CancellationToken);
        Assert.Equal(0, result);
        using var archive = System.IO.Compression.ZipFile.OpenRead(Assert.Single(Directory.GetFiles(root.Path, "*.xlsx")));
        using var stream = archive.GetEntry("xl/worksheets/sheet8.xml")!.Open();
        var cells = System.Xml.Linq.XDocument.Load(stream).Descendants().Where(x => x.Name.LocalName == "c")
            .ToDictionary(x => x.Attribute("r")!.Value, x => x.Value);
        Assert.Equal("1TM1", cells["A2"]);
        Assert.Equal("2", cells["C2"]);
        Assert.False(cells.ContainsKey("A3"));
    }

    private sealed class Events : List<DetectionBackendEvent>, IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => Add(value);
    }

    private static async Task<Events> Detect(string csv, string? extra = null, string? profiles = null, string? config = null, int expectedCode = 0)
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "楼1TM1_20261212.csv"), csv, System.Text.Encoding.UTF8);
            var devices = Path.Combine(root.FullName, "devices.json");
            var settings = Path.Combine(root.FullName, "config.json");
            if (extra is not null)
            {
                File.WriteAllText(Path.Combine(root.FullName, "高压_20261212.csv"), extra, System.Text.Encoding.UTF8);
            }
            if (profiles is not null)
            {
                File.WriteAllText(devices, profiles);
            }
            if (config is not null)
            {
                File.WriteAllText(settings, config);
            }
            var events = new Events();
            var code = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = root.FullName,
                    DeviceProfilePath = devices,
                    ConfigPath = config is null ? null : settings,
                    WriteReport = false,
                },
                events, TestContext.Current.CancellationToken);
            Assert.Equal(expectedCode, code);
            return events;
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Fact]
    public async Task ReusedMeasurementBuffersDoNotCarryMissingValuesAcrossHours()
    {
        var events = await Detect("time,Uab,Ubc,Uca,Ia\n0,315,380,381,27\n1,316,380,381,\n2,317,380,381,35");
        var details = events.Single(e => e.EventName == "report_summary").FullDetails!;
        var day = Assert.IsType<EDetection.NativeCore.Detection.PhaseDay>(details.First().PhaseDay);
        Assert.Equal(27d, day[3, 0]);
        Assert.Null(day[3, 1]);
        Assert.Equal(35d, day[3, 2]);
        Assert.Contains(details, d => d.ReportValues["Uab"] == 316 && !d.ReportValues.ContainsKey("Ia"));
    }

    [Fact]
    public void PlainAndQuotedRecordsPreserveEmptyAndTrimmedFields()
    {
        string[] expected = ["", "123", "", "值", ""];
        Assert.Equal(expected, TelemetryCsv.SplitCsvLine(", 123 , , 值 ,"));
        Assert.Equal(expected, TelemetryCsv.SplitCsvLine(",\" 123 \", ,\" 值 \","));
    }

    [Theory]
    [InlineData("380\0")]
    [InlineData("1e999")]
    [InlineData("-Infinity")]
    [InlineData("NaN")]
    public void CorruptMeasurementsAreNeverValid(string cell)
    {
        Assert.False(TelemetryCsv.TryParseDouble(cell, out _));
    }

    [Theory]
    [InlineData("353", "normal")]
    [InlineData("430", "normal")]
    [InlineData("352.999", "anomaly")]
    [InlineData("430.001", "anomaly")]
    public async Task VoltageThresholdsIncludeBothEndpoints(string value, string expected)
    {
        var events = await Detect($"time,Uab\n0,{value}");
        Assert.Equal(expected, events.Single(e => e.EventName == "file_result").Status);
    }

    [Theory]
    [InlineData("time,Uab\n\n", "skipped")]
    [InlineData("time,Uab\n平均值,380\n", "skipped")]
    [InlineData("time,Uab,Uab\n0,320,440", "skipped")]
    [InlineData("time,Uab,Uab\n0,-1,380", "skipped")]
    [InlineData("time,Uab,remark\n0,380,\"abc\nx,320,y\"", "normal")]
    [InlineData("time,Uab,remark\n0,380,\"abc", "skipped")]
    [InlineData("time,Uab,Ia\n0,380", "skipped")]
    [InlineData("time,Uab\n0,3\"8\"0", "skipped")]
    [InlineData("time,Uab\n0,\"38\"0", "skipped")]
    [InlineData("time,Uab,remark\n0,380,\"a\"\"b,c\"", "normal")]
    [InlineData("time,Uab(kV)（测点）\n0,0.38", "skipped")]
    [InlineData("time,Uab,PF（％）\n0,380,95", "skipped")]
    [InlineData("time,Uab(kV)\n0,0.38", "skipped")]
    public async Task RespectRecordBoundariesAndRejectAmbiguousData(string csv, string expected)
    {
        var events = await Detect(csv);
        Assert.Equal(expected, events.Single(e => e.EventName == "file_result").Status);
    }

    [Fact]
    public async Task OfflineAndValidVoltageEvidenceBothCount()
    {
        var events = await Detect("time,Uab\n0,320\n1,-1\n2,-1");
        Assert.Equal(2, events.Single(e => e.EventName == "run_completed").AnomalyRecords);
        Assert.Equal(2, events.Single(e => e.EventName == "report_summary").DetailPreviewCount);
    }

    [Fact]
    public async Task SignedPowerAndUnityFactorArePreservedWithoutCtDiagnosis()
    {
        var events = await Detect("time,Ia,有功功率,功率因数\n8,10,-1,-1", config: """{"power_factor":true}""");
        var summary = events.Single(e => e.EventName == "report_summary");
        var detail = Assert.Single(summary.FullDetails!);
        Assert.Equal("反向有功功率", detail.IssueType);
        Assert.Contains("光伏", detail.RuleEvidence);
        Assert.NotNull(detail.PhaseDay);
        Assert.Equal(10d, detail.PhaseDay[3, 8]);
        Assert.Equal(-1, detail.ReportValues["功率因数"]);
        Assert.Equal(-1, detail.ReportValues["有功功率"]);
        Assert.NotEqual("高", detail.Severity);
    }

    [Fact]
    public async Task PreviewLimitDoesNotTruncateAnalysis()
    {
        var csv = "time,Uab,Ia,有功功率\n" + string.Concat(Enumerable.Range(0, 100).Select(i => $"1,{310 + i % 10},{10 + i},{5 + i}\n")) + "23,380,10,-5";
        var summary = (await Detect(csv)).Single(e => e.EventName == "report_summary");
        Assert.Equal(100, summary.DetailPreview!.Count);
        Assert.Equal(101, summary.FullDetails!.Count);
        Assert.Contains(summary.FullDetails, d => d.IssueType == "反向有功功率");
        Assert.DoesNotContain(summary.DetailPreview, d => d.IssueType == "反向有功功率");
    }

    [Fact]
    public async Task CompareOnlyConfiguredFeedersAndKeepRatioEvidenceSeparate()
    {
        var low = "time,Uab,Ubc,Uca,Ia,有功功率,无功功率\n" + string.Concat(Enumerable.Range(0, 24)
            .Select(h => $"{h},400,260,200,10,-5,0\n"));
        var high = ",F-Uab,F-Ubc,F-Uca,F-Ia,F-Ib,F-Ic,F-有功功率,F-无功功率\n" + string.Concat(Enumerable.Range(0, 24)
            .Select(h => $"{h}时,10,10,10,1,1,1,-3,0\n"));
        var raw = (await Detect(low, high)).Single(e => e.EventName == "report_summary");
        Assert.DoesNotContain(raw.EvidenceNotes, n => n.Contains("上下游同时"));
        Assert.Contains(raw.EvidenceNotes, n => n.Contains("固定比例偏差"));
        Assert.Contains(raw.EvidenceNotes, n => n.Contains("无功功率全零"));
        Assert.Equal(0, raw.SensorOverview!.SensorMissingRows);
        var linked = (await Detect(low, high, """{"楼1TM1":{"Photovoltaic":true,"VerifiedUpstream":"F"}}"""))
            .Single(e => e.EventName == "report_summary");
        Assert.Contains(linked.EvidenceNotes, n => n.Contains("上下游同时负有功 24 次"));
        Assert.Contains(linked.EvidenceNotes, n => n.Contains("已登记光伏"));
        Assert.Equal(raw.AnomalyRecords, linked.AnomalyRecords);
    }

    [Theory]
    [InlineData("""{"V_MIN_THRESHOLD":-10}""")]
    [InlineData("""{"V_MIN_THRESHOLD":350,"V_MIN_THRESHOLD":240}""")]
    public async Task RejectInvalidConfigurationBeforeReadingFiles(string json)
    {
        var events = await Detect("time,Uab\n0,320", config: json, expectedCode: 1);
        Assert.Equal("error", Assert.Single(events).EventName);
    }

    [Fact]
    public async Task NoValidFilesNeverProducesNormalSummary()
    {
        var report = (await Detect(",Uab\n平均值,380")).Single(e => e.EventName == "report_summary");
        var text = new EDetection.Desktop.Services.ReportSummaryComposer().BuildCompletionSummaryText(
            new EDetection.Desktop.Models.ReportSummaryContext
            {
                TotalFiles = 1,
                SkippedFiles = report.SkippedFiles!.Value,
            });
        Assert.Contains("不能给出正常结论", text);
        Assert.DoesNotContain("整体正常", text);
    }

    [Fact]
    public void SameNumberInSeparateBuildingsUsesSeparateStatistics()
    {
        var rows = ReportComposer.BuildIssueRows(
            [
                new ReportDetailPreview { Building = "甲楼", Transformer = "1TM4", SourceFile = "甲楼1TM4.csv", IssueType = "电压异常" },
                new ReportDetailPreview { Building = "乙楼", Transformer = "1TM4", SourceFile = "乙楼1TM4.csv", IssueType = "反向有功功率" },
            ], TestContext.Current.CancellationToken);
        var groups = rows.Where(r => Equals(r[0], "变压器")).ToList();
        Assert.Equal(2, groups.Count);
        Assert.All(groups, group => Assert.Equal(1, group[2]));
        Assert.NotEqual(groups[0][1], groups[1][1]);
    }

    [Theory]
    [InlineData("楼1TM1_2026_12_12.csv", "楼1TM1")]
    [InlineData("楼1TM1_2026_02_31.csv", "楼1TM1_2026_02_31")]
    [InlineData("楼1TM123456789.csv", "楼1TM123456789")]
    [InlineData("20261212.csv", "20261212")]
    [InlineData("甲楼/设备_2026年12月12日.csv", "甲楼/设备")]
    public void DeviceProfileKeyOnlyRemovesValidDates(string source, string expected) =>
        Assert.Equal(expected, DeviceProfiles.Key(source));

    [Theory]
    [InlineData("00:00:00", true)]
    [InlineData("1:00时", false)]
    [InlineData("1时时", false)]
    [InlineData("23:30", false)]
    public void HourlyEvidenceRequiresExactHour(string value, bool expected) =>
        Assert.Equal(expected, EDetection.Domain.HourlySeries.TryHour(value, out _));

    [Fact]
    public async Task NestedDayFoldersCannotShareAnUpstreamSeries()
    {
        var root = Directory.CreateTempSubdirectory("run-2026_12_12-");
        try
        {
            var low = Directory.CreateDirectory(Path.Combine(root.FullName, "2026_12_11"));
            var high = Directory.CreateDirectory(Path.Combine(root.FullName, "2026_12_12"));
            File.WriteAllText(Path.Combine(low.FullName, "楼1TM1.csv"),
                "time,Ia,有功功率\n" + string.Concat(Enumerable.Range(0, 24).Select(h => $"{h},10,-5\n")),
                System.Text.Encoding.UTF8);
            File.WriteAllText(Path.Combine(high.FullName, "高压.csv"),
                ",F-Uab,F-Ubc,F-Uca,F-Ia,F-Ib,F-Ic,F-有功功率,F-无功功率\n" +
                string.Concat(Enumerable.Range(0, 24).Select(h => $"{h}时,10,10,10,1,1,1,-3,0\n")),
                System.Text.Encoding.UTF8);
            var profile = Path.Combine(root.FullName, "devices.json");
            File.WriteAllText(profile, """{"2026_12_11/楼1TM1":{"VerifiedUpstream":"F"}}""");
            var events = new Events();
            var result = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest { InputDirectory = root.FullName, DeviceProfilePath = profile, WriteReport = false },
                events, TestContext.Current.CancellationToken);
            Assert.Equal(0, result);
            var summary = events.Single(e => e.EventName == "report_summary");
            Assert.Contains(summary.EvidenceNotes, n => n.Contains("未比对"));
            Assert.DoesNotContain(summary.EvidenceNotes, n => n.Contains("上下游同时负有功"));
            Assert.All(summary.FullDetails!, d => Assert.Equal("2026-12-11", d.Date));
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData("true", "false", "禁止反送，需复核")]
    [InlineData("false", "true", "允许反送，保留方向记录")]
    [InlineData("true", "null", "反送约定未知")]
    public async Task RegistrationDoesNotDetermineExportPermission(string pv, string allowed, string note)
    {
        var profile = $$$"""{"楼1TM1":{"Photovoltaic":{{{pv}}},"ExportAllowed":{{{allowed}}}}}""";
        var events = await Detect("time,Ia,有功功率\n8,10,-5", profiles: profile);
        var summary = events.Single(e => e.EventName == "report_summary");
        Assert.Contains(summary.EvidenceNotes, n => n.Contains(note));
        Assert.Equal("反向有功功率", Assert.Single(summary.FullDetails!).IssueType);
    }

    [Theory]
    [InlineData("0,1,2", "11", "中位数")]
    [InlineData("0,1,2", "-1", "仅有 3 个有效整点")]
    [InlineData("0,1,1", "11", "高压采样时间或数据无效")]
    [InlineData("0,1", "12", "仅有 2 个有效整点")]
    public async Task CompareOnlyValidSimultaneousVoltages(string hours, string value, string note)
    {
        var header = string.Join(",", new[] { "A", "B", "C" }.SelectMany(id =>
            new[] { "Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "有功功率", "无功功率" }.Select(k => $"{id}-{k}")));
        var high = "," + header + "\n" + string.Concat(hours.Split(',').Select(h =>
            $"{h}时,10,10,10,1,1,1,3,0,10,10,10,1,1,1,3,0,{value},{value},{value},1,1,1,3,0\n"));
        var events = await Detect("time,Uab\n0,380", high,
            """{"高压|A":{"RatedVoltageKv":10},"高压|B":{"RatedVoltageKv":10},"高压|C":{"RatedVoltageKv":10}}""");
        var summary = events.Single(e => e.EventName == "report_summary");
        Assert.Contains(summary.EvidenceNotes, n => n.Contains(note));
        Assert.Equal(note == "中位数" ? 1 : 0, summary.EvidenceNotes.Count(n => n.Contains("中位数")));
        Assert.Empty(summary.FullDetails!);
    }

    [Fact]
    public void DeviceProfileStoresOnlyConfiguredFacts()
    {
        var profile = new EDetection.Domain.DeviceProfile(true, false, "F");
        var json = System.Text.Json.JsonSerializer.SerializeToElement(profile);
        Assert.Equal(["ExportAllowed", "Photovoltaic", "VerifiedUpstream"],
            json.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).ToArray());
    }

    [Theory]
    [InlineData("12", false)]
    [InlineData("null", false)]
    [InlineData("10", true)]
    public async Task CompareOnlyConfirmedSameVoltageClassEvenWhenPowerIsMissing(string rated, bool warn)
    {
        var header = string.Join(",", new[] { "A", "B", "C", "D" }.SelectMany(id =>
            new[] { "Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "有功功率", "无功功率" }.Select(k => $"{id}-{k}")));
        var high = "," + header + "\n" + string.Concat(Enumerable.Range(0, 24).Select(h =>
            $"{h}时,10.4,10.4,10.4,1,1,1,3,0,10.4,10.4,10.4,1,1,1,3,0,10.4,10.4,10.4,1,1,1,3,0,12.5,12.5,12.5,1,1,1,,0\n"));
        var profiles = $$$"""{"高压|A":{"RatedVoltageKv":10},"高压|B":{"RatedVoltageKv":10.0},"高压|C":{"RatedVoltageKv":10},"高压|D":{"RatedVoltageKv":{{{rated}}}}}""";
        var events = await Detect("time,Uab\n0,380", high, profiles);
        var summary = events.Single(e => e.EventName == "report_summary");
        Assert.Equal(warn, summary.EvidenceNotes.Any(n => n.Contains("中位数")));
        if (warn) Assert.Contains(summary.EvidenceNotes, n => n.Contains("D 在 24 个整点"));
        Assert.Empty(summary.FullDetails!);
    }

    private const string FeederHeader = "time,F-Uab,F-Ubc,F-Uca,F-Ia,F-Ib,F-Ic,F-有功功率,F-无功功率\n";

    [Fact]
    public async Task QuietFeederOnlyRunReportsMissingLimitsAndPartialCoverage()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, "高压_20261212.csv"), FeederHeader + "0,10,10,10,5,6,7,3,0\n");
        var events = new Events();
        var code = await new NativeDetectionBackendService().RunDetectionAsync(new DetectionRequest
        {
            InputDirectory = directory.Path,
            OutputDirectory = directory.Path,
            WriteReport = true
        }, events, TestContext.Current.CancellationToken);
        Assert.Equal(0, code);
        var summary = Assert.Single(events, e => e.EventName == "report_summary");
        Assert.Equal(0, summary.AnomalyRecords);
        Assert.Single(Directory.GetFiles(directory.Path, "*.xlsx"));
        var text = new EDetection.Desktop.Services.ReportSummaryComposer().BuildClipboardText(new()
        {
            TotalFiles = 1,
            EvidenceNotes = summary.EvidenceNotes
        });
        Assert.Contains("未设阈值", text);
        Assert.Contains("采样不完整", text);
    }

    [Theory]
    [InlineData("387.702", false)]
    [InlineData("387.70201", true)]
    public async Task StrictDeviationDoesNotFlagEquality(string high, bool expected)
    {
        var events = await Detect($"time,Uab,Ubc,Uca\n0,380.1,{high},372.498");
        Assert.Equal(expected, events.Single(e => e.EventName == "report_summary").FullDetails!.Count > 0);
    }

    [Theory]
    [InlineData(9.18, 1)]
    [InlineData(11.22, 1)]
    [InlineData(11.21999, 0)]
    public void PeerComparisonIncludesExactTenPercent(double sample, int expected)
    {
        var (counts, _) = EDetection.Domain.FeederComparison.Compare([
            new() { [0] = 10.2 }, new() { [0] = 10.2 }, new() { [0] = sample }]);
        Assert.Equal(expected, counts[2]);
    }

    [Fact]
    public async Task NegativeMagnitudesCannotCompleteAnHourOrTriggerPt()
    {
        var events = await Detect("time,Uab,Ubc,Uca,Ia,Ib,Ic,有功功率\n0,-380,380,380,-4,5,6,-2");
        var summary = events.Single(e => e.EventName == "report_summary");
        Assert.Contains(summary.EvidenceNotes, note => note.Contains("完整率 0/24"));
        Assert.Contains(summary.EvidenceNotes, note => note.Contains("负有功 1"));
        Assert.DoesNotContain(summary.FullDetails!, d => d.IssueType!.Contains("电压"));
    }

    [Theory]
    [InlineData("1\0")]
    [InlineData("1\0:00")]
    [InlineData("24:00")]
    [InlineData("00:30")]
    public void CorruptHoursAreNeverCounted(string time) =>
        Assert.False(EDetection.Domain.HourlySeries.TryHour(time, out _));

    [Fact]
    public void DuplicateUpstreamAcrossFilesCannotBeResolvedByCasing()
    {
        var evidence = new EDetection.NativeCore.Detection.DailyEvidence();
        var hours = Enumerable.Range(0, 24).ToDictionary(h => h, _ => -1d);
        evidence.ObserveFeeder("2026-12-12", "F", hours, 0);
        evidence.ObserveFeeder("2026-12-12", "f", hours, 0);
        Assert.Contains(evidence.Complete(), note => note.Contains("重复回路"));
    }

    [Theory]
    [InlineData("9,10,11,5,6,7", false, "")]
    [InlineData("9000,10000,11000,5,6,7", true, "")]
    [InlineData("8999,10000,11000,5,6,7", true, "高压欠压")]
    [InlineData("10,10,11.1,5,6,7", false, "高压过压")]
    [InlineData("10,10,10,5,7.01,7", false, "高压过流")]
    [InlineData("0,0,0,1,1,1", false, "高压数据异常")]
    [InlineData("0,0,0,0,0,0", false, "")]
    [InlineData("10,,10,5,6,7", false, "高压数据异常")]
    [InlineData("1e308,10,10,5,6,7", false, "高压数据异常")]
    [InlineData("NaN,10,10,5,6,7", false, "高压数据异常")]
    [InlineData("10,10,10,5,-8,7", false, "高压数据异常")]
    public async Task FeederLimitsUseIndependentUnitsAndStrictBoundaries(string row, bool volts, string expected)
    {
        var profiles = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, EDetection.Domain.DeviceProfile>
        {
            ["高压|F"] = new(Limits: new(9, 11, 7, InputInVolts: volts)),
        });
        var events = await Detect("time,Uab\n0,380", FeederHeader + $"0,{row},0,0\n", profiles);
        var file = events.Single(e => e.EventName == "file_result" && e.SourceFile!.Contains("高压"));
        Assert.Equal(expected.Length == 0 ? "normal" : "anomaly", file.Status);
        var details = events.Single(e => e.EventName == "report_summary").FullDetails!;
        if (expected.Length == 0) Assert.Empty(details);
        else
        {
            var detail = Assert.Single(details);
            Assert.Equal("F", detail.Transformer);
            Assert.Equal(expected, detail.IssueType);
            if (volts) Assert.Equal(8999, detail.ReportValues["Uab"], 6);
        }
    }

    [Fact]
    public async Task FeederAppliesDefaultsWithoutOverwritingCircuitValues()
    {
        const string profile = """{":feeder-defaults":{"Limits":{"MinimumKv":9,"MaximumA":5}},"高压|F":{"Limits":{"MaximumA":10}}}""";
        var events = await Detect("time,Uab\n0,380", FeederHeader + "1,8,10,10,7,7,7,1,0\n", profile);
        var detail = Assert.Single(events.Single(e => e.EventName == "report_summary").FullDetails!);
        Assert.Equal("高压欠压", detail.IssueType);
    }

    [Fact]
    public async Task FeederDeviationAndDuplicateTimeAreHandledIndependently()
    {
        const string profile = """{"高压|F":{"Limits":{"VoltageDeviationPercent":5,"CurrentDeviationPercent":10}}}""";
        const string row = "1,10,10,12,5,5,10,1,0\n";
        var events = await Detect("time,Uab\n0,380", FeederHeader + row, profile);
        var details = events.Single(e => e.EventName == "report_summary").FullDetails!;
        Assert.Contains(details, x => x.IssueType == "高压电压不平衡");
        Assert.Contains(details, x => x.IssueType == "高压电流不平衡");
        var repeated = await Detect("time,Uab\n0,380", FeederHeader + row + row, profile);
        Assert.Empty(repeated.Single(e => e.EventName == "report_summary").FullDetails!);
    }

    [Fact]
    public async Task FeederReportsKeepCircuitsSeparateAndRejectAmbiguousNames()
    {
        var header = FeederHeader.TrimEnd() + "," + FeederHeader[5..].Replace("F-", "G-");
        const string row = "1,10,10,10,8,1,1,0,0,10,10,10,9,1,1,0,0\n";
        const string profiles = """{"高压|F":{"Limits":{"MaximumA":7}},"高压|G":{"Limits":{"MaximumA":8}}}""";
        var events = await Detect("time,Uab\n0,380", header + row, profiles);
        var summary = events.Single(e => e.EventName == "report_summary");
        Assert.Equal(2, summary.DeviceCount);
        Assert.Equal(["F", "G"], summary.FullDetails!.Select(d => d.Transformer).ToArray());
        var duplicate = await Detect("time,Uab\n0,380", header.Replace("G-", "F-") + row, profiles);
        Assert.Empty(duplicate.Single(e => e.EventName == "report_summary").FullDetails!);
    }

    [Fact]
    public async Task FeederWorkbookShowsCircuitAndConvertsKilovoltsToVolts()
    {
        using var directory = new TemporaryDirectory();
        var root = directory.Path;
        var path = Path.Combine(root, "devices.json");
        File.WriteAllText(path, """{"高压|F":{"Limits":{"MaximumKv":11}}}""");
        File.WriteAllText(Path.Combine(root, "高压_20261212.csv"), FeederHeader + "0,12,10,10,1,1,1,0,0\n");
        var events = new Events();
        var result = await new NativeDetectionBackendService().RunDetectionAsync(new DetectionRequest
        {
            InputDirectory = root,
            OutputDirectory = root,
            DeviceProfilePath = path,
            WriteReport = true,
        }, events, TestContext.Current.CancellationToken);
        Assert.Equal(0, result);
        using var archive = System.IO.Compression.ZipFile.OpenRead(Assert.Single(Directory.GetFiles(root, "*.xlsx")));
        using var stream = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
        var sheet = System.Xml.Linq.XDocument.Load(stream);
        var cells = sheet.Descendants().Where(e => e.Name.LocalName == "c")
            .ToDictionary(e => e.Attribute("r")!.Value, e => e.Value);
        Assert.Equal("F", cells["C2"]);
        Assert.Equal("高压过压", cells["H2"]);
        Assert.Equal("12000", cells["K2"]);
        Assert.Contains("11 kV", cells["I2"]);
        using var trend = archive.GetEntry("xl/worksheets/sheet7.xml")!.Open();
        var samples = System.Xml.Linq.XDocument.Load(trend).Descendants().Where(e => e.Name.LocalName == "c")
            .ToDictionary(e => e.Attribute("r")!.Value, e => e.Value);
        Assert.Equal("F", samples["B2"]);
        Assert.Equal("1", samples["E2"]);
        Assert.Equal("100", samples["G2"]);
        Assert.Equal("11", samples["K2"]);
        var summary = events.Single(e => e.EventName == "report_summary");
        Assert.Equal(1, summary.DeviceCount);
        Assert.Empty(summary.HighRiskDevices!);
        Assert.Equal("中", Assert.Single(summary.FullDetails!).Severity);
        Assert.Equal(summary.AnomalyRecords.ToString(), samples["F2"]);
    }

    [Fact]
    public async Task RejectInvertedFeederLimits()
    {
        var events = await Detect("time,Uab\n0,380",
            profiles: """{"高压|F":{"Limits":{"MinimumKv":11,"MaximumKv":9}}}""", expectedCode: 1);
        Assert.Equal("error", Assert.Single(events).EventName);
    }

    [Fact]
    public async Task RejectNonPositiveRatedVoltage()
    {
        var events = await Detect("time,Uab\n0,380", profiles: """{"高压|A":{"RatedVoltageKv":0}}""", expectedCode: 1);
        Assert.Equal("error", Assert.Single(events).EventName);
    }

    [Fact]
    public void FeederDiscoveryUsesRelativeFileAndCircuitAndSkipsBadHeaders()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            const string header = ",F-Uab,F-Ubc,F-Uca,F-Ia,F-Ib,F-Ic,F-有功功率,F-无功功率\n";
            foreach (var folder in new[] { "甲", "乙" })
            {
                var dir = root.CreateSubdirectory(folder);
                File.WriteAllText(Path.Combine(dir.FullName, "高压_20261212.csv"), header);
                File.WriteAllText(Path.Combine(dir.FullName, "高压_20261213.csv"), header);
                File.WriteAllText(Path.Combine(dir.FullName, "高压坏表.csv"), header.Replace("F-Ia", "D-Ia"));
            }
            var keys = EDetection.Desktop.Services.DeviceProfileStore.Discover(root.FullName);
            Assert.Equal(2, keys.Length);
            Assert.Contains("甲/高压|F", keys);
            Assert.Contains("乙/高压|F", keys);
        }
        finally
        {
            root.Delete(true);
        }
    }

    [Theory]
    [InlineData(23, false)]
    [InlineData(24, true)]
    [InlineData(25, false)]
    public async Task ZeroVoltageNeedsAllUniqueHours(int count, bool expected)
    {
        var high = ",F-Uab,F-Ubc,F-Uca,F-Ia,F-Ib,F-Ic,F-有功功率,F-无功功率\n" +
            string.Concat(Enumerable.Range(0, count).Select(h => $"{h % 24}时,0,0,0,0,0,0,0,0\n"));
        var summary = (await Detect("time,Uab\n0,380", high)).Single(e => e.EventName == "report_summary");
        Assert.Equal(expected, summary.EvidenceNotes.Any(n => n.Contains("24 个整点三组电压均为零")));
        Assert.Empty(summary.FullDetails!);
    }

    [Fact]
    public void CountOnlyHoursWithThreeSimultaneousPeers()
    {
        var (outliers, hours) = EDetection.Domain.FeederComparison.Compare([
            new() { [0] = 10, [1] = 10, [2] = 10 },
            new() { [0] = 10, [1] = 10, [2] = double.NaN },
            new() { [0] = 12, [2] = 12, [3] = 12 },
        ]);
        Assert.Equal(1, hours);
        Assert.Equal([0, 0, 1], outliers);
    }

    [Fact]
    public async Task CoreCoverageExcludesDuplicateHoursAndMissingCells()
    {
        var summary = (await Detect("time,Uab,Ubc,Uca,Ia,Ib,Ic,有功功率\n0,380,380,380,1,1,1,0\n" +
            "1,380,380,380,1,1,1,0\n1,380,380,380,1,1,1,0\n2,380,380,380,1,1,,0"))
            .Single(e => e.EventName == "report_summary");
        Assert.Contains(summary.EvidenceNotes, n => n.Contains("完整率 1/24"));
        Assert.DoesNotContain(summary.EvidenceNotes, n => n.Contains("对照日"));
    }

    [Fact]
    public async Task FourReportsUseFullSeriesWithoutChangingFormalCounts()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            for (var day = 9; day <= 12; day++)
            {
                File.WriteAllText(Path.Combine(root.FullName, $"A_202612{day:00}.csv"),
                    "time,Ia,有功功率\n" + string.Concat(Enumerable.Range(0, 24)
                        .Select(h => $"{h},{h + 2},{(h == 8 || (day == 12 && h == 9) ? -5 : h + 1)}\n")),
                    System.Text.Encoding.UTF8);
            }
            var events = new Events();
            var code = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest { InputDirectory = root.FullName, WriteReport = false },
                events, TestContext.Current.CancellationToken);
            Assert.Equal(0, code);
            var summary = events.Single(e => e.EventName == "report_summary");
            Assert.Contains(summary.EvidenceNotes, n => n.Contains("3 个完整日") && n.Contains("1 个此前未出现"));
            Assert.Equal(5, summary.FullDetails!.Count(d => d.IssueType == "反向有功功率"));
        }
        finally { root.Delete(true); }
    }
}
