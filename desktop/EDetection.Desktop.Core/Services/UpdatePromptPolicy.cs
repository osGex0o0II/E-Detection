namespace EDetection.Desktop.Services;

/// <summary>
/// A ContentDialog needs a visible XamlRoot.  Checking only for a null root
/// still let a manual update check show a modal while the window was hidden to
/// the tray, leaving the operation stuck behind an invisible dialog.
/// </summary>
public static class UpdatePromptPolicy
{
    public static bool CanShow(
        bool isClosed,
        bool isHiddenToTray,
        bool appWindowVisible,
        bool isMinimized,
        bool hasXamlRoot) =>
        !isClosed && !isHiddenToTray && appWindowVisible && !isMinimized && hasXamlRoot;
}
