using System.Runtime.InteropServices;
using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class SystemInfoServiceTests
{
    [Fact]
    public void FormatMemoryUsesOneDecimalGigabytesAndUnknownForZero()
    {
        Assert.Equal("32 GB", SystemInfoService.FormatMemory(32UL * 1024 * 1024 * 1024));
        Assert.Equal("31.8 GB", SystemInfoService.FormatMemory(34_144_000_000));
        Assert.Equal("未知", SystemInfoService.FormatMemory(0));
    }

    [Fact]
    public void NormalizeWindowsProductNameUpgradesWindows10RegistryLabelForWindows11Builds()
    {
        Assert.Equal("Windows 11 专业版", SystemInfoService.NormalizeWindowsProductName("Windows 10 专业版", 22631));
        Assert.Equal("Windows 10 专业版", SystemInfoService.NormalizeWindowsProductName("Windows 10 专业版", 19045));
        Assert.Equal("Windows Server 2025", SystemInfoService.NormalizeWindowsProductName("Windows Server 2025", 26100));
        Assert.Equal("未知", SystemInfoService.NormalizeWindowsProductName("", 26100));
    }

    [Fact]
    public void FormatBuildNumberAppendsUbrOnlyWhenPresent()
    {
        Assert.Equal("26100.3915", SystemInfoService.FormatBuildNumber("26100", 3915));
        Assert.Equal("26100", SystemInfoService.FormatBuildNumber("26100", 0));
        Assert.Equal("未知", SystemInfoService.FormatBuildNumber("", 3915));
    }

    [Fact]
    public void ArchitectureAndProcessorCountUseReadableChineseLabels()
    {
        Assert.Equal("64 位（x64）", SystemInfoService.FormatArchitecture(Architecture.X64));
        Assert.Equal("64 位（ARM64）", SystemInfoService.FormatArchitecture(Architecture.Arm64));
        Assert.Equal("16 个逻辑处理器", SystemInfoService.FormatProcessorCount(16));
        Assert.Equal("未知", SystemInfoService.FormatProcessorCount(0));
    }
}
