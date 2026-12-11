namespace EDetection.Desktop.Services;

/// <summary>
/// What a window close request should do after visible edits have been
/// committed and the detection config flushed.
/// </summary>
public enum ShellCloseAction
{
    /// <summary>Let the window close; a confirmed exit never hides.</summary>
    Exit,

    /// <summary>Cancel this close and show the running/dirty confirmation.</summary>
    PromptForUnsavedWork,

    /// <summary>Cancel this close and hide the window to the notification area.</summary>
    HideToTray,
}

/// <summary>
/// Pure close/tray state machine.  The WinUI window owns the flags and the
/// dialog, but the decision lives here so a regression can be caught without
/// an interactive desktop or a notification area.
/// </summary>
public static class ShellClosePolicy
{
    public static ShellCloseAction Resolve(
        bool closeConfirmed,
        bool exitRequested,
        bool isRunning,
        bool isDetectionConfigDirty,
        bool closeToTrayOnClose)
    {
        // A tray Exit or a window close during a run/dirty state still asks
        // first.  Only a confirmed prompt may skip the question.
        if (!closeConfirmed && (isRunning || isDetectionConfigDirty))
        {
            return ShellCloseAction.PromptForUnsavedWork;
        }

        // After confirmation the second Closing carries exitRequested=true and
        // must exit even when closeToTrayOnClose is enabled.
        if (exitRequested || !closeToTrayOnClose)
        {
            return ShellCloseAction.Exit;
        }

        return ShellCloseAction.HideToTray;
    }
}
