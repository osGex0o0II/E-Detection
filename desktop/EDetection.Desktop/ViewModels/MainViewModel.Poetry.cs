using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private readonly PoetryRefreshPolicy _poetryPolicy;
    private readonly CancellationTokenSource _poetryCts = new();
    private readonly PoetryVisibleUpdateTracker _poetryVisibleUpdates = new();
    private int _poetryRequestInFlight;
    private int _poetryRequestQueued;
    private bool _isPoetryPanelVisible = true;
    private bool _isPoetryRefreshShutdown;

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
    internal bool ApplyPendingPoetryStatusWhileHidden(bool isHidden)
    {
        if (!PoetryPanelRestorePolicy.CanApplyPendingWhileHidden(isHidden, _isPoetryPanelVisible))
        {
            return false;
        }

        return ApplyPendingPoetryStatus(forceVisible: false);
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
        var requestVersion = _poetryVisibleUpdates.Capture(out var configurationRefresh);
        var requestCacheKey = "";
        try
        {
            var cacheKey = BuildPoetryCacheKey();
            _poetryPolicy.Configure(cacheKey);
            requestCacheKey = cacheKey;

            if (!_poetryPolicy.TryBeginAttempt(DateTimeOffset.UtcNow))
            {
                _poetryVisibleUpdates.Complete(requestVersion);
                return;
            }

            var outcome = await _poetryStatus.GetRandomOutcomeAsync(
                PoetryServiceUrl,
                SelectedPoetryLanguageIndex,
                SelectedPoetryGenre,
                cancellationToken: _poetryCts.Token);
            if (_isPoetryRefreshShutdown)
            {
                _poetryVisibleUpdates.Complete(requestVersion);
                return;
            }

            // A language/URL/genre change while the request was in flight must
            // not publish a poem fetched for the previous identity.
            if (!string.Equals(
                    requestCacheKey,
                    BuildPoetryCacheKey(),
                    StringComparison.Ordinal))
            {
                // The queued replay fetches the new identity; this old
                // response must not consume the newer visible-update intent.
                _poetryVisibleUpdates.Complete(requestVersion);
                return;
            }

            var now = DateTimeOffset.UtcNow;
            if (!outcome.Succeeded)
            {
                _poetryVisibleUpdates.Complete(requestVersion);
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
                _poetryVisibleUpdates.Complete(requestVersion);
                ApplyPoetrySnapshot(applied);
                return;
            }

            if (_poetryPolicy.Pending is null)
            {
                // Deduped to the line already on screen; the settings-driven
                // update is complete without a visible transition.
                _poetryVisibleUpdates.Complete(requestVersion);
                return;
            }

            if (IsPoetryPanelEffectivelyVisible)
            {
                if (configurationRefresh
                    && _poetryVisibleUpdates.Complete(requestVersion))
                {
                    PoetryCrossFadeRequested?.Invoke(this, EventArgs.Empty);
                }

                return;
            }

            // Accept applies a pending poem whenever the panel is hidden, so
            // this branch is defensive; clear the intent either way.
            _poetryVisibleUpdates.Complete(requestVersion);
        }
        catch (OperationCanceledException)
        {
            if (!_isPoetryRefreshShutdown)
            {
                _poetryPolicy.RecordFailure(null, DateTimeOffset.UtcNow);
            }

            _poetryVisibleUpdates.Complete(requestVersion);
        }
        catch (Exception)
        {
            // Poetry is decoration.  It must never surface an error, crash the
            // shell or interrupt a detection run.  A short backoff prevents a
            // failing request from being retried on the next activation.
            _poetryPolicy.RecordFailure(null, DateTimeOffset.UtcNow);
            _poetryVisibleUpdates.Complete(requestVersion);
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
        else
        {
            _poetryVisibleUpdates.Cancel();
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

    partial void OnSelectedPoetryGenreChanged(string value)
    {
        var normalized = PoetryGenreCatalog.Normalize(value);
        if (!string.Equals(normalized, value, StringComparison.Ordinal))
        {
            SelectedPoetryGenre = normalized;
            return;
        }

        var index = PoetryGenreCatalog.IndexOf(normalized);
        if (SelectedPoetryGenreIndex != index)
        {
            SelectedPoetryGenreIndex = index;
        }

        SaveAppearanceSettings();
        RequestPoetryConfigurationRefresh();
    }

    partial void OnSelectedPoetryGenreIndexChanged(int value)
    {
        var normalized = Math.Clamp(value, 0, PoetryGenreCatalog.Genres.Count);
        if (normalized != value)
        {
            SelectedPoetryGenreIndex = normalized;
            return;
        }

        SelectedPoetryGenre = PoetryGenreCatalog.GenreAt(normalized);
    }

    private string BuildPoetryCacheKey() =>
        PoetryRefreshPolicy.BuildCacheKey(
            PoetryServiceUrl,
            SelectedPoetryLanguageIndex,
            SelectedPoetryGenre);

    private void RequestPoetryConfigurationRefresh()
    {
        if (!_settingsLoaded || !EnablePoetryStatus || _isPoetryRefreshShutdown)
        {
            return;
        }

        // A settings-driven change may finish while the workbench is visible
        // again, so it is allowed to update in place behind a short fade.  The
        // tracker confines that permission to this request version.
        _poetryVisibleUpdates.BeginConfigurationRefresh();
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
