using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class AboutSettingsSourceTests
{
    [Fact]
    public void AboutSurfaceBindsVersionBuildSystemHardwareAndLinks()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        foreach (var binding in new[]
                 {
                     "About.ProductVersion",
                     "About.CommitText",
                     "About.ConfigurationText",
                     "About.BuildDateText",
                     "About.OsName",
                     "About.OsVersionText",
                     "About.OsBuildText",
                     "About.CpuName",
                     "About.CpuCores",
                     "About.Memory",
                     "About.Architecture",
                     "About.InstallMode",
                     "About.TechnicalDetails",
                 })
        {
            Assert.Contains($"{{Binding {binding}}}", xaml);
        }

        foreach (var id in new[]
                 {
                     "AboutVersionText",
                     "AboutBuildText",
                     "AboutOsText",
                     "AboutCpuText",
                     "AboutMemoryText",
                     "AboutArchitectureText",
                     "AboutInstallModeText",
                 })
        {
            Assert.Contains($"AutomationProperties.AutomationId=\"{id}\"", xaml);
        }

        Assert.Contains("https://github.com/osGex0o0II/E-Detection", xaml);
        Assert.Contains("https://github.com/osGex0o0II/E-Detection/issues", xaml);
        Assert.Contains("https://github.com/osGex0o0II/E-Detection/releases", xaml);
    }

    [Fact]
    public void AboutDiagnosticsExpanderKeepsTheExpectedAutomationNames()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");

        Assert.Contains("AutomationProperties.AutomationId=\"AboutDiagnosticsExpander\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"诊断\"", xaml);
        Assert.Contains("AutomationProperties.AutomationId=\"AboutTechnicalInfoExpander\"", xaml);
        Assert.Contains("Command=\"{Binding RefreshAboutDiagnosticsCommand}\"", xaml);
        Assert.Contains("AutomationProperties.Name=\"刷新诊断\"", xaml);
        Assert.Contains("Command=\"{Binding CopyDiagnosticsCommand}\"", xaml);
        Assert.Contains("private void RefreshAboutDiagnostics()", commands);
        Assert.Contains("RefreshDesktopHealth();", commands);
        Assert.Contains("About.Refresh();", commands);
    }

    [Fact]
    public void AboutDataIsLazyAndUsesRegistryMemoryCounterAndRuntimeInformation()
    {
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/AboutViewModel.cs");
        var responsive = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Responsive.cs");
        var codeBehind = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml.cs");
        var service = ReadSource("desktop/EDetection.Desktop.Core/Services/SystemInfoService.cs");

        Assert.Contains("EnsureLoadedAsync", viewModel);
        Assert.Contains("Task.Run(() => _systemInfo.GetSnapshot", viewModel);
        Assert.DoesNotContain("GetSnapshot(", codeBehind);
        Assert.Contains("AboutSection.EnsureLoaded();", responsive);
        Assert.Contains("Registry.LocalMachine", service);
        Assert.Contains("GlobalMemoryStatusEx", service);
        Assert.Contains("RuntimeInformation.OSArchitecture", service);
        Assert.Contains("Unknown = \"未知\"", service);
    }

    [Fact]
    public void AboutDoesNotUseWmiOrExposePersonalIdentifiers()
    {
        var sources = string.Join(
            "\n",
            ReadSource("desktop/EDetection.Desktop.Core/Services/SystemInfoService.cs"),
            ReadSource("desktop/EDetection.Desktop/ViewModels/AboutViewModel.cs"),
            ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml"));

        foreach (var forbidden in new[]
                 {
                     "System.Management",
                     "ManagementObject",
                     "Win32_ComputerSystem",
                     "Environment.UserName",
                     "Environment.MachineName",
                     "NetworkInterface",
                     "GetPhysicalAddress",
                     "SerialNumber",
                 })
        {
            Assert.DoesNotContain(forbidden, sources);
        }
    }

    [Fact]
    public void AboutSurfaceWrapsAndDoesNotUseFixedSizeRows()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        Assert.DoesNotMatch(@"\bWidth=""\d+""", xaml);
        Assert.DoesNotMatch(@"\bHeight=""\d+""", xaml);
        Assert.True(
            Regex.Matches(xaml, "TextWrapping=\"WrapWholeWords\"").Count >= 20,
            "About text rows must wrap at 200% text scaling.");
        Assert.Contains("IsTextSelectionEnabled=\"True\"", xaml);
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
