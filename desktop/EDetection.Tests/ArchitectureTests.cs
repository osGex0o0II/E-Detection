using System.Reflection;
using EDetection.Desktop.Services;
using EDetection.Domain;
using EDetection.Infrastructure;

namespace EDetection.Tests;

public sealed class ArchitectureTests
{
    [Fact]
    public void SourceTreeKeepsProjectBoundariesAndFileSizeLimits()
    {
        var desktop = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../.."));
        var root = Directory.GetParent(desktop)!.FullName;
        foreach (var file in new[] { "Directory.Build.props", "Directory.Packages.props" })
            Assert.True(File.Exists(Path.Combine(root, file)), file);
        foreach (var project in Directory.EnumerateFiles(desktop, "*.csproj", SearchOption.AllDirectories))
            Assert.DoesNotMatch(@"(?i)PackageReference[^>]*\bVersion=", File.ReadAllText(project));
        foreach (var name in new[] { "EDetection.Domain", "EDetection.Desktop.Core" })
            Assert.DoesNotMatch(@"(?i)Microsoft\.WindowsAppSDK|Microsoft\.WinUI|UseWinUI",
                File.ReadAllText(Path.Combine(desktop, name, name + ".csproj")));
        var ui = Path.Combine(desktop, "EDetection.Desktop");
        var views = Path.Combine(ui, "Views");
        var models = Path.Combine(ui, "ViewModels");
        var services = Path.Combine(desktop, "EDetection.NativeCore", "Services");
        static void Check(string file, int max)
        {
            var size = File.ReadLines(file).Count();
            Assert.True(size <= max, $"{file} has {size} lines, limit {max}");
        }
        Check(Path.Combine(models, "MainViewModel.cs"), 600);
        Check(Path.Combine(services, "NativeDetectionBackendService.cs"), 120);
        foreach (var file in Directory.EnumerateFiles(views, "SettingsView*.cs")
            .Concat(Directory.EnumerateFiles(Path.Combine(views, "Settings"), "*.cs")))
            Check(file, 450);
        foreach (var file in Directory.EnumerateFiles(models, "MainViewModel*.cs"))
            Check(file, 800);
        foreach (var file in Directory.EnumerateFiles(services, "*.cs"))
        {
            Assert.DoesNotMatch(@"(?i)^NativeDetectionBackendService\..+\.cs$", Path.GetFileName(file));
            Check(file, 800);
        }
    }

    [Fact]
    public void Domain_DoesNotReferenceWinUI()
    {
        AssertNoWinUI(typeof(DomainAssemblyMarker).Assembly);
    }

    [Fact]
    public void Infrastructure_DoesNotReferenceWinUI()
    {
        AssertNoWinUI(typeof(InfrastructureAssemblyMarker).Assembly);
    }

    [Fact]
    public void Application_DoesNotReferenceWinUI()
    {
        AssertNoWinUI(typeof(SettingsService).Assembly);
    }

    private static void AssertNoWinUI(Assembly assembly)
    {
        var references = assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .ToArray();

        Assert.DoesNotContain("Microsoft.WinUI", references);
        Assert.DoesNotContain("Microsoft.WindowsAppSDK", references);
    }
}
