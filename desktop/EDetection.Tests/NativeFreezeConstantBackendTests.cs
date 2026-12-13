using System.Text;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class NativeFreezeConstantBackendTests
{
    [Fact]
    public async Task DefaultConfigReportsVoltageConstantRows()
    {
        var directory = Path.Combine(
            Path.GetTempPath(),
            "e-detection-freeze-backend-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "constant.csv"),
                "time,Uab,Ubc,Uca,Ia,Ib,Ic\n"
                + "0,380,380,381,10,11,12\n"
                + "1,380,381,380,11,12,13\n"
                + "2,380,382,382,12,13,14\n",
                Encoding.UTF8);

            var events = new List<DetectionBackendEvent>();
            var exitCode = await new NativeDetectionBackendService().RunDetectionAsync(
                new DetectionRequest
                {
                    InputDirectory = directory,
                    WriteReport = false,
                },
                new ImmediateProgress(events),
                TestContext.Current.CancellationToken);

            Assert.Equal(0, exitCode);
            var result = Assert.Single(events, e => e.EventName == "file_result");
            Assert.Equal("anomaly", result.Status);
            Assert.Contains("数据恒定", result.AnomalyTypes, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class ImmediateProgress(List<DetectionBackendEvent> events)
        : IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => events.Add(value);
    }
}
