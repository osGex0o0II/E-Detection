using System.Net;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// UI-free state machine for the optional poetry strip.  The strip must never
/// change while the user can see it, so fetched poems become pending and are
/// applied only when the panel is hidden; the policy also owns the request
/// throttle and the server-driven backoff.
/// </summary>
public sealed class PoetryRefreshPolicy
{
    public static readonly TimeSpan MinimumRefreshInterval = TimeSpan.FromMinutes(15);

    public static readonly TimeSpan MinimumCacheRefillInterval = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan[] RetryableBackoff =
    [
        TimeSpan.FromMinutes(5),
        TimeSpan.FromMinutes(15),
        TimeSpan.FromMinutes(60),
    ];

    private readonly TimeSpan _minimumRefreshInterval;
    private DateTimeOffset? _lastCacheRefill;

    public PoetryRefreshPolicy(
        PoetryStatusSnapshot? initiallyApplied = null,
        TimeSpan? minimumRefreshInterval = null)
    {
        Applied = initiallyApplied;
        LastAppliedText = initiallyApplied?.Text ?? "";
        _minimumRefreshInterval = minimumRefreshInterval ?? MinimumRefreshInterval;
    }

    public PoetryStatusSnapshot? Applied { get; private set; }

    public PoetryStatusSnapshot? Pending { get; private set; }

    public string CacheKey { get; private set; } = "";

    public DateTimeOffset? LastSuccess { get; private set; }

    public DateTimeOffset? BackoffUntil { get; private set; }

    public string LastAppliedText { get; private set; }

    public int ConsecutiveFailures { get; private set; }

    /// <summary>
    /// The cache key is service URL + language + type.  The current strip has
    /// no type, so production keys intentionally contain only the first two
    /// parts; the optional part keeps the contract ready for future kinds.
    /// </summary>
    public static string BuildCacheKey(string? serviceUrl, int languageIndex, string? type = null)
    {
        var normalizedUrl = NormalizeServiceUrl(serviceUrl);
        return string.IsNullOrWhiteSpace(type)
            ? $"{normalizedUrl}|{languageIndex}"
            : $"{normalizedUrl}|{languageIndex}|{type.Trim().ToLowerInvariant()}";
    }

    private static string NormalizeServiceUrl(string? serviceUrl)
    {
        var trimmed = (serviceUrl ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return "";
        }

        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return trimmed.TrimEnd('/');
        }

        // Uri lowercases the scheme and host but preserves path casing.  The
        // fragment is never sent to the service, so it is not part of the
        // request identity.
        var normalized = uri.GetComponents(
            UriComponents.SchemeAndServer | UriComponents.PathAndQuery,
            UriFormat.UriEscaped);
        return normalized.TrimEnd('/');
    }

    /// <summary>
    /// Changes the request identity.  A new endpoint/language must be fetched
    /// immediately, so its throttle and backoff start from scratch; a poem
    /// queued for the previous identity must never leak into the new one.
    /// </summary>
    public bool Configure(string cacheKey)
    {
        if (string.Equals(CacheKey, cacheKey, StringComparison.Ordinal))
        {
            return false;
        }

        CacheKey = cacheKey;
        Pending = null;
        LastSuccess = null;
        BackoffUntil = null;
        _lastCacheRefill = null;
        ConsecutiveFailures = 0;
        return true;
    }

    public bool TryBeginAttempt(DateTimeOffset now)
    {
        if (BackoffUntil is { } backoffUntil && now < backoffUntil)
        {
            return false;
        }

        if (LastSuccess is { } lastSuccess
            && now - lastSuccess < _minimumRefreshInterval)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Refilling a below-target cache queue is allowed on its own short cadence.
    /// The normal 15-minute refresh throttle must not leave the strip with an
    /// empty queue after a few page switches; retry backoff still applies.
    /// </summary>
    public bool TryBeginCacheRefill(DateTimeOffset now)
    {
        if (BackoffUntil is { } backoffUntil && now < backoffUntil)
        {
            return false;
        }

        if (_lastCacheRefill is { } lastRefill
            && now - lastRefill < MinimumCacheRefillInterval)
        {
            return false;
        }

        return true;
    }

    public void RecordCacheRefill(DateTimeOffset now) => _lastCacheRefill = now;

    /// <summary>
    /// Records a successful fetch.  Returns the snapshot when it may be shown
    /// immediately (the panel is hidden); when the panel is visible the poem is
    /// left pending so the next hidden transition can apply it.
    /// </summary>
    public PoetryStatusSnapshot? Accept(
        PoetryStatusSnapshot snapshot,
        DateTimeOffset now,
        bool panelVisible)
    {
        RecordSuccess(now);

        if (string.Equals(snapshot.Text, LastAppliedText, StringComparison.Ordinal))
        {
            Pending = null;
            return null;
        }

        Pending = snapshot;
        return panelVisible ? null : ApplyPending();
    }

    /// <summary>
    /// Records a successful fetch without deciding whether its text becomes
    /// visible.  The cache owns the queue; the policy still owns the 15-minute
    /// throttle and the retry backoff.
    /// </summary>
    public void RecordSuccess(DateTimeOffset now)
    {
        LastSuccess = now;
        BackoffUntil = null;
        ConsecutiveFailures = 0;
    }

    /// <summary>
    /// Records the poem that is actually on screen.  Cache-driven transitions
    /// bypass <see cref="Accept"/>, but dedupe and diagnostics still need the
    /// visible line.
    /// </summary>
    public void MarkApplied(PoetryStatusSnapshot snapshot)
    {
        Applied = snapshot;
        LastAppliedText = snapshot.Text;
    }

    /// <summary>
    /// Moves the pending poem into the applied slot.  Text equality is the
    /// dedupe key, so a different author/title with the same line does not
    /// retrigger a visible change.
    /// </summary>
    public PoetryStatusSnapshot? ApplyPending()
    {
        if (Pending is null)
        {
            return null;
        }

        var pending = Pending;
        Pending = null;
        if (string.Equals(pending.Text, LastAppliedText, StringComparison.Ordinal))
        {
            return null;
        }

        Applied = pending;
        LastAppliedText = pending.Text;
        return pending;
    }

    /// <summary>
    /// 403, 429 and 5xx responses back off for 5/15/60 minutes.  Other
    /// transport or configuration failures get the short backoff and reset the
    /// escalation, so a mistyped URL cannot pin the app to an hour-long wait.
    /// </summary>
    public void RecordFailure(HttpStatusCode? statusCode, DateTimeOffset now)
    {
        var retryable = statusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
            || (statusCode is not null && (int)statusCode.Value >= 500);
        if (!retryable)
        {
            BackoffUntil = now + RetryableBackoff[0];
            ConsecutiveFailures = 0;
            return;
        }

        var index = Math.Min(ConsecutiveFailures, RetryableBackoff.Length - 1);
        BackoffUntil = now + RetryableBackoff[index];
        ConsecutiveFailures++;
    }
}
