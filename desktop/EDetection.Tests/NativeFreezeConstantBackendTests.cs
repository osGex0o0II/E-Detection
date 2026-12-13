using System.Text;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class NativeFreezeConstantBackendTests
{
    [Fact]
    public async Task DefaultConfigReportsThreePhaseLineVoltageConstantRows()
    {
        var directory = CreateDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "constant.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic\n"
                + "0,380,380,380,10,11,12\n"
                + "1,380,380,380,11,12,13\n"
                + "2,380,380,380,12,13,14\n",
                Encoding.UTF8);

            var events = await RunAsync(directory);

            var result = Assert.Single(events, e => e.EventName == "file_result");
            Assert.Equal("anomaly", result.Status);
            Assert.Contains("数据恒定", result.AnomalyTypes, StringComparison.Ordinal);
            Assert.DoesNotContain("数据冻结", result.AnomalyTypes, StringComparison.Ordinal);
            Assert.Equal(1, result.AnomalyCount);

            var summary = Assert.Single(events, e => e.EventName == "report_summary");
            var detail = Assert.Single(summary.DetailPreview!);
            Assert.Contains("数据恒定", detail.IssueType, StringComparison.Ordinal);
            Assert.Equal(["Uab", "Ubc", "Uca"], detail.ConstantColumns);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task PhaseVoltageAliasesAreNotTreatedAsLineVoltage()
    {
        var directory = CreateDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "phase.csv"),
                "time,Ua,Ub,Uc,Ia,Ib,Ic\n"
                + "0,220,220,220,10,11,12\n"
                + "1,220,220,220,11,12,13\n"
                + "2,220,220,220,12,13,14\n",
                Encoding.UTF8);

            var events = await RunAsync(directory);

            var result = Assert.Single(events, e => e.EventName == "file_result");
            Assert.Equal("normal", result.Status);
            Assert.DoesNotContain("数据恒定", result.AnomalyTypes, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task AuxiliaryOnlyConstantKeepsTheHistoricalPureRowSkip()
    {
        var directory = CreateDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "aux.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic,无功功率\n"
                + "0,380,381,382,10,11,12,5\n"
                + "1,380,382,381,11,12,13,5\n"
                + "2,381,382,380,12,13,14,5\n",
                Encoding.UTF8);
            var configPath = Path.Combine(directory, "config.json");
            File.WriteAllText(configPath, "{\"FREEZE_CONSTANT_SCOPE\": 2}", Encoding.UTF8);

            var events = await RunAsync(directory, configPath);

            var result = Assert.Single(events, e => e.EventName == "file_result");
            Assert.Equal("normal", result.Status);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task CompactDetailDropsRepeatedGenericLabels()
    {
        var directory = CreateDirectory();
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "overload.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic\n0,380,380,380,1500,1500,10\n",
                Encoding.UTF8);

            var events = await RunAsync(directory);

            var summary = Assert.Single(events, e => e.EventName == "report_summary");
            var detail = Assert.Single(summary.DetailPreview!);
            Assert.Equal("电流过大", detail.IssueType);
            Assert.Equal("电流过大", detail.IssueDetail);
            Assert.Equal("电流过大", detail.IssueText);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static async Task<List<DetectionBackendEvent>> RunAsync(
        string directory,
        string? configPath = null)
    {
        var events = new List<DetectionBackendEvent>();
        var exitCode = await new NativeDetectionBackendService().RunDetectionAsync(
            new DetectionRequest
            {
                InputDirectory = directory,
                ConfigPath = configPath,
                WriteReport = false,
            },
            new ImmediateProgress(events),
            TestContext.Current.CancellationToken);
        Assert.Equal(0, exitCode);
        return events;
    }

    private static string CreateDirectory()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "e-detection-freeze-backend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private sealed class ImmediateProgress(List<DetectionBackendEvent> events)
        : IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => events.Add(value);
    }
}
