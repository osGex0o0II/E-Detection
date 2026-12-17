using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

internal static class DetectionBenchmark
{
    public static async Task RunSuiteAsync()
    {
        foreach (var (files, rows) in new[] { (512, 96), (4, 14400) })
        {
            var root = Directory.CreateTempSubdirectory("ed-bench-");
            try
            {
                for (var i = 1; i <= files; i++)
                {
                    using var writer = File.CreateText(Path.Combine(root.FullName, $"20260712_1TM{i}.csv"));
                    writer.WriteLine("时间,Uab,Ubc,Uca,Ia,Ib,Ic,有功功率,无功功率,功率因数,C相温度,备注");
                    for (var j = 0; j < rows; j++)
                    {
                        var v = 380 + (i + j) % 5;
                        var a = 40 + j % 8;
                        var first = j % 97 == 0 ? 320 : v;
                        writer.WriteLine($"{j},{first},{v},{v + 1},{a},{a + 1},{a},22,6,0.96,38,ok");
                    }
                    writer.WriteLine("最大值,999");
                }
                Console.Write($"rows_per_file={rows} ");
                await MeasureAsync(root.FullName, files);
            }
            finally { root.Delete(true); }
        }
    }

    public static async Task MeasureAsync(string directory, int? expectedFiles = null)
    {
        var request = new DetectionRequest { InputDirectory = Path.GetFullPath(directory), WriteReport = false };
        var times = new List<double>();
        var allocations = new List<long>();
        var fileCount = 0;
        var skipped = 0;
        string? baseline = null;
        for (var run = -3; run < 15; run++)
        {
            var events = new List<DetectionBackendEvent>();
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var allocated = GC.GetTotalAllocatedBytes(true);
            var result = await new NativeDetectionBackendService().RunDetectionAsync(request,
                new SynchronousProgress<DetectionBackendEvent>(events.Add), CancellationToken.None);
            var bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start);
            if (result != 0) throw new InvalidOperationException("Benchmark detection failed.");
            var summary = events.Single(e => e.EventName == "report_summary");
            fileCount = events.Count(e => e.EventName == "file_result");
            skipped = events.Count(e => e.EventName == "file_result" && e.Status == "skipped");
            if (fileCount == 0 || (expectedFiles != null && (fileCount != expectedFiles || skipped != 0)))
                throw new InvalidOperationException($"Unexpected file count: {fileCount}, skipped: {skipped}");
            var data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
            {
                Files = events.Where(e => e.EventName == "file_result").Select(e => new { e.RelativePath, e.Status, e.AnomalyCount, e.AnomalyTypes, e.Message }),
                summary.FullDetails,
                summary.EvidenceNotes
            });
            var digest = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
            baseline ??= digest;
            if (baseline != digest) throw new InvalidOperationException("Detection output changed between iterations.");
            if (run < 0) continue;
            times.Add(elapsed.TotalMilliseconds);
            allocations.Add(bytes);
        }
        Console.WriteLine($"files={fileCount} skipped={skipped} runs={times.Count} median_ms={times.Order().ElementAt(times.Count / 2):F2} " +
            $"max_ms={times.Max():F2} median_allocated_bytes={allocations.Order().ElementAt(times.Count / 2)} sha256={baseline}");
    }
}
