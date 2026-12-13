using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Public-domain lines used when the network cache is empty.  The built-in
/// catalog is deliberately larger than the visible rotation so an offline or
/// first-run install never falls back to the same line every time.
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
        new PoetryStatusSnapshot(
            "海内存知己，天涯若比邻。",
            "唐 · 王勃 · 送杜少府之任蜀州",
            true),
        new PoetryStatusSnapshot(
            "欲穷千里目，更上一层楼。",
            "唐 · 王之涣 · 登鹳雀楼",
            true),
        new PoetryStatusSnapshot(
            "沉舟侧畔千帆过，病树前头万木春。",
            "唐 · 刘禹锡 · 酬乐天扬州初逢席上见赠",
            true),
        new PoetryStatusSnapshot(
            "不畏浮云遮望眼，自缘身在最高层。",
            "北宋 · 王安石 · 登飞来峰",
            true),
        new PoetryStatusSnapshot(
            "问渠那得清如许？为有源头活水来。",
            "南宋 · 朱熹 · 观书有感",
            true),
        new PoetryStatusSnapshot(
            "纸上得来终觉浅，绝知此事要躬行。",
            "南宋 · 陆游 · 冬夜读书示子聿",
            true),
    ];

    /// <summary>
    /// Picks a random built-in line other than the one currently on screen.
    /// Rotation is intentionally not index-based: a restart with no network
    /// cache must not pin the same fallback every time.
    /// </summary>
    public static PoetryStatusSnapshot Next(string? lastShownText)
    {
        if (Poems.Count == 0)
        {
            return PoetryStatusSnapshot.Fallback;
        }

        var candidates = Poems
            .Where(poem => !string.Equals(poem.Text, lastShownText, StringComparison.Ordinal))
            .ToList();
        return candidates.Count == 0
            ? Poems[Random.Shared.Next(Poems.Count)]
            : candidates[Random.Shared.Next(candidates.Count)];
    }
}
