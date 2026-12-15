using System.Text.Json;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Small, throw-away cache for prefetched poems.  The strip is decoration, so
/// every failure mode (missing file, corrupt JSON, version/key mismatch, IO
/// error) degrades to an empty cache instead of surfacing an error.
///
/// The file lives next to settings.json but is deliberately separate from it:
/// the cache changes on every poem transition and must never rewrite the user
/// settings or bump their schema version.
/// </summary>
public sealed class PoetryCacheService
{
    public const int CurrentVersion = 2;
    public const int MaxEntries = 10;
    public const int PrefetchTarget = 5;
    public const string FileName = "poetry-cache.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    private readonly object _gate = new();
    private readonly string _cachePath;
    private List<PoetryCacheEntry> _entries = [];
    private string _cacheKey = "";
    private string _lastShownText = "";
    private bool _loaded;

    public PoetryCacheService()
        : this(SettingsService.SettingsDirectory)
    {
    }

    public PoetryCacheService(string settingsDirectory)
    {
        if (string.IsNullOrWhiteSpace(settingsDirectory))
        {
            throw new ArgumentException(
                "A settings directory is required for the poetry cache.",
                nameof(settingsDirectory));
        }

        _cachePath = Path.Combine(settingsDirectory, FileName);
    }

    public string CachePath => _cachePath;

    public string LastShownText
    {
        get
        {
            lock (_gate)
            {
                return _lastShownText;
            }
        }
    }

    public bool HasNext
    {
        get
        {
            lock (_gate)
            {
                return _entries.Exists(entry =>
                    !string.Equals(entry.Text, _lastShownText, StringComparison.Ordinal));
            }
        }
    }

    /// <summary>
    /// Loads the queue for one request identity.  A different key, a different
    /// file version, corrupt JSON and IO failures all produce an empty queue;
    /// the caller then keeps the current poem or falls back to the built-in
    /// catalog.
    /// </summary>
    public IReadOnlyList<PoetryCacheEntry> Load(string cacheKey)
    {
        cacheKey ??= "";
        lock (_gate)
        {
            if (_loaded && string.Equals(_cacheKey, cacheKey, StringComparison.Ordinal))
            {
                return _entries.ToArray();
            }

            _cacheKey = cacheKey;
            _entries = [];
            _lastShownText = "";
            _loaded = true;

            try
            {
                if (!File.Exists(_cachePath))
                {
                    return [];
                }

                var json = File.ReadAllText(_cachePath);
                var file = JsonSerializer.Deserialize<CacheFile>(json, JsonOptions);
                if (file is null
                    || file.Version != CurrentVersion
                    || !string.Equals(file.CacheKey, cacheKey, StringComparison.Ordinal))
                {
                    return [];
                }

                _lastShownText = (file.LastShownText ?? "").Trim();
                _entries = (file.Entries ?? [])
                    .Where(entry => entry is not null && !string.IsNullOrWhiteSpace(entry.Text))
                    .Select(entry => new PoetryCacheEntry(
                        entry.Text.Trim(),
                        (entry.Source ?? "").Trim(),
                        entry.FetchedAt))
                    .GroupBy(entry => entry.Text, StringComparer.Ordinal)
                    .Select(group => group.First())
                    .TakeLast(MaxEntries)
                    .ToList();
                return _entries.ToArray();
            }
            catch
            {
                _entries = [];
                _lastShownText = "";
                return [];
            }
        }
    }

    /// <summary>
    /// Removes and returns the first queued poem that is not the line already
    /// on screen.  The removal is written back immediately; a failed write must
    /// not prevent the in-memory transition.
    /// </summary>
    public PoetryCacheEntry? TakeNext()
    {
        lock (_gate)
        {
            var index = _entries.FindIndex(entry =>
                !string.Equals(entry.Text, _lastShownText, StringComparison.Ordinal));
            if (index < 0)
            {
                return null;
            }

            var entry = _entries[index];
            _entries.RemoveAt(index);
            Persist();
            return entry;
        }
    }

    /// <summary>
    /// Adds a fetched poem.  The visible line and any queued duplicate are
    /// skipped; once the queue is full the oldest entry makes room.
    /// </summary>
    public bool Enqueue(PoetryStatusSnapshot snapshot, DateTimeOffset fetchedAt)
    {
        var text = (snapshot.Text ?? "").Trim();
        if (text.Length == 0)
        {
            return false;
        }

        var source = (snapshot.Source ?? "").Trim();
        lock (_gate)
        {
            if (string.Equals(text, _lastShownText, StringComparison.Ordinal)
                || _entries.Exists(entry => string.Equals(entry.Text, text, StringComparison.Ordinal)))
            {
                return false;
            }

            if (_entries.Count >= MaxEntries)
            {
                _entries.RemoveAt(0);
            }

            _entries.Add(new PoetryCacheEntry(text, source, fetchedAt));
            Persist();
            return true;
        }
    }

    /// <summary>
    /// Records the line that is now visible and drops a stale queued copy, so
    /// the next transition cannot repeat it.
    /// </summary>
    public bool MarkShown(string text)
    {
        var normalized = (text ?? "").Trim();
        if (normalized.Length == 0)
        {
            return false;
        }

        lock (_gate)
        {
            var changed = !string.Equals(_lastShownText, normalized, StringComparison.Ordinal);
            _lastShownText = normalized;
            var removed = _entries.RemoveAll(entry =>
                string.Equals(entry.Text, normalized, StringComparison.Ordinal));
            if (changed || removed > 0)
            {
                Persist();
            }

            return changed || removed > 0;
        }
    }

    private void Persist()
    {
        var tempPath = "";
        try
        {
            var directory = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var file = new CacheFile
            {
                Version = CurrentVersion,
                CacheKey = _cacheKey,
                LastShownText = _lastShownText,
                Entries = _entries.ToList(),
            };
            var json = JsonSerializer.Serialize(file, JsonOptions);
            tempPath = $"{_cachePath}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tempPath, json);
            File.Move(tempPath, _cachePath, overwrite: true);
        }
        catch
        {
            // The cache is an optimization.  A read-only profile, antivirus
            // lock or full disk must not affect detection or the poetry strip.
            if (tempPath.Length > 0)
            {
                try
                {
                    File.Delete(tempPath);
                }
                catch
                {
                }
            }
        }
    }

    private sealed class CacheFile
    {
        public int Version { get; set; }

        public string? CacheKey { get; set; }

        public string? LastShownText { get; set; }

        public List<PoetryCacheEntry>? Entries { get; set; }
    }
}
