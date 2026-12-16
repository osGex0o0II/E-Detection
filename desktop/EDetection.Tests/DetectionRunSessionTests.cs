using EDetection.Desktop.Services;
using EDetection.Domain;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class DetectionRunSessionTests
{
    private sealed class Backend(Func<IProgress<DetectionBackendEvent>, int> run) : IDetectionBackendService
    {
        public Task<int> RunDetectionAsync(DetectionRequest request, IProgress<DetectionBackendEvent> progress,
            CancellationToken cancellationToken) => Task.FromResult(run(progress));
    }

    private static readonly DetectionRequest Request = new() { InputDirectory = "." };

    [Fact]
    public async Task FailureOverridesPrematureCompletionAndLateEventsAreIgnored()
    {
        var received = new List<string>();
        IProgress<DetectionBackendEvent>? stale = null;
        var backend = new Backend(progress =>
        {
            stale = progress;
            progress.Report(new() { EventName = "run_completed" });
            progress.Report(new() { EventName = "error" });
            progress.Report(new() { EventName = "report_written" });
            return 1;
        });
        var result = await DetectionRunSession.ExecuteAsync(backend, Request, e => received.Add(e.EventName),
            TestContext.Current.CancellationToken);
        stale!.Report(new() { EventName = "run_completed" });
        Assert.Equal(DetectionRunStatus.Failed, result.Status);
        Assert.Equal(["error"], received);
    }

    [Fact]
    public async Task SuccessRequiresExactlyOneDeliveredCompletionAfterAllProgress()
    {
        var received = new List<int>();
        var backend = new Backend(progress =>
        {
            for (var i = 0; i < 200; i++)
                progress.Report(new() { EventName = "file_result", ProcessedFiles = i });
            progress.Report(new() { EventName = "run_completed", ProcessedFiles = 200 });
            progress.Report(new() { EventName = "run_completed", ProcessedFiles = 201 });
            return 0;
        });
        var result = await DetectionRunSession.ExecuteAsync(backend, Request, e => received.Add(e.ProcessedFiles!.Value),
            TestContext.Current.CancellationToken);
        Assert.Equal(DetectionRunStatus.Completed, result.Status);
        Assert.Equal(Enumerable.Range(0, 201), received);
        await Assert.ThrowsAsync<InvalidDataException>(() => DetectionRunSession.ExecuteAsync(
            new Backend(_ => 0), Request, _ => { }, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task CancellationDrainsProgressButCannotPublishCompletion()
    {
        using var source = new CancellationTokenSource();
        var received = new List<string>();
        var result = await DetectionRunSession.ExecuteAsync(new Backend(progress =>
        {
            progress.Report(new() { EventName = "file_result" });
            progress.Report(new() { EventName = "run_completed" });
            source.Cancel();
            throw new OperationCanceledException(source.Token);
        }), Request, e => received.Add(e.EventName), source.Token);
        Assert.Equal(DetectionRunStatus.Cancelled, result.Status);
        Assert.Equal(["file_result"], received);
    }

    [Fact]
    public void AReviewNotificationDoesNotDiagnoseFaultOrHideCountsBehindSkippedFiles()
    {
        var service = new RunEventService();
        var state = new EDetection.Desktop.Models.RunEventState(3, 3, 1, 7, 2, 100, 0, 1, 0, 0, 0, 2);
        var result = service.BuildRunCompletedNotification(state, null);
        Assert.DoesNotContain("故障", result.Title);
        Assert.Contains("异常 7 条", result.Message);
        Assert.Contains("跳过 2 个", result.Message);
    }
}
