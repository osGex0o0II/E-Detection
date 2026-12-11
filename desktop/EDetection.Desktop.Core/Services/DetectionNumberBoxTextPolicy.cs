namespace EDetection.Desktop.Services;

/// <summary>
/// Parses the text of a NumberBox editor without waiting for the control to
/// commit on focus loss.  WinUI NumberBox only updates <c>Value</c> when the
/// user presses Enter or leaves the control, so a window close/tray hide can
/// otherwise discard the visible text.
/// </summary>
public static class DetectionNumberBoxTextPolicy
{
    private const System.Globalization.NumberStyles NumberStyles =
        System.Globalization.NumberStyles.Float
        | System.Globalization.NumberStyles.AllowThousands;

    /// <summary>
    /// Parses a NumberBox editor value using the current culture first and the
    /// invariant culture as a fallback.  Non-finite values and values outside
    /// the control's own minimum/maximum are rejected so the platform can keep
    /// its normal invalid-input overwrite behaviour.
    /// </summary>
    public static bool TryParse(
        string? text,
        double minimum,
        double maximum,
        out double value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        if (!double.TryParse(
                text,
                NumberStyles,
                System.Globalization.CultureInfo.CurrentCulture,
                out var parsed)
            && !double.TryParse(
                text,
                NumberStyles,
                System.Globalization.CultureInfo.InvariantCulture,
                out parsed))
        {
            return false;
        }

        if (!double.IsFinite(parsed)
            || parsed < minimum
            || parsed > maximum)
        {
            return false;
        }

        value = parsed;
        return true;
    }
}
