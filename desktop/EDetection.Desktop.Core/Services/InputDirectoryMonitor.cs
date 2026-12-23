using System.Threading.Channels;

namespace EDetection.Desktop.Services;

// Events are hints. Only a fresh scan can decide whether any CSV remains.
public sealed class InputDirectoryMonitor : IDisposable
{
    private readonly Channel<bool> _changes = Channel.CreateBounded<bool>(1);
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _worker;
    private int _restart;
    private int _disposed;

    public InputDirectoryMonitor(string path, Action refresh)
    {
        _worker = Task.Run(() => WatchAsync(path, refresh, _stop.Token));
    }

    private void Changed(object sender, FileSystemEventArgs args) => _changes.Writer.TryWrite(true);

    private void Restart(object sender, EventArgs args)
    {
        Interlocked.Exchange(ref _restart, 1);
        _changes.Writer.TryWrite(true);
    }

    private FileSystemWatcher? TryWatch(string path, bool parent = false)
    {
        FileSystemWatcher? next = null;
        try
        {
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            if (parent)
            {
                // A Windows watch follows the original directory handle after a rename.
                // Observe its name in the parent to rebind to the configured path.
                var directory = Path.GetDirectoryName(root);
                if (directory == null || !Directory.Exists(directory)) return null;
                next = new FileSystemWatcher(directory, Path.GetFileName(root))
                {
                    NotifyFilter = NotifyFilters.DirectoryName
                };
                next.Created += Restart;
                next.Deleted += Restart;
                next.Renamed += Restart;
            }
            else
            {
                if (!Directory.Exists(root)) return null;
                next = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                        NotifyFilters.LastWrite | NotifyFilters.Size
                };
                next.Created += Changed;
                next.Deleted += Changed;
                next.Renamed += Changed;
                next.Changed += Changed;
            }
            next.Error += Restart;
            next.EnableRaisingEvents = true;
            return next;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or NotSupportedException)
        {
            next?.Dispose();
            return null;
        }
    }

    private async Task WatchAsync(string path, Action refresh, CancellationToken token)
    {
        FileSystemWatcher? watcher = null;
        FileSystemWatcher? parent = null;
        try
        {
            while (!token.IsCancellationRequested)
            {
                parent ??= TryWatch(path, parent: true);
                watcher ??= TryWatch(path);
                token.ThrowIfCancellationRequested();
                refresh();
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(token);
                wait.CancelAfter(watcher == null ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(2));
                try
                {
                    await _changes.Reader.ReadAsync(wait.Token);
                    // Bound the delay even during a continuous stream of writes.
                    for (var i = 0; i < 5; i++)
                    {
                        await Task.Delay(300, token);
                        if (!_changes.Reader.TryRead(out _)) break;
                    }
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    Interlocked.Exchange(ref _restart, 1);
                }
                if (Interlocked.Exchange(ref _restart, 0) != 0 || !Directory.Exists(path))
                {
                    watcher?.Dispose();
                    watcher = null;
                    parent?.Dispose();
                    parent = null;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        finally
        {
            watcher?.Dispose();
            parent?.Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
        _stop.Cancel();
        _ = _worker.ContinueWith(_ => _stop.Dispose(), TaskScheduler.Default);
    }
}
