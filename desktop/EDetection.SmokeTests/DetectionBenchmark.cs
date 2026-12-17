using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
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

    public static async Task RunIoAsync(string scenario)
    {
        var root = Directory.CreateTempSubdirectory("ed-io-");
        try
        {
            var files = scenario == "feeders" ? 16 : 1;
            if (scenario == "feeders")
            {
                string[] suffixes = ["Uab", "Ubc", "Uca", "Ia", "Ib", "Ic", "有功功率", "无功功率"];
                var header = "时间," + string.Join(',', Enumerable.Range(1, 96).SelectMany(i => suffixes.Select(s => $"F{i}-{s}")));
                var row = string.Concat(Enumerable.Repeat(",10,10.1,10.2,12,13,14,15,16", 96));
                for (var i = 0; i < files; i++)
                {
                    using var writer = new StreamWriter(Path.Combine(root.FullName, $"高压{i}_20260712.csv"), false, System.Text.Encoding.UTF8);
                    writer.WriteLine(header);
                    for (var hour = 0; hour < 24; hour++)
                        writer.WriteLine(hour + (hour == 7 ? row.Replace(",10,10.1,10.2,", ",0,0,0,") : row));
                }
            }
            else
            {
                using var writer = File.CreateText(Path.Combine(root.FullName, "20260712_1TM1.csv"));
                writer.WriteLine("时间,Uab,Ubc,Uca,Ia,Ib,Ic,备注");
                var padding = scenario == "large" ? new string('x', 2048) : "";
                var rows = scenario == "large" ? 24000 : 8192;
                for (var i = 0; i < rows; i++)
                {
                    var v = (scenario == "large" ? 380 : 320) + i % 5;
                    writer.WriteLine($"{i},{v},{v},{v},{i % 10 + 1},12,13,{padding}");
                }
            }
            await MeasureAsync(root.FullName, files, scenario == "excel", runs: 7);
        }
        finally { root.Delete(true); }
    }

    public static async Task MeasureAsync(string directory, int? expectedFiles = null, bool export = false, int runs = 15)
    {
        var request = new DetectionRequest { InputDirectory = Path.GetFullPath(directory), WriteReport = export };
        var times = new List<double>();
        var allocations = new List<long>();
        var writes = new List<double>();
        var fileCount = 0;
        var skipped = 0;
        var sizes = new List<long>();
        string? baseline = null;
        for (var run = -3; run < runs; run++)
        {
            var events = new List<DetectionBackendEvent>();
            long summaryAt = 0, writtenAt = 0;
            var progress = new SynchronousProgress<DetectionBackendEvent>(e =>
            {
                if (e.EventName == "report_summary") summaryAt = Stopwatch.GetTimestamp();
                if (e.EventName == "report_written") writtenAt = Stopwatch.GetTimestamp();
                events.Add(e);
            });
            var start = Stopwatch.GetTimestamp();
            var allocated = GC.GetTotalAllocatedBytes(true);
            var result = await new NativeDetectionBackendService().RunDetectionAsync(request,
                progress, CancellationToken.None);
            var bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (result != 0) throw new InvalidOperationException("Benchmark detection failed.");
            var summary = events.Single(e => e.EventName == "report_summary");
            fileCount = events.Count(e => e.EventName == "file_result");
            skipped = events.Count(e => e.EventName == "file_result" && e.Status == "skipped");
            if (fileCount == 0 || (expectedFiles != null && (fileCount != expectedFiles || skipped != 0)))
                throw new InvalidOperationException($"Unexpected file count: {fileCount}, skipped: {skipped}. {events.FirstOrDefault(e => e.Status == "skipped")?.Message}");
            string? sheetHash = null;
            if (export)
            {
                var path = events.Single(e => e.EventName == "run_completed").ReportPath ?? throw new InvalidDataException("Missing workbook");
                if (summaryAt == 0 || writtenAt < summaryAt) throw new InvalidDataException("Missing report timing events");
                if (run >= 0)
                {
                    writes.Add(Stopwatch.GetElapsedTime(summaryAt, writtenAt).TotalMilliseconds);
                    sizes.Add(new FileInfo(path).Length);
                }
                using var archive = ZipFile.OpenRead(path);
                using var sheet = archive.GetEntry("xl/worksheets/sheet2.xml")!.Open();
                sheetHash = Convert.ToHexString(SHA256.HashData(sheet));
            }
            var data = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
            {
                Files = events.Where(e => e.EventName == "file_result").Select(e => new { e.RelativePath, e.Status, e.AnomalyCount, e.AnomalyTypes, e.Message }),
                summary.FullDetails,
                summary.EvidenceNotes
            });
            var digest = Convert.ToHexString(SHA256.HashData(data));
            if (sheetHash != null) digest += " sheet_sha256=" + sheetHash;
            baseline ??= digest;
            if (baseline != digest) throw new InvalidOperationException("Detection output changed between iterations.");
            if (run < 0) continue;
            times.Add(elapsed.TotalMilliseconds);
            allocations.Add(bytes);
        }
        if (export) Console.Write($"write_ms={writes.Order().ElementAt(writes.Count / 2):F2} workbook_bytes={sizes.Order().ElementAt(sizes.Count / 2)} ");
        Console.WriteLine($"files={fileCount} skipped={skipped} runs={times.Count} median_ms={times.Order().ElementAt(times.Count / 2):F2} " +
            $"max_ms={times.Max():F2} median_allocated_bytes={allocations.Order().ElementAt(times.Count / 2)} sha256={baseline}");
    }
}
