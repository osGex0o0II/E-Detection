using Microsoft.UI.Dispatching;

namespace EDetection.Desktop.Infrastructure;

/// <summary>
/// Coalesces rapid text changes into one UI update.  Search boxes used to
/// refilter the whole list on every keystroke, which replayed list animations
/// and made typing feel heavy on large reports.
/// </summary>
internal sealed class DispatcherDebouncer : IDisposable
{
    private readonly DispatcherQueueTimer _timer;
    private Action? _pendingAction;
    private bool _disposed;

    public DispatcherDebouncer(DispatcherQueue dispatcherQueue, TimeSpan delay)
    {
        _timer = dispatcherQueue.CreateTimer();
        _timer.Interval = delay;
        _timer.IsRepeating = false;
        _timer.Tick += Timer_Tick;
    }

    public void Debounce(Action action)
    {
        if (_disposed)
        {
            return;
        }

        _pendingAction = action;
        _timer.Stop();
        _timer.Start();
    }

    public void Cancel()
    {
        _pendingAction = null;
        _timer.Stop();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Stop();
        _timer.Tick -= Timer_Tick;
        _pendingAction = null;
    }

    private void Timer_Tick(DispatcherQueueTimer sender, object args)
    {
        sender.Stop();
        var action = _pendingAction;
        _pendingAction = null;
        action?.Invoke();
    }
}
