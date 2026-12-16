using EDetection.Desktop.Services;
using IOPath = System.IO.Path;

namespace EDetection.Tests;

public sealed class DesktopPackageHealthTests
{
    [Fact]
    public void DevelopmentBuild_IgnoresMissingReleaseOnlyFiles()
    {
        using var root = new TemporaryPackage();
        root.Write("E-Detection.runtimeconfig.dev.json");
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
        root.Write("E-Detection.runtimeconfig.dev.json");

        var text = DesktopPackageHealth.BuildPackageText(root.Path);

        Assert.Equal("开发版文件不完整，请重新构建", text);
        Assert.DoesNotContain("请重新安装", text);
    }

    [Fact]
    public void PublishedBuild_MissingReleaseOnlyFileReportsIncomplete()
    {
        using var root = new TemporaryPackage();
        root.Write("E-Detection.exe");

        var text = DesktopPackageHealth.BuildPackageText(root.Path);

        Assert.False(DesktopPackageHealth.IsDevelopmentBuild(root.Path));
        Assert.Equal("应用文件不完整，请重新安装", text);
    }

    [Fact]
    public void DevelopmentBuild_MissingDomainOrInfrastructureAssemblyReportsIncomplete()
    {
        foreach (var missingFile in new[] { "EDetection.Domain.dll", "EDetection.Infrastructure.dll" })
        {
            using var root = new TemporaryPackage();
            root.Write("E-Detection.runtimeconfig.dev.json");
            foreach (var file in CoreFiles.Where(file => !string.Equals(file, missingFile, StringComparison.Ordinal)))
            {
                root.Write(file);
            }

            Assert.Equal("开发版文件不完整，请重新构建", DesktopPackageHealth.BuildPackageText(root.Path));
        }
    }

    [Fact]
    public void PublishedHealthListsStayAlignedWithThePackageScriptAndFixture()
    {
        var publishedFiles = new[]
        {
            "EDetection.Domain.dll",
            "EDetection.Infrastructure.dll",
            "DesktopUiAutomation.ps1",
        };
        var healthSource = ReadSource("desktop/EDetection.Desktop.Core/Services/DesktopPackageHealth.cs");
        var packageHealthSource = ReadSource("desktop/scripts/Test-DesktopPackageHealth.ps1");
        var fixtureSource = ReadSource("eng/Test-DesktopPackageHealthFixture.ps1");

        foreach (var file in publishedFiles)
        {
            var escaped = file.Replace("\\", "\\\\");
            Assert.Contains(escaped, healthSource, StringComparison.Ordinal);
            Assert.Contains(file, packageHealthSource, StringComparison.Ordinal);
            Assert.Contains(file, fixtureSource, StringComparison.Ordinal);
        }
    }

    private static readonly string[] CoreFiles =
    [
        "E-Detection.exe",
        "E-Detection.dll",
        "EDetection.NativeCore.dll",
        "EDetection.Desktop.Core.dll",
        "EDetection.Domain.dll",
        "EDetection.Infrastructure.dll",
        IOPath.Combine("Assets", "Icons", "app.ico"),
        IOPath.Combine("Assets", "Icons", "running.ico"),
        "App.xbf",
        "MainWindow.xbf",
        "E-Detection.pri",
        IOPath.Combine("Styles", "Common.xbf"),
        IOPath.Combine("Views", "AppShellView.xbf"),
        IOPath.Combine("Views", "DetectionWorkbenchView.xbf"),
        IOPath.Combine("Views", "RunSetupView.xbf"),
        IOPath.Combine("Views", "SettingsView.xbf"),
        IOPath.Combine("Views", "Settings", "AboutSettingsSection.xbf"),
        IOPath.Combine("Views", "Settings", "DetectionRulesSettingsSection.xbf"),
        IOPath.Combine("Views", "Settings", "PushChannelsSettingsSection.xbf"),
        IOPath.Combine("Controls", "PoetryStatusView.xbf"),
        IOPath.Combine("Controls", "InlineStatusRow.xbf"),
        IOPath.Combine("Controls", "BrandMark.xbf"),
    ];

    [Fact]
    public void RequiredXbfListsCoverEveryXamlSource()
    {
        var desktopRoot = IOPath.Combine(RepoRoot(), "desktop", "EDetection.Desktop");
        var xamlFiles = Directory
            .EnumerateFiles(desktopRoot, "*.xaml", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{IOPath.DirectorySeparatorChar}bin{IOPath.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !path.Contains($"{IOPath.DirectorySeparatorChar}obj{IOPath.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();
        var healthSource = ReadSource("desktop/EDetection.Desktop.Core/Services/DesktopPackageHealth.cs");
        var publishSource = ReadSource("eng/Publish-Desktop.ps1");
        var packageHealthSource = ReadSource("desktop/scripts/Test-DesktopPackageHealth.ps1");

        Assert.NotEmpty(xamlFiles);
        Assert.Contains("Filter *.xaml", publishSource, StringComparison.Ordinal);
        Assert.Contains("ChangeExtension($_, \".xbf\")", publishSource, StringComparison.Ordinal);
        foreach (var xaml in xamlFiles)
        {
            var relativeXbf = IOPath.GetRelativePath(desktopRoot, xaml);
            relativeXbf = IOPath.ChangeExtension(relativeXbf, ".xbf");
            Assert.Contains(
                relativeXbf.Replace("\\", "\\\\"),
                healthSource,
                StringComparison.Ordinal);
            Assert.Contains(relativeXbf, packageHealthSource, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static string RepoRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(IOPath.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }

    private static string ReadSource(string relativePath) =>
        File.ReadAllText(IOPath.Combine(
            RepoRoot(),
            relativePath.Replace('/', IOPath.DirectorySeparatorChar)));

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
