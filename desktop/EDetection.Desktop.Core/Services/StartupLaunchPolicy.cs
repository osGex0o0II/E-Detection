namespace EDetection.Desktop.Services;

/// <summary>
/// Resolves whether the first window should be hidden after a launch.
/// <c>--background-startup</c> still makes a duplicate launch quiet, but it must
/// not override the saved "start hidden in tray" preference: the login
/// registration always passes that argument, and hiding unconditionally made
/// the preference ineffective.
/// </summary>
public static class StartupLaunchPolicy
{
    public static bool ShouldStartHidden(
        bool startupMinimizedArgument,
        bool startMinimizedToTray) =>
        startupMinimizedArgument || startMinimizedToTray;
}
