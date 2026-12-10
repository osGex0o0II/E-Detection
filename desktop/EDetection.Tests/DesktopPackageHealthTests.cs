using EDetection.Desktop.Services;
using IOPath = System.IO.Path;

namespace EDetection.Tests;

public sealed class DesktopPackageHealthTests
{
    [Fact]
    public void DevelopmentBuild_IgnoresMissingReleaseOnlyFiles()
    {
        using var root = new TemporaryPackage();
        root.Write("EDetection.runtimeconfig.dev.json");
        foreach (var file in CoreFiles)
        {
            root.Write(file);
        }

        var text = DesktopPackageHealth.BuildPackageText(root.Path);

        Assert.Equal("开发版运行（未检查发布附加文件）", text);
        Assert.DoesNotContain("应用文件不完整", text);
    }

    [Fact]
    public void DevelopmentBuild_MissingCoreFileReportsARebuild()
    {
        using var root = new TemporaryPackage();
        root.Write("EDetection.runtimeconfig.dev.json");

        var text = DesktopPackageHealth.BuildPackageText(root.Path);

        Assert.Equal("开发版文件不完整，请重新构建", text);
        Assert.DoesNotContain("请重新安装", text);
    }

    [Fact]
    public void PublishedBuild_MissingReleaseOnlyFileReportsIncomplete()
    {
        using var root = new TemporaryPackage();
        root.Write("EDetection.exe");

        var text = DesktopPackageHealth.BuildPackageText(root.Path);

        Assert.False(DesktopPackageHealth.IsDevelopmentBuild(root.Path));
        Assert.Equal("应用文件不完整，请重新安装", text);
    }

    private static readonly string[] CoreFiles =
    [
        "EDetection.exe",
        "EDetection.dll",
        "EDetection.NativeCore.dll",
        "EDetection.Desktop.Core.dll",
        IOPath.Combine("Assets", "Icons", "app.ico"),
        IOPath.Combine("Assets", "Icons", "running.ico"),
        "App.xbf",
        "MainWindow.xbf",
        "EDetection.pri",
        IOPath.Combine("Styles", "Common.xbf"),
        IOPath.Combine("Views", "AppShellView.xbf"),
        IOPath.Combine("Views", "DetectionWorkbenchView.xbf"),
        IOPath.Combine("Views", "RunSetupView.xbf"),
        IOPath.Combine("Views", "SettingsView.xbf"),
        IOPath.Combine("Views", "Settings", "AboutSettingsSection.xbf"),
        IOPath.Combine("Views", "Settings", "DetectionRulesSettingsSection.xbf"),
    ];

    private sealed class TemporaryPackage : IDisposable
    {
        public TemporaryPackage()
        {
            Path = IOPath.Combine(
                System.IO.Path.GetTempPath(),
                $"EDetectionPackageHealth-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Write(string relativePath)
        {
            var fullPath = IOPath.Combine(Path, relativePath);
            Directory.CreateDirectory(IOPath.GetDirectoryName(fullPath)!);
            File.WriteAllText(fullPath, "");
        }

        public void Dispose()
        {
            try
            {
                Directory.Delete(Path, recursive: true);
            }
            catch
            {
            }
        }
    }
}
