namespace EDetection.Desktop.Services;

public static class StartupLaunchPolicy
{
    public static bool ShouldStartHidden(bool backgroundStartup, bool startMinimizedToTray) =>
        backgroundStartup && startMinimizedToTray;
}
