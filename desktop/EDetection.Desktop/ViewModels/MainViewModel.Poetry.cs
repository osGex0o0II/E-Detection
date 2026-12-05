using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private readonly PoetryRefreshPolicy _poetryPolicy;
    private readonly CancellationTokenSource _poetryCts = new();
    private int _poetryRequestInFlight;
    private int _poetryRequestQueued;
    private bool _isPoetryPanelVisible = true;
    private bool _isPoetryRefreshShutdown;
    private bool _poetryVisibleUpdatePending;

    public bool IsPoetryPanelEffectivelyVisible =>
        _isPoetryPanelVisible && EnablePoetryStatus;

    /// <summary>
    /// Raised when a settings-driven fetch (language or service URL) finished
    /// while the strip is visible.  The shell fades the strip out, applies the
    /// pending poem and fades it back in.
    /// </summary>
    internal event EventHandler? PoetryCrossFadeRequested;

    internal void SetPoetryPanelVisibility(bool visible)
    {
        if (_isPoetryPanelVisible == visible)
        {
            return;
        }

        _isPoetryPanelVisible = visible;
        if (!visible)
        {
            ApplyPendingPoetryStatus(forceVisible: false);
        }
    }

    /// <summary>
    /// Applies a queued poem while the window is still hidden.  Called before
    /// the tray restore shows the window, so the new line is already in place
    /// on the first visible frame.
    /// </summary>
    internal void ApplyPendingPoetryStatusWhileHidden()
    {
        _isPoetryPanelVisible = false;
        ApplyPendingPoetryStatus(forceVisible: false);
    }

    internal bool ApplyPendingPoetryStatusForCrossFade() =>
        ApplyPendingPoetryStatus(forceVisible: true);

    /// <summary>
    /// Prefetches the next poem without ever touching the visible strip.  The
    /// policy decides whether the request is due, and a successful poem stays
    /// pending until the strip is hidden.
    /// </summary>
    internal async Task PrefetchPoetryStatusAsync()
    {
        if (!EnablePoetryStatus || !_settingsLoaded || _isPoetryRefreshShutdown)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _poetryRequestInFlight, 1, 0) != 0)
        {
            return;
        }

        Interlocked.Exchange(ref _poetryRequestQueued, 0);
        var requestCacheKey = "";
        try
        {
            var cacheKey = PoetryRefreshPolicy.BuildCacheKey(
                PoetryServiceUrl,
                SelectedPoetryLanguageIndex);
            _poetryPolicy.Configure(cacheKey);
            requestCacheKey = cacheKey;

            if (!_poetryPolicy.TryBeginAttempt(DateTimeOffset.UtcNow))
            {
                return;
            }

            var outcome = await _poetryStatus.GetRandomOutcomeAsync(
                PoetryServiceUrl,
                SelectedPoetryLanguageIndex,
                cancellationToken: _poetryCts.Token);
            if (_isPoetryRefreshShutdown)
            {
                return;
            }

            // A language/URL change while the request was in flight must not
            // publish a poem fetched for the previous endpoint.
            if (!string.Equals(
                    requestCacheKey,
                    PoetryRefreshPolicy.BuildCacheKey(
                        PoetryServiceUrl,
                        SelectedPoetryLanguageIndex),
                    StringComparison.Ordinal))
            {
                return;
            }

            var now = DateTimeOffset.UtcNow;
            if (!outcome.Succeeded)
            {
                _poetryPolicy.RecordFailure(outcome.StatusCode, now);
                if (string.IsNullOrWhiteSpace(PoetryStatusText))
                {
                    ApplyPoetrySnapshot(outcome.Snapshot);
                }

                return;
            }

            var applied = _poetryPolicy.Accept(
                outcome.Snapshot,
                now,
                IsPoetryPanelEffectivelyVisible);
            if (applied is not null)
            {
                ApplyPoetrySnapshot(applied);
                _poetryVisibleUpdatePending = false;
                return;
            }

            if (_poetryPolicy.Pending is null)
            {
                // Deduped to the line already on screen; the settings-driven
                // update is complete without a visible transition.
                _poetryVisibleUpdatePending = false;
                return;
            }

            if (_poetryVisibleUpdatePending && IsPoetryPanelEffectivelyVisible)
            {
                _poetryVisibleUpdatePending = false;
                PoetryCrossFadeRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            // Poetry is decoration.  It must never surface an error, crash the
            // shell or interrupt a detection run.
        }
        finally
        {
            Interlocked.Exchange(ref _poetryRequestInFlight, 0);
            if (!_isPoetryRefreshShutdown
                && Interlocked.Exchange(ref _poetryRequestQueued, 0) != 0)
            {
                _ = PrefetchPoetryStatusAsync();
            }
        }
    }

    partial void OnEnablePoetryStatusChanged(bool value)
    {
        SaveAppearanceSettings();
        if (value)
        {
            _ = PrefetchPoetryStatusAsync();
        }
    }

    partial void OnPoetryServiceUrlChanged(string value)
    {
        SaveAppearanceSettings();
        RequestPoetryConfigurationRefresh();
    }

    partial void OnSelectedPoetryLanguageIndexChanged(int value)
    {
        var normalized = Math.Clamp(value, 0, 1);
        if (normalized != value)
        {
            SelectedPoetryLanguageIndex = normalized;
            return;
        }

        SaveAppearanceSettings();
        RequestPoetryConfigurationRefresh();
    }

    private void RequestPoetryConfigurationRefresh()
    {
        if (!_settingsLoaded || !EnablePoetryStatus || _isPoetryRefreshShutdown)
        {
            return;
        }

        // A settings-driven change may finish while the workbench is visible
        // again, so it is allowed to update in place behind a short fade.
        _poetryVisibleUpdatePending = true;
        Interlocked.Exchange(ref _poetryRequestQueued, 1);
        _ = PrefetchPoetryStatusAsync();
    }

    private bool ApplyPendingPoetryStatus(bool forceVisible)
    {
        if (!forceVisible && IsPoetryPanelEffectivelyVisible)
        {
            return false;
        }

        var snapshot = _poetryPolicy.ApplyPending();
        if (snapshot is null)
        {
            return false;
        }

        ApplyPoetrySnapshot(snapshot);
        _poetryVisibleUpdatePending = false;
        return true;
    }

    private void ApplyPoetrySnapshot(PoetryStatusSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot.Text))
        {
            return;
        }

        PoetryStatusText = snapshot.Text;
        PoetryStatusSourceText = string.IsNullOrWhiteSpace(snapshot.Source)
            ? "诗泉"
            : snapshot.Source;
    }

    private void CancelPoetryRefresh()
    {
        if (_isPoetryRefreshShutdown)
        {
            return;
        }

        _isPoetryRefreshShutdown = true;
        _poetryCts.Cancel();
        _poetryCts.Dispose();
        _poetryStatus.Dispose();
    }
}
