namespace EDetection.Desktop.Services;

/// <summary>
/// Pure debounce/generation state for detection-setting auto-save.  The view
/// model owns the dispatcher timer and the file write; this policy decides how
/// long to wait and whether a completed write still represents the latest
/// edit.  Keeping the state machine here makes the max-wait and generation
/// rules testable without WinUI.
/// </summary>
public sealed class DetectionSettingsAutoSavePolicy
{
    public const int DebounceMilliseconds = 450;

    public const int MaxDebounceMilliseconds = 2000;

    private long? _firstDirtyAt;
    private int _generation;

    public int Generation => _generation;

    public bool IsDirty => _firstDirtyAt.HasValue;

    /// <summary>
    /// Marks an edit and returns the delay until the next save attempt.  The
    /// delay is the shorter of the debounce and the remaining time before the
    /// two-second maximum wait, so continuous typing still saves.
    /// </summary>
    public int MarkDirty(long nowMilliseconds)
    {
        if (_firstDirtyAt is null)
        {
            _firstDirtyAt = nowMilliseconds;
        }

        _generation++;
        var elapsed = (int)Math.Max(0, nowMilliseconds - _firstDirtyAt.Value);
        var remaining = MaxDebounceMilliseconds - elapsed;
        return Math.Clamp(remaining, 1, DebounceMilliseconds);
    }

    public int BeginSave() => _generation;

    /// <summary>
    /// Accepts a completed save only when no newer edit arrived.  A late save
    /// leaves the dirty state in place so the newer edit is still persisted.
    /// </summary>
    public bool CompleteSave(int generation)
    {
        if (generation != _generation)
        {
            return false;
        }

        Reset();
        return true;
    }

    public void Reset()
    {
        _firstDirtyAt = null;
        // A reset is also a cancellation boundary (revert, import, run start or
        // shutdown).  Bumping the generation invalidates a save that started
        // before the reset so it cannot be mistaken for the latest edit.
        _generation++;
    }
}
