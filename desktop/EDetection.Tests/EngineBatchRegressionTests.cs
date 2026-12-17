using EDetection.NativeCore.Detection;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class EngineBatchRegressionTests
{
    [Fact]
    public void ReusedRowMatchesCsvParserAcrossMixedWidthsAndQuoting()
    {
        var row = new TelemetryRow(4);
        foreach (var line in new[] { "0, 9 ,\t3 ,", "1,\"1,2\",\"a\"\"b\",4", "2,,\0,约", "3,\"a\nb\",,",
            "4,5", "5,6,7,8,9,10", "6,,, ", ",,,", "" })
        {
            var expected = TelemetryCsv.SplitCsvLine(line);
            row.Parse(line);
            Assert.Equal(expected.Count, row.Count);
            for (var i = 0; i < Math.Min(row.Count, 4); i++)
                Assert.Equal(expected[i], row[i].ToString());
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(24)]
    [InlineData(257)]
    public void RollingDetectorsMatchExplicitWindows(int threshold)
    {
        var random = new Random(42);
        double?[] samples = Enumerable.Range(0, 256).Select(_ => random.Next(5) switch
        {
            0 => (double?)null,
            1 => 0d,
            2 => 380.125,
            _ => 380d
        }).ToArray();
        var rows = samples.Select(value =>
        {
            var core = new Dictionary<string, double>();
            var aux = new Dictionary<string, double>();
            if (value.HasValue)
            {
                core["Uab"] = core["Ubc"] = aux["无功功率"] = value.Value;
            }
            return new FreezeDetectionRow(core, aux);
        }).ToArray();
        const double limit = 0.125;
        var options = new DetectionRuleOptions(FreezeCountThreshold: threshold, FreezeStdThreshold: limit,
            FreezeConstantScope: FreezeRowDetector.ConstantScopeAuxiliary);
        var frozen = FreezeRowDetector.DetectDetailed(rows, options, CancellationToken.None);
        var auxiliary = FreezeRowDetector.DetectDetailed(rows.Select(r => r with { CoreValues = new Dictionary<string, double>() }).ToArray(),
            options, CancellationToken.None);
        var count = Math.Max(threshold, 1);
        for (var end = 0; end < samples.Length; end++)
        {
            var start = end - count + 1;
            var freeze = start >= 0;
            var constant = start >= 0;
            for (var i = Math.Max(0, start); i <= end; i++)
            {
                var missing = i == 0 || samples[i] == null || samples[i - 1] == null;
                var flat = !missing && Math.Abs(samples[i]!.Value - samples[i - 1]!.Value) < limit;
                freeze &= missing || flat;
                constant &= samples[i] != null && (i == start || flat);
            }
            Assert.Equal(freeze, frozen[end].Labels.Contains("数据冻结"));
            Assert.Equal(constant, auxiliary[end].ConstantColumns.Contains("无功功率"));
        }
    }

    private sealed class Observer(Action<DetectionBackendEvent> callback) : IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => callback(value);
    }

    [Fact]
    public async Task CancelledBatchCanRestartWithoutLeakingRowsOrReorderingResults()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var files = Enumerable.Range(10, 17).Select(i => $"20260712_1TM{i}.csv").ToArray();
            foreach (var file in files.Reverse())
                File.WriteAllText(Path.Combine(root.FullName, file), "时间,Uab,Ubc,Uca\n0,380,381,382\n1,\"381\",382,383\n合计,0\n");
            File.AppendAllText(Path.Combine(root.FullName, files[7]), "2,0,1,2,3,4\n");
            var service = new NativeDetectionBackendService();
            var request = new DetectionRequest { InputDirectory = root.FullName, WriteReport = false };
            using var stop = new CancellationTokenSource();
            var events = new List<DetectionBackendEvent>();
            var progress = new Observer(e =>
            {
                events.Add(e);
                if (e.EventName == "file_progress" && e.ProcessedFiles == 3) stop.Cancel();
            });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RunDetectionAsync(request, progress, stop.Token));
            Assert.DoesNotContain(events, e => e.EventName == "run_completed");
            Assert.Equal(files.Take(3), events.Where(e => e.EventName == "file_result").Select(e => e.SourceFile));
            events.Clear();
            var code = await service.RunDetectionAsync(request, new Observer(events.Add), CancellationToken.None);
            Assert.Equal(0, code);
            var results = events.Where(e => e.EventName == "file_result").ToArray();
            Assert.Equal(files, results.Select(e => e.SourceFile));
            var skipped = Assert.Single(results, e => e.Status == "skipped");
            Assert.Equal(files[7], skipped.SourceFile);
            Assert.Contains("数据列数 6", skipped.Message);
        }
        finally { root.Delete(true); }
    }
}
