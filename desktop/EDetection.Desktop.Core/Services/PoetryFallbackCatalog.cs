using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Public-domain lines used when the network cache is empty.  Rotation follows
/// the last text shown, so restarts and repeated hidden transitions do not
/// keep pinning the same fallback.
/// </summary>
public static class PoetryFallbackCatalog
{
    public static IReadOnlyList<PoetryStatusSnapshot> Poems { get; } =
    [
        PoetryStatusSnapshot.Fallback,
        new PoetryStatusSnapshot(
            "长风破浪会有时，直挂云帆济沧海。",
            "唐 · 李白 · 行路难",
            true),
        new PoetryStatusSnapshot(
            "会当凌绝顶，一览众山小。",
            "唐 · 杜甫 · 望岳",
            true),
        new PoetryStatusSnapshot(
            "千磨万击还坚劲，任尔东西南北风。",
            "清 · 郑燮 · 竹石",
            true),
    ];

    public static PoetryStatusSnapshot Next(string? lastShownText)
    {
        for (var index = 0; index < Poems.Count; index++)
        {
            if (string.Equals(Poems[index].Text, lastShownText, StringComparison.Ordinal))
            {
                return Poems[(index + 1) % Poems.Count];
            }
        }

        return Poems[0];
    }
}
