namespace EDetection.Desktop.Services;

/// <summary>
/// Keeps backdrop labels and fallback selection tied to the actual platform
/// support flags so an unsupported Mica entry is never advertised as the
/// recommended choice.
/// </summary>
public static class BackdropSupportPolicy
{
    public static int NormalizeIndex(int index, bool micaSupported, bool acrylicSupported)
    {
        if (index == 0 && !micaSupported)
        {
            return acrylicSupported ? 1 : 2;
        }

        if (index == 1 && !acrylicSupported)
        {
            return 2;
        }

        return Math.Clamp(index, 0, 2);
    }

    public static string MicaLabel(bool supported) => supported
        ? "云母（推荐）"
        : "云母（当前系统不支持）";

    public static string AcrylicLabel(bool supported) => supported
        ? "亚克力"
        : "亚克力（当前系统不支持）";

    public static string SupportText(bool micaSupported, bool acrylicSupported) =>
        micaSupported
            ? ""
            : acrylicSupported
                ? "当前系统不支持云母；可选择亚克力或纯色。"
                : "当前系统不支持云母与亚克力，窗口将使用纯色背景。";
}
