using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using EDetection.Desktop.Models;
using Microsoft.Win32;

namespace EDetection.Desktop.Services;

public sealed class SystemInfoService
{
    public const string Unknown = "未知";

    private const string WindowsVersionKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
    private const string ProcessorKey = @"HARDWARE\DESCRIPTION\System\CentralProcessor\0";
    private const string AppPathsKey = @"Software\Microsoft\Windows\CurrentVersion\App Paths\E-Detection.exe";
    private const double BytesPerGigabyte = 1024d * 1024d * 1024d;

    private readonly AppInfoService _appInfo;

    public SystemInfoService(AppInfoService? appInfo = null)
    {
        _appInfo = appInfo ?? new AppInfoService();
    }

    public SystemInfoSnapshot GetSnapshot(Assembly? hostAssembly = null)
    {
        var build = _appInfo.GetBuildInfo(hostAssembly);
        var osName = ReadWindowsProductName();
        var osVersion = ReadWindowsDisplayVersion();
        var osBuild = ReadWindowsBuild();
        var architecture = FormatArchitecture(RuntimeInformation.OSArchitecture);
        var cpuName = ReadProcessorName();
        var cpuCores = FormatProcessorCount(Environment.ProcessorCount);
        var memory = ReadTotalMemory();
        var installMode = ReadInstallMode();

        return new SystemInfoSnapshot(
            build,
            osName,
            osVersion,
            osBuild,
            architecture,
            cpuName,
            cpuCores,
            memory,
            installMode,
            BuildTechnicalDetails(build, installMode));
    }

    public static string NormalizeWindowsProductName(string? productName, int buildNumber)
    {
        if (string.IsNullOrWhiteSpace(productName))
        {
            return Unknown;
        }

        var normalized = productName.Trim();
        if (buildNumber >= 22000
            && normalized.StartsWith("Windows 10", StringComparison.OrdinalIgnoreCase))
        {
            normalized = "Windows 11" + normalized["Windows 10".Length..];
        }

        return normalized;
    }

    public static string FormatBuildNumber(string? build, uint updateBuildRevision)
    {
        if (string.IsNullOrWhiteSpace(build))
        {
            return Unknown;
        }

        var trimmed = build.Trim();
        return updateBuildRevision > 0
            ? $"{trimmed}.{updateBuildRevision.ToString(CultureInfo.InvariantCulture)}"
            : trimmed;
    }

    public static string FormatMemory(ulong totalBytes)
    {
        if (totalBytes == 0)
        {
            return Unknown;
        }

        var gigabytes = totalBytes / BytesPerGigabyte;
        return $"{gigabytes.ToString("0.#", CultureInfo.InvariantCulture)} GB";
    }

    public static string FormatArchitecture(Architecture architecture) => architecture switch
    {
        Architecture.X64 => "64 位（x64）",
        Architecture.Arm64 => "64 位（ARM64）",
        Architecture.X86 => "32 位（x86）",
        Architecture.Arm => "32 位（ARM）",
        _ => Unknown,
    };

    public static string FormatProcessorCount(int logicalProcessorCount) =>
        logicalProcessorCount > 0
            ? $"{logicalProcessorCount.ToString(CultureInfo.InvariantCulture)} 个逻辑处理器"
            : Unknown;

    private static string ReadWindowsProductName()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Unknown;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(WindowsVersionKey, writable: false);
            var productName = key?.GetValue("ProductName") as string;
            var buildText = key?.GetValue("CurrentBuildNumber") as string;
            _ = int.TryParse(buildText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var build);
            return NormalizeWindowsProductName(productName, build);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                   or UnauthorizedAccessException
                                   or IOException)
        {
            return Unknown;
        }
    }

    private static string ReadWindowsDisplayVersion()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Unknown;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(WindowsVersionKey, writable: false);
            return key?.GetValue("DisplayVersion") as string is { Length: > 0 } version
                ? version.Trim()
                : Unknown;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                   or UnauthorizedAccessException
                                   or IOException)
        {
            return Unknown;
        }
    }

    private static string ReadWindowsBuild()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Unknown;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(WindowsVersionKey, writable: false);
            var build = key?.GetValue("CurrentBuildNumber") as string;
            var ubr = key?.GetValue("UBR") switch
            {
                int value => (uint)value,
                long value when value is >= 0 and <= uint.MaxValue => (uint)value,
                _ => 0u,
            };
            return FormatBuildNumber(build, ubr);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                   or UnauthorizedAccessException
                                   or IOException)
        {
            return Unknown;
        }
    }

    private static string ReadProcessorName()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Unknown;
        }

        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(ProcessorKey, writable: false);
            return key?.GetValue("ProcessorNameString") as string is { Length: > 0 } name
                ? name.Trim()
                : Unknown;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                   or UnauthorizedAccessException
                                   or IOException)
        {
            return Unknown;
        }
    }

    private static string ReadTotalMemory()
    {
        try
        {
            var status = new MemoryStatusEx
            {
                Length = (uint)Marshal.SizeOf<MemoryStatusEx>(),
            };
            return GlobalMemoryStatusEx(ref status)
                ? FormatMemory(status.TotalPhysicalMemory)
                : Unknown;
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return Unknown;
        }
    }

    private static string ReadInstallMode()
    {
        if (!OperatingSystem.IsWindows())
        {
            return Unknown;
        }

        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AppPathsKey, writable: false);
            var registeredPath = key?.GetValue(null) as string;
            var processPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(registeredPath) || string.IsNullOrWhiteSpace(processPath))
            {
                return "便携版";
            }

            return string.Equals(
                Path.GetFullPath(registeredPath),
                Path.GetFullPath(processPath),
                StringComparison.OrdinalIgnoreCase)
                ? "安装版"
                : "便携版";
        }
        catch (Exception ex) when (ex is System.Security.SecurityException
                                   or UnauthorizedAccessException
                                   or IOException
                                   or ArgumentException
                                   or NotSupportedException)
        {
            return Unknown;
        }
    }

    private static string BuildTechnicalDetails(BuildInfo build, string installMode)
    {
        var lines = new[]
        {
            $"产品版本: {build.ProductVersion}",
            $"显示版本: {build.DisplayVersion}",
            $"构建提交: {build.Commit}",
            $"构建配置: {build.Configuration}",
            $"构建日期: {build.BuildDate}",
            $"运行时: {build.Runtime}",
            $"进程架构: {build.ProcessArchitecture}",
            $"安装方式: {installMode}",
            $"安装位置: {AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)}",
        };

        return string.Join(Environment.NewLine, lines);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysicalMemory;
        public ulong AvailablePhysicalMemory;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }
}
