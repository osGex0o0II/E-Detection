using Microsoft.Win32;

namespace EDetection.Desktop.Services;

internal static class InstallerMaintenance
{
    private const string CurrentVersion = @"Software\Microsoft\Windows\CurrentVersion\";

    public static void Run(bool uninstall)
    {
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("无法确定程序路径。");
        var legacy = Path.Combine(AppContext.BaseDirectory, "EDetection.exe");
        Attempt("Run entry", () =>
        {
            using var key = Registry.CurrentUser.OpenSubKey(CurrentVersion + "Run", writable: true);
            if (key?.GetValue("EDetection") is not string value) return;
            var command = $"\"{legacy}\" {App.BackgroundStartupArgument}";
            var replacement = $"\"{current}\" {App.BackgroundStartupArgument}";
            if (!uninstall && value.Equals(command, StringComparison.OrdinalIgnoreCase))
                key.SetValue("EDetection", replacement);
            if (uninstall && (value.Equals(replacement, StringComparison.OrdinalIgnoreCase)
                || value.Equals(command, StringComparison.OrdinalIgnoreCase)))
                key.DeleteValue("EDetection", throwOnMissingValue: false);
        });
        Attempt("Legacy app path", () =>
        {
            const string path = CurrentVersion + @"App Paths\EDetection.exe";
            using var key = Registry.CurrentUser.OpenSubKey(path);
            if (key?.GetValue("") is string target && target.Equals(legacy, StringComparison.OrdinalIgnoreCase)
                && key.SubKeyCount == 0 && key.GetValueNames().All(n => n == "" || n.Equals("Path", StringComparison.OrdinalIgnoreCase)))
                Registry.CurrentUser.DeleteSubKey(path, throwOnMissingSubKey: false);
        });
        Attempt("Scheduled startup", () => TaskSchedulerStartupIntegrationProvider.Maintain(current, legacy, uninstall));
        if (uninstall) Attempt("Credential cleanup", LegacyCredentialMigrator.RemoveLegacyCredentials);
    }

    private static void Attempt(string operation, Action action)
    {
        try { action(); }
        catch (Exception ex) { StartupDiagnostics.WriteException(operation, ex); }
    }
}
