using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class InputDirectoryMonitorTests
{
    [Fact]
    public void CheckAllReportsAtStartEvenWhenOneIsReadable()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(root.FullName, "ready.csv"), "time,Uab");
            var path = Path.Combine(root.FullName, "copy.csv");
            var service = new DesktopDiagnosticsService();
            var request = new EDetection.Desktop.Models.DesktopDiagnosticsRequest(root.FullName, "", "", false);
            using (File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var issues = service.ValidateRunInputs(request, false);
                Assert.Contains(issues, issue => issue.Contains("copy.csv"));
                Assert.Contains("写入", DesktopDiagnosticsService.BuildBlockStartAction(issues));
            }
            Assert.DoesNotContain(service.ValidateRunInputs(request, false), issue => issue.Contains("copy.csv"));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task MovingDirectoryInAndOutRefreshesReadiness()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var input = root.CreateSubdirectory("input");
            var incoming = root.CreateSubdirectory("incoming");
            File.WriteAllText(Path.Combine(incoming.FullName, "report.CSV"), "time,Uab");
            var destination = Path.Combine(input.FullName, "nested");
            var changes = System.Threading.Channels.Channel.CreateUnbounded<bool>();
            using var monitor = new InputDirectoryMonitor(input.FullName,
                () => changes.Writer.TryWrite(DesktopDiagnosticsService.IsInputReady(input.FullName)));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            Assert.False(await changes.Reader.ReadAsync(timeout.Token));
            Directory.Move(incoming.FullName, destination);
            while (!await changes.Reader.ReadAsync(timeout.Token)) { }
            Directory.Move(destination, incoming.FullName);
            while (await changes.Reader.ReadAsync(timeout.Token)) { }
            Assert.False(DesktopDiagnosticsService.IsInputReady(input.FullName));
        }
        finally { root.Delete(true); }
    }
}
