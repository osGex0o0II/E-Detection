namespace EDetection.Desktop.Services;

/// <summary>
/// Built-in list of poetry genres verified against the service's
/// <c>/api/types</c> response.  The list is embedded so the optional strip
/// never performs a network call just to populate a dropdown.
/// </summary>
public static class PoetryGenreCatalog
{
    public const string RandomOption = "全部体裁（随机）";

    // "唐诗" is a category in /api/types, not a leaf type in the current
    // random endpoint.  Expanding it to the concrete Tang forms keeps the
    // user-facing option working against both the legacy and v1 endpoints.
    private static readonly string[] TangPoemTypes =
    [
        "五言绝句",
        "七言绝句",
        "五言律诗",
        "七言律诗",
        "五言古诗",
        "七言古诗",
        "乐府诗",
    ];

    public static IReadOnlyList<string> Genres { get; } =
    [
        "唐诗",
        "五言绝句",
        "七言绝句",
        "五言律诗",
        "七言律诗",
        "乐府诗",
        "宋词",
        "五代词",
        "元曲",
        "诗经",
        "论语",
        "楚辞",
        "四书五经",
    ];

    public static IReadOnlyList<string> DisplayOptions { get; } =
        new[] { RandomOption }.Concat(Genres).ToArray();

    public static int IndexOf(string? genre)
    {
        var normalized = Normalize(genre);
        if (normalized.Length == 0)
        {
            return 0;
        }

        for (var index = 0; index < Genres.Count; index++)
        {
            if (string.Equals(Genres[index], normalized, StringComparison.Ordinal))
            {
                return index + 1;
            }
        }

        return 0;
    }

    public static string GenreAt(int index)
    {
        if (index <= 0 || index > Genres.Count)
        {
            return "";
        }

        return Genres[index - 1];
    }

    /// <summary>
    /// Returns the canonical genre name for a stored value, or an empty string
    /// for "random"/unknown values.  Unknown values are cleared so an old or
    /// hand-edited settings file cannot pin the strip to a type the service
    /// does not know.
    /// </summary>
    public static string Normalize(string? genre)
    {
        if (string.IsNullOrWhiteSpace(genre))
        {
            return "";
        }

        var trimmed = genre.Trim();
        foreach (var candidate in Genres)
        {
            if (string.Equals(candidate, trimmed, StringComparison.Ordinal))
            {
                return candidate;
            }
        }

        return "";
    }

    /// <summary>
    /// The query values for the selected genre.  Most genres map to one type;
    /// the "唐诗" category maps to its concrete forms until the service
    /// exposes category filtering on the random endpoint.  Unknown non-empty
    /// names are passed through so a future /api/types addition keeps working
    /// without an app update.
    /// </summary>
    public static IReadOnlyList<string> ExpandForRequest(string? genre)
    {
        if (string.IsNullOrWhiteSpace(genre))
        {
            return [];
        }

        var trimmed = genre.Trim();
        return string.Equals(trimmed, "唐诗", StringComparison.Ordinal)
            ? TangPoemTypes
            : [trimmed];
    }
}
