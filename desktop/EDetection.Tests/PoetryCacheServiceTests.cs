using System.Text.Json;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PoetryCacheServiceTests
{
    private const string CacheKey = "https://poetry.example|0|唐诗";
    private static readonly DateTimeOffset FetchedAt = new(2026, 12, 10, 6, 30, 0, TimeSpan.Zero);

    [Fact]
    public void Load_ReturnsEmptyWhenTheCacheKeyDiffers()
    {
        using var temp = new TempDirectory();
        var cache = new PoetryCacheService(temp.Path);
        cache.Load(CacheKey);
        Assert.True(cache.Enqueue(Poem("A"), FetchedAt));

        var reloaded = new PoetryCacheService(temp.Path);

        Assert.Empty(reloaded.Load("https://poetry.example|1|宋词"));
        Assert.Null(reloaded.TakeNext());
    }

    [Fact]
    public void Load_ReturnsEmptyForCorruptJson()
    {
        using var temp = new TempDirectory();
        var cache = new PoetryCacheService(temp.Path);
        File.WriteAllText(cache.CachePath, "{ this is not json");

        Assert.Empty(cache.Load(CacheKey));
        Assert.Null(cache.TakeNext());
    }

    [Fact]
    public void Load_ReturnsEmptyForAnUnsupportedVersion()
    {
        using var temp = new TempDirectory();
        var cache = new PoetryCacheService(temp.Path);
        File.WriteAllText(
            cache.CachePath,
            $$"""{"version":99,"cacheKey":"{{CacheKey}}","lastShownText":"","entries":[]}""");

        Assert.Empty(cache.Load(CacheKey));
    }

    [Fact]
    public void Load_ReturnsEmptyWhenTheFileCannotBeRead()
    {
        using var temp = new TempDirectory();
        var cache = new PoetryCacheService(temp.Path);
        Directory.CreateDirectory(cache.CachePath);

        Assert.Empty(cache.Load(CacheKey));
        Assert.True(cache.Enqueue(Poem("A"), FetchedAt));
        Assert.DoesNotContain("poetry-cache.json.tmp", Directory.EnumerateFiles(temp.Path)
            .Select(Path.GetFileName)
            .OfType<string>());
    }

    [Fact]
    public void Enqueue_DeduplicatesByText()
    {
        using var temp = new TempDirectory();
        var cache = Load(temp);

        Assert.True(cache.Enqueue(new PoetryStatusSnapshot("A", "source one", false), FetchedAt));
        Assert.False(cache.Enqueue(new PoetryStatusSnapshot("A", "source two", false), FetchedAt));

        var entries = cache.Load(CacheKey);
        Assert.Single(entries);
        Assert.Equal("source one", entries[0].Source);
    }

    [Fact]
    public void Enqueue_SkipsTheTextAlreadyOnScreen()
    {
        using var temp = new TempDirectory();
        var cache = Load(temp);
        cache.MarkShown("A");

        Assert.False(cache.Enqueue(new PoetryStatusSnapshot("A", "source", false), FetchedAt));
        Assert.Empty(cache.Load(CacheKey));
    }

    [Fact]
    public void Enqueue_KeepsAtMostMaxEntries()
    {
        using var temp = new TempDirectory();
        var cache = Load(temp);
        for (var index = 0; index < PoetryCacheService.MaxEntries + 1; index++)
        {
            cache.Enqueue(Poem(index.ToString()), FetchedAt.AddMinutes(index));
        }

        var entries = cache.Load(CacheKey);

        Assert.Equal(PoetryCacheService.MaxEntries, entries.Count);
        Assert.DoesNotContain(entries, entry => entry.Text == "0");
        Assert.Equal(
            PoetryCacheService.MaxEntries.ToString(),
            entries[^1].Text);
        Assert.Equal(
            entries.Select(entry => entry.Text),
            new PoetryCacheService(temp.Path).Load(CacheKey).Select(entry => entry.Text));
    }

    [Fact]
    public void CacheTarget_KeepsEnoughLinesForSeveralPageSwitches()
    {
        Assert.Equal(10, PoetryCacheService.MaxEntries);
        Assert.Equal(5, PoetryCacheService.PrefetchTarget);
        Assert.True(PoetryCacheService.PrefetchTarget < PoetryCacheService.MaxEntries);
    }

    [Fact]
    public void TakeNext_SkipsTheLastShownTextAndPersistsTheRemoval()
    {
        using var temp = new TempDirectory();
        var cache = new PoetryCacheService(temp.Path);
        var json = JsonSerializer.Serialize(new
        {
            version = 2,
            cacheKey = CacheKey,
            lastShownText = "A",
            entries = new[]
            {
                new { text = "A", source = "source A", fetchedAt = FetchedAt },
                new { text = "B", source = "source B", fetchedAt = FetchedAt },
            },
        });
        File.WriteAllText(cache.CachePath, json);
        cache.Load(CacheKey);

        var entry = cache.TakeNext();

        Assert.Equal("B", entry?.Text);
        Assert.Equal("source B", entry?.Source);
        var reloaded = new PoetryCacheService(temp.Path);
        var remaining = reloaded.Load(CacheKey);
        Assert.Single(remaining);
        Assert.Equal("A", remaining[0].Text);
        Assert.Equal("A", reloaded.LastShownText);
    }

    [Fact]
    public void TakeNext_ReturnsNullWhenEveryEntryIsTheLastShownText()
    {
        using var temp = new TempDirectory();
        var cache = Load(temp);
        cache.Enqueue(Poem("A"), FetchedAt);
        cache.MarkShown("A");

        Assert.Null(cache.TakeNext());
    }

    [Fact]
    public void MarkShown_PersistsTheLineAndBlocksAQueuedRepeat()
    {
        using var temp = new TempDirectory();
        var cache = Load(temp);
        cache.Enqueue(Poem("A"), FetchedAt);
        cache.Enqueue(Poem("B"), FetchedAt);

        Assert.True(cache.MarkShown("A"));

        var reloaded = new PoetryCacheService(temp.Path);
        var entries = reloaded.Load(CacheKey);
        Assert.Equal("A", reloaded.LastShownText);
        Assert.DoesNotContain(entries, entry => entry.Text == "A");
        Assert.False(reloaded.Enqueue(Poem("A"), FetchedAt));
    }

    [Fact]
    public void FallbackCatalog_ProvidesTenDistinctLinesAndNeverRepeatsTheLastOne()
    {
        Assert.Equal(10, PoetryFallbackCatalog.Poems.Count);
        Assert.Equal(
            PoetryFallbackCatalog.Poems.Count,
            PoetryFallbackCatalog.Poems.Select(poem => poem.Text).Distinct(StringComparer.Ordinal).Count());
        Assert.All(PoetryFallbackCatalog.Poems, poem => Assert.True(poem.IsFallback));
        // Every fallback names a dynasty, the author and the source so a
        // failed network fetch still shows the full attribution.
        Assert.All(
            PoetryFallbackCatalog.Poems,
            poem => Assert.True(
                poem.Source.Split(" · ").Length >= 3,
                $"Fallback source is missing dynasty/author/source: '{poem.Source}'."));

        var anyFallback = PoetryFallbackCatalog.Next(null);
        Assert.Contains(PoetryFallbackCatalog.Poems, poem => poem.Text == anyFallback.Text);
        foreach (var poem in PoetryFallbackCatalog.Poems)
        {
            var next = PoetryFallbackCatalog.Next(poem.Text);
            Assert.NotEqual(poem.Text, next.Text);
            Assert.Contains(PoetryFallbackCatalog.Poems, candidate => candidate.Text == next.Text);
        }

        // A network line outside the built-in catalog must still produce a
        // usable fallback; the old implementation always returned the first.
        var unknownFallback = PoetryFallbackCatalog.Next("a line that is not in the catalog");
        Assert.Contains(PoetryFallbackCatalog.Poems, poem => poem.Text == unknownFallback.Text);
    }

    [Fact]
    public void Cache_UsesItsOwnFileAndKeepsTheSettingsVersionUnchanged()
    {
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
        Assert.Equal(2, PoetryCacheService.CurrentVersion);
        Assert.Equal("南宋 · 陆游 · 游山西村", PoetryStatusSnapshot.Fallback.Source);

        using var temp = new TempDirectory();
        var cache = Load(temp);
        cache.Enqueue(Poem("A"), FetchedAt);

        Assert.Equal("poetry-cache.json", Path.GetFileName(cache.CachePath));
        Assert.False(File.Exists(Path.Combine(temp.Path, "settings.json")));
    }

    private static PoetryCacheService Load(TempDirectory temp)
    {
        var cache = new PoetryCacheService(temp.Path);
        cache.Load(CacheKey);
        return cache;
    }

    private static PoetryStatusSnapshot Poem(string text) =>
        new(text, $"source {text}", false);

    private sealed class TempDirectory : IDisposable
    {
        public TempDirectory()
        {
            Path = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(),
                "e-detection-poetry-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch
            {
            }
        }
    }
}
