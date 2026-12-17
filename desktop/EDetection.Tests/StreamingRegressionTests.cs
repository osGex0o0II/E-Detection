using System.Globalization;
using System.Text;
using System.Xml.Linq;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class StreamingRegressionTests
{
    private sealed class Events : List<DetectionBackendEvent>, IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => Add(value);
    }

    [Theory]
    [InlineData(32766)]
    [InlineData(32767)]
    [InlineData(32768)]
    [InlineData(98305)]
    public void BufferedLineBreaksMatchTextReader(int length)
    {
        var input = new string('x', length) + "\r\n\r\nsecond\n\nthird\rfourth\r\nlast";
        using var expected = new StringReader(input);
        using var actual = new StringReader(input);
        foreach (var line in TelemetryCsv.PhysicalLines(actual, true, CancellationToken.None))
            Assert.Equal(expected.ReadLine(), line.ToString());
        Assert.Null(expected.ReadLine());
    }

    [Fact]
    public void LargeQuotedRecordsSpanBlocksAndPreserveEscapes()
    {
        var path = Path.GetTempFileName();
        try
        {
            var text = new string('测', 360000);
            File.WriteAllText(path, $"time,Uab,note\r\n1,381,\"{text}\r\nx,\"\"x\"\"\"\r\n2,382,last\r\n");
            var result = TelemetryCsv.ReadCsv(path, CancellationToken.None, lines =>
            {
                var rows = new List<string>();
                while (lines.MoveNext()) rows.Add(lines.Current.ToString());
                return rows;
            });
            Assert.Equal(3, result.Count);
            Assert.Equal(text + "\nx,\"x\"", TelemetryCsv.SplitCsvLine(result[1])[2]);
            Assert.Equal("2,382,last", result[2]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task WideUtf8FeederHeaderCanSplitACharacterAtTheProbeBoundary()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(root.FullName, "高压_20260712.csv");
            string[] columns = ["Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "有功功率", "无功功率"];
            var ids = Enumerable.Range(1, 96).Select(i => $"F{i}").ToArray();
            var header = "时间," + string.Join(',', ids.SelectMany(id => columns.Select(c => $"{id}-{c}")));
            Assert.False(System.Text.Unicode.Utf8.IsValid(Encoding.UTF8.GetBytes(header).AsSpan(0, 4096)));
            File.WriteAllText(path, header + "\n0" + string.Concat(Enumerable.Repeat(",0,0,0,12,13,14,15,16", ids.Length)));
            Assert.Equal(ids, FeederReportReader.Discover(path));
            var events = new Events();
            var request = new DetectionRequest { InputDirectory = root.FullName, WriteReport = false };
            var backend = new NativeDetectionBackendService();
            Assert.Equal(0, await backend.RunDetectionAsync(request, events, CancellationToken.None));
            var result = Assert.Single(events, e => e.EventName == "file_result");
            Assert.Equal(96, result.AnomalyCount);
            File.AppendAllText(path, "\n0" + string.Concat(Enumerable.Repeat(",0,0,0,12,13,14,15,16", ids.Length)));
            events.Clear();
            await backend.RunDetectionAsync(request, events, CancellationToken.None);
            Assert.Equal("skipped", Assert.Single(events, e => e.EventName == "file_result").Status);
            Assert.DoesNotContain(events, e => e.FullDetails?.Count > 0);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task QuotedMultilineDataAndFooterSurviveFullDayRead()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            const string header = "time,A-Uab,A-Ubc,A-Uca,A-Ia,A-Ib,A-Ic,A-有功功率,A-无功功率\n";
            var path = Path.Combine(root.FullName, "高压_20260712.csv");
            var text = header + string.Concat(Enumerable.Range(0, 24).Select(hour =>
                $"\"{hour}:00\",10,10,10,5,5,5,20,\"ignored,\n\"\"text\"\"\"\n"));
            File.WriteAllText(path, text + "合计,999\n");
            var events = new Events();
            var request = new DetectionRequest { InputDirectory = root.FullName, WriteReport = false };
            var service = new NativeDetectionBackendService();
            Assert.Equal(0, await service.RunDetectionAsync(request, events, CancellationToken.None));
            Assert.Equal("normal", Assert.Single(events, e => e.EventName == "file_result").Status);
            File.AppendAllText(path, "0,0,0,0,1,1,1,1,1\n");
            events.Clear();
            await service.RunDetectionAsync(request, events, CancellationToken.None);
            Assert.Equal("skipped", Assert.Single(events, e => e.EventName == "file_result").Status);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void LateEncodingFallbackRestartsFromHeaderWithoutDuplicatingSamples()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var path = Path.GetTempFileName();
        try
        {
            var text = "time,Uab,note\n" + string.Concat(Enumerable.Repeat("0,380,ok\n", 900)) + "1,310,电压";
            File.WriteAllText(path, text, Encoding.GetEncoding(936));
            var rows = TelemetryCsv.ReadCsv(path, CancellationToken.None, lines =>
            {
                var result = new List<string>();
                while (lines.MoveNext()) result.Add(lines.Current.ToString());
                return result;
            });
            Assert.Equal(902, rows.Count);
            Assert.Equal("1,310,电压", rows[^1]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void EarlyRejectionStillValidatesRemainingQuotesAndHonorsCancellation()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "time,Uab\n0,380,extra\n1,\"unterminated\n");
            Assert.Throws<InvalidDataException>(() => TelemetryCsv.ReadCsv(path, CancellationToken.None, lines => lines.MoveNext()));
            using var stop = new CancellationTokenSource();
            Assert.ThrowsAny<OperationCanceledException>(() => TelemetryCsv.ReadCsv(path, stop.Token, lines =>
            {
                Assert.True(lines.MoveNext());
                stop.Cancel();
                return false;
            }));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void NumericCellsRemainInvariantAndTextCannotBecomeAFormula()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("fr-FR");
            var xml = ExcelReportWriter.BuildWorksheetXml(
                [new object?[] { "a", "b" }, new object?[] { 12.5, 1.25m, null, "=1+2 & <>" }],
                CancellationToken.None, autoFilter: true);
            XNamespace ns = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            var sheet = XDocument.Parse(xml);
            Assert.Equal(["12.5", "1.25"], sheet.Descendants(ns + "v").Select(v => v.Value));
            Assert.Equal("=1+2 & <>", sheet.Descendants(ns + "t").Last().Value);
            Assert.Empty(sheet.Descendants(ns + "f"));
            Assert.Equal("A1:D2", sheet.Descendants(ns + "autoFilter").Single().Attribute("ref")?.Value);
        }
        finally { CultureInfo.CurrentCulture = previous; }
    }
}
