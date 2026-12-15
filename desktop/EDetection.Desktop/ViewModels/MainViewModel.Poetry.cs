using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    private readonly PoetryRefreshPolicy _poetryPolicy;
    private readonly PoetryCacheService _poetryCache;
    private readonly CancellationTokenSource _poetryCts = new();
    private readonly PoetryVisibleUpdateTracker _poetryVisibleUpdates = new();
    private int _poetryRequestInFlight;
    private int _poetryRequestQueued;
    private bool _isPoetryPanelVisible = true;
    private bool _isPoetrySurfaceVisible = true;
    private bool _poetryConsumedWhileHidden;
    private bool _poetryStartupSettled;
    private bool _isPoetryRefreshShutdown;

    // A poem that the status band folded away (compact/narrow width or a
    // tray-hidden window) must not advance its queue behind the user's back.
    // The poem stays visible while a detection run is in progress, so running
    // is deliberately not part of this visibility decision.  The shell reports
    // window-hidden periods separately through SetPoetryPanelVisibility, which
    // is allowed to rotate the queue while it is off-screen; the surface flag
    // is presentation-only.
    public bool IsPoetryPanelEffectivelyVisible =>
        _isPoetryPanelVisible
        && _isPoetrySurfaceVisible
        && EnablePoetryStatus;

    /// <summary>
    /// Reports whether the shell currently presents the poem surface.
    /// Compact/narrow layouts and the folded status band clear it.  Unlike
    /// <see cref="SetPoetryPanelVisibility"/> this only records presentation:
    /// it must never rotate or consume the poem queue.
    /// </summary>
    internal void SetPoetrySurfaceVisible(bool visible) =>
        _isPoetrySurfaceVisible = visible;

    /// <summary>
    /// Gives every real page switch a fresh line so moving between the
    /// workbench and Settings (or reopening the window) feels alive instead of
    /// pinning one couplet for the whole session.  Prefetching is kicked off
    /// afterwards so the cache refills for the next transition without
    /// blocking the new page.
    /// </summary>
    internal void RotatePoetryForPageChange()
    {
        if (!_settingsLoaded || !EnablePoetryStatus || _isPoetryRefreshShutdown)
        {
            return;
        }

        if (!_poetryStartupSettled || !IsPoetryPanelEffectivelyVisible)
        {
            return;
        }

        if (ApplyNextQueuedPoetry(allowFallback: true))
        {
            _ = PrefetchPoetryStatusAsync();
        }
    }

    /// <summary>
    /// Raised when a settings-driven fetch (language or service URL) finished
    /// while the strip is visible.  The shell fades the strip out, applies the
    /// next cached poem and fades it back in.
    /// </summary>
    internal event EventHandler? PoetryCrossFadeRequested;

    internal void SetPoetryPanelVisibility(bool visible)
    {
        if (_isPoetryPanelVisible == visible)
        {
            return;
        }

        _isPoetryPanelVisible = visible;
        if (visible)
        {
            // The next hidden period gets a fresh transition, even when the
            // previous one could not consume a poem.
            _poetryConsumedWhileHidden = false;
            return;
        }

        // The shell reports a few hidden transitions while it is still being
        // created.  They must not advance past the line the constructor
        // already prepared for the first frame.
        if (!_poetryStartupSettled)
        {
            return;
        }

        // Prepare the next line while it is off-screen.  The same flag keeps
        // the tray/settings restore from advancing a second poem before the
        // strip is visible again.
        _poetryConsumedWhileHidden = ApplyNextQueuedPoetry(allowFallback: true);
    }

    /// <summary>
    /// Applies the next queued poem while the window is still hidden.  Called
    /// before the tray restore shows the window, so the new line is already in
    /// place on the first visible frame.
    /// </summary>
    internal bool ApplyPendingPoetryStatusWhileHidden(bool isHidden)
    {
        if (!PoetryPanelRestorePolicy.CanApplyPendingWhileHidden(isHidden, _isPoetryPanelVisible)
            || _poetryConsumedWhileHidden
            || !_poetryStartupSettled)
        {
            return false;
        }

        var applied = ApplyNextQueuedPoetry(allowFallback: true);
        _poetryConsumedWhileHidden = applied;
        return applied;
    }

    internal bool ApplyPendingPoetryStatusForCrossFade() =>
        IsPoetryPanelEffectivelyVisible
        && ApplyNextQueuedPoetry(allowFallback: false);

    /// <summary>
    /// Tops the off-screen queue up to <see cref="PoetryCacheService.PrefetchTarget"/>
    /// poems.  A successful fetch only enqueues text; a background prefetch
    /// never changes the visible strip.  The first failed fetch stops the fill
    /// and arms the 5/15/60-minute backoff, while the 15-minute success
    /// throttle and single-flight guard remain in force.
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

        // The first real prefetch starts after the initial activation delay,
        // once the shell has finished its startup visibility churn.  Before
        // that, hidden transitions must leave the constructor's cached poem
        // alone.
        _poetryStartupSettled = true;
        Interlocked.Exchange(ref _poetryRequestQueued, 0);
        var requestVersion = _poetryVisibleUpdates.Capture(out var configurationRefresh);
        try
        {
            var cacheKey = BuildPoetryCacheKey();
            _poetryPolicy.Configure(cacheKey);

            var cachedCount = _poetryCache.Load(cacheKey).Count;
            var attemptNow = DateTimeOffset.UtcNow;
            if (cachedCount < PoetryCacheService.PrefetchTarget
                && (_poetryPolicy.TryBeginAttempt(attemptNow)
                    || _poetryPolicy.TryBeginCacheRefill(attemptNow)))
            {
                _poetryPolicy.RecordCacheRefill(attemptNow);
                // Each successful response adds at most one line.  The attempt
                // cap bounds a service that keeps returning the poem already on
                // screen to one round trip per missing slot.
                var attempts = Math.Max(1, PoetryCacheService.PrefetchTarget - cachedCount);
                for (var attempt = 0; attempt < attempts; attempt++)
                {
                    var outcome = await _poetryStatus.GetRandomOutcomeAsync(
                        PoetryServiceUrl,
                        SelectedPoetryLanguageIndex,
                        SelectedPoetryGenre,
                        cancellationToken: _poetryCts.Token);
                    if (_isPoetryRefreshShutdown)
                    {
                        return;
                    }

                    // A language/URL/genre change while the request was in
                    // flight must not publish a poem fetched for the previous
                    // identity.
                    if (!string.Equals(
                            cacheKey,
                            BuildPoetryCacheKey(),
                            StringComparison.Ordinal))
                    {
                        return;
                    }

                    var now = DateTimeOffset.UtcNow;
                    if (!outcome.Succeeded)
                    {
                        _poetryPolicy.RecordFailure(outcome.StatusCode, now);
                        break;
                    }

                    _poetryPolicy.RecordSuccess(now);
                    _poetryCache.Enqueue(outcome.Snapshot, now);
                    if (_poetryCache.Load(cacheKey).Count >= PoetryCacheService.PrefetchTarget)
                    {
                        break;
                    }
                }
            }

            // A settings-driven change is allowed to update the visible strip
            // once, behind the shell's 90/110 ms cross-fade.  Every other
            // prefetch only fills the queue and leaves the current line alone.
            if (_poetryVisibleUpdates.Complete(requestVersion)
                && configurationRefresh
                && IsPoetryPanelEffectivelyVisible
                && _poetryCache.Load(cacheKey).Count > 0
                && _poetryCache.HasNext)
            {
                PoetryCrossFadeRequested?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            if (!_isPoetryRefreshShutdown)
            {
                _poetryPolicy.RecordFailure(null, DateTimeOffset.UtcNow);
            }
        }
        catch (Exception)
        {
            // Poetry is decoration.  It must never surface an error, crash the
            // shell or interrupt a detection run.  A short backoff prevents a
            // failing request from being retried on the next activation.
            _poetryPolicy.RecordFailure(null, DateTimeOffset.UtcNow);
        }
        finally
        {
            // Idempotent: the success path above already consumed the intent
            // when it raised the cross-fade.
            _poetryVisibleUpdates.Complete(requestVersion);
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

    /// <summary>
    /// Runs from the view-model constructor, after settings are available and
    /// before the first frame.  A cached poem replaces the built-in headline
    /// immediately; an empty cache rotates the built-in catalog so a first-run
    /// or offline install does not show the same fallback every time.
    /// </summary>
    private void ApplyInitialPoetryFromCache()
    {
        var cached = _poetryCache.Load(BuildPoetryCacheKey());
        if (cached.Count == 0)
        {
            ApplyNextQueuedPoetry(allowFallback: true);
            return;
        }

        var entry = _poetryCache.TakeNext();
        if (entry is null)
        {
            ApplyNextQueuedPoetry(allowFallback: true);
            return;
        }

        _poetryCache.MarkShown(entry.Text);
        ApplyPoetrySnapshot(new PoetryStatusSnapshot(entry.Text, entry.Source, false));
    }

    /// <summary>
    /// Consumes one queued poem.  Hidden transitions may rotate the built-in
    /// catalog when the queue is empty; a settings cross-fade keeps the current
    /// line instead, so a failed refresh never replaces what the user is
    /// reading.
    /// </summary>
    private bool ApplyNextQueuedPoetry(bool allowFallback)
    {
        var cacheKey = BuildPoetryCacheKey();
        if (_poetryCache.Load(cacheKey).Count > 0)
        {
            var entry = _poetryCache.TakeNext();
            if (entry is not null)
            {
                _poetryCache.MarkShown(entry.Text);
                ApplyPoetrySnapshot(new PoetryStatusSnapshot(entry.Text, entry.Source, false));
                return true;
            }
        }

        if (!allowFallback)
        {
            return false;
        }

        var fallback = PoetryFallbackCatalog.Next(_poetryCache.LastShownText);
        if (string.Equals(fallback.Text, PoetryStatusText, StringComparison.Ordinal))
        {
            fallback = PoetryFallbackCatalog.Next(fallback.Text);
        }

        _poetryCache.MarkShown(fallback.Text);
        ApplyPoetrySnapshot(fallback);
        return true;
    }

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

    private void ApplyPoetrySnapshot(PoetryStatusSnapshot snapshot)
    {
        if (string.IsNullOrWhiteSpace(snapshot.Text))
        {
            return;
        }

        _poetryPolicy.MarkApplied(snapshot);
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
