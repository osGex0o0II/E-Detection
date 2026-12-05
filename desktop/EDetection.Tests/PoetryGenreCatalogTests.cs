using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class PoetryGenreCatalogTests
{
    [Fact]
    public void Genres_AreTheVerifiedApiNames()
    {
        Assert.Equal("唐诗", PoetryGenreCatalog.Genres[0]);
        Assert.Contains("五言绝句", PoetryGenreCatalog.Genres);
        Assert.Contains("宋词", PoetryGenreCatalog.Genres);
        Assert.Contains("元曲", PoetryGenreCatalog.Genres);
        Assert.Contains("诗经", PoetryGenreCatalog.Genres);
        Assert.DoesNotContain("励志", PoetryGenreCatalog.Genres);
        Assert.DoesNotContain("遗憾", PoetryGenreCatalog.Genres);
        Assert.DoesNotContain("经典", PoetryGenreCatalog.Genres);
    }

    [Theory]
    [InlineData(null, "")]
    [InlineData("", "")]
    [InlineData("   ", "")]
    [InlineData(" 宋词 ", "宋词")]
    [InlineData("未知体裁", "")]
    public void Normalize_TrimsAndRejectsUnknownValues(string? input, string expected)
    {
        Assert.Equal(expected, PoetryGenreCatalog.Normalize(input));
    }

    [Fact]
    public void IndexAndGenreAt_RoundTripEveryOptionIncludingRandom()
    {
        Assert.Equal(PoetryGenreCatalog.RandomOption, PoetryGenreCatalog.DisplayOptions[0]);
        Assert.Equal("", PoetryGenreCatalog.GenreAt(0));
        for (var index = 1; index < PoetryGenreCatalog.DisplayOptions.Count; index++)
        {
            var genre = PoetryGenreCatalog.GenreAt(index);
            Assert.Equal(index, PoetryGenreCatalog.IndexOf(genre));
        }

        Assert.Equal(0, PoetryGenreCatalog.IndexOf("未知体裁"));
    }

    [Fact]
    public void ExpandForRequest_KeepsLeafGenresAndExpandsTheTangCategory()
    {
        Assert.Empty(PoetryGenreCatalog.ExpandForRequest(null));
        Assert.Empty(PoetryGenreCatalog.ExpandForRequest("   "));
        Assert.Equal(["宋词"], PoetryGenreCatalog.ExpandForRequest("宋词"));
        Assert.Equal(["未来体裁"], PoetryGenreCatalog.ExpandForRequest(" 未来体裁 "));
        var tang = PoetryGenreCatalog.ExpandForRequest("唐诗");
        Assert.Contains("五言绝句", tang);
        Assert.Contains("七言律诗", tang);
        Assert.Contains("乐府诗", tang);
        Assert.DoesNotContain("唐诗", tang);
    }
}
