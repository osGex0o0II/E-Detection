namespace EDetection.Desktop.Models;

/// <summary>
/// Hardware and operating-system facts shown in the About page.  The snapshot
/// deliberately contains no user name, device name, network address, serial
/// number or other personal identifier.
/// </summary>
public sealed record SystemInfoSnapshot(
    BuildInfo Build,
    string OsName,
    string OsVersion,
    string OsBuild,
    string Architecture,
    string CpuName,
    string CpuCores,
    string Memory,
    string InstallMode,
    string TechnicalDetails);
