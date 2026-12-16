using System.Threading.Channels;
using EDetection.Domain;
using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Desktop.Services;

/// <summary>One ordered stream per run. Only deliver completion after the worker confirms success.</summary>
public static class DetectionRunSession
{
    private sealed class Sink(ChannelWriter<DetectionBackendEvent> writer) : IProgress<DetectionBackendEvent>
    {
        public void Report(DetectionBackendEvent value) => writer.TryWrite(value);
    }

    public static async Task<DetectionRunOutcome> ExecuteAsync(
        IDetectionBackendService backend,
        DetectionRequest request,
        Action<DetectionBackendEvent> apply,
        CancellationToken token)
    {
        var queue = Channel.CreateUnbounded<DetectionBackendEvent>(new() { SingleReader = true });
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        async Task<int> ProduceAsync()
        {
            try
            {
                return await DetectionExecutionService.RunAsync(backend, request,
                    new Sink(queue.Writer), lifetime.Token).ConfigureAwait(false);
            }
            finally
            {
                queue.Writer.TryComplete();
            }
        }

        var worker = ProduceAsync();
        DetectionBackendEvent? completion = null;
        var failed = false;
        var pending = 0;
        try
        {
            await foreach (var evt in queue.Reader.ReadAllAsync())
            {
                if (evt.EventName == "run_completed")
                {
                    completion ??= evt;
                    continue;
                }
                if (failed || (completion is not null && evt.EventName != "error")) continue;
                failed = evt.EventName == "error";
                apply(evt);
                if (++pending == 64)
                {
                    pending = 0;
                    await Task.Yield();
                }
            }
        }
        catch
        {
            lifetime.Cancel();
            await ((Task)worker).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            throw;
        }

        int exitCode;
        try
        {
            exitCode = await worker;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return new(DetectionRunStatus.Cancelled, 0);
        }

        if (failed || exitCode != 0)
        {
            return new(DetectionRunStatus.Failed, exitCode == 0 ? 1 : exitCode);
        }
        if (completion is null)
        {
            throw new InvalidDataException("检测引擎未返回完成结果。");
        }
        apply(completion);
        return new(DetectionRunStatus.Completed, 0);
    }
}
