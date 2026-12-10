namespace EDetection.Desktop.Services;

/// <summary>
/// Keeps the backdrop material names, legacy index mapping and support
/// fallback in one place.  The settings surface exposes the official English
/// material names and never advertises a recommended choice.
/// </summary>
public static class BackdropSupportPolicy
{
    public const string Mica = "Mica";

    public const string MicaAlt = "Mica Alt";

    public const string Acrylic = "Acrylic";

    public const string Solid = "Solid";

    public const string None = "None";

    /// <summary>
    /// Reads the legacy three-value setting.  Index 2 used to mean solid; the
    /// decision for this release is to treat it as Mica and let the support
    /// fallback pick a usable material.  Mica Alt did not exist in the legacy
    /// field, so older builds naturally downgrade it to Mica.
    /// </summary>
    public static string FromLegacyIndex(int index) => index == 1
        ? Acrylic
        : Mica;

    /// <summary>
    /// Dual-writes the compatibility index.  Mica Alt is written as Mica so a
    /// pre-Mica-Alt build still starts with a supported material.
    /// </summary>
    public static int ToLegacyIndex(string? material) =>
        NormalizeMaterial(material) == Acrylic ? 1 : 0;

    public static string NormalizeMaterial(string? material)
    {
        if (string.Equals(material, Acrylic, StringComparison.OrdinalIgnoreCase))
        {
            return Acrylic;
        }

        if (string.Equals(material, MicaAlt, StringComparison.OrdinalIgnoreCase))
        {
            return MicaAlt;
        }

        return Mica;
    }

    /// <summary>
    /// Resolves the material to apply on this machine.  When the selected
    /// controller is unavailable, <see cref="None"/> asks MainWindow to use the
    /// opaque page surface instead of silently showing a different material.
    /// </summary>
    public static string ResolveMode(
        string? material,
        bool micaSupported,
        bool acrylicSupported)
    {
        var normalized = NormalizeMaterial(material);
        return normalized switch
        {
            Acrylic => acrylicSupported ? Acrylic : None,
            _ => micaSupported ? normalized : None,
        };
    }

    public static string SupportText(bool micaSupported, bool acrylicSupported)
    {
        var support = (micaSupported, acrylicSupported) switch
        {
            (true, true) => "Mica、Mica Alt 与 Acrylic 可用。",
            (true, false) => "当前系统不支持 Acrylic；Mica 与 Mica Alt 可用。",
            (false, true) => "当前系统不支持 Mica 与 Mica Alt；Acrylic 可用。",
            (false, false) => "当前系统不支持 Mica、Mica Alt 与 Acrylic，窗口使用纯色背景。",
        };

        return support
            + "系统关闭透明效果、处于节电模式或启用高对比度时，也会自动回退纯色背景。";
    }
}
