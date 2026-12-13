using System.Text.RegularExpressions;

namespace EDetection.Tests;

/// <summary>
/// The packaged ICO/SVG artwork stays canonical at 256 units; the WPF/WinUI
/// control is an optical 28-unit master that is rendered 1:1 at title-bar size.
/// These checks keep the two roles from drifting back into a scaled-down icon.
/// </summary>
public sealed class BrandMarkSourceTests
{
    [Fact]
    public void BrandMarkUsesTheTwentyEightDipOpticalMaster()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Controls/BrandMark.xaml");

        Assert.Contains("<Canvas Width=\"28\" Height=\"28\">", xaml);
        Assert.Contains(
            "Data=\"M2 15 L7 15 L10 6 L14 21 L18 10 L20 15 L26 15\"",
            xaml);
        Assert.Contains("Fill=\"Transparent\"", xaml);
        Assert.Contains("Stroke=\"{ThemeResource BrandMarkStrokeBrush}\"", xaml);
        Assert.Contains("StrokeThickness=\"2\"", xaml);
        Assert.Contains("StrokeStartLineCap=\"Round\"", xaml);
        Assert.Contains("StrokeEndLineCap=\"Round\"", xaml);
        Assert.Contains("StrokeLineJoin=\"Round\"", xaml);
        Assert.Contains("Canvas.Left=\"23\"", xaml);
        Assert.Contains("Canvas.Top=\"7\"", xaml);
        Assert.Contains("Width=\"3\"", xaml);
        Assert.Contains("Height=\"3\"", xaml);
        Assert.Contains("Fill=\"{ThemeResource BrandMarkDotBrush}\"", xaml);

        Assert.DoesNotContain("Canvas Width=\"256\"", xaml);
        Assert.DoesNotContain("StrokeThickness=\"18\"", xaml);
        Assert.DoesNotContain("M28 150", xaml);
    }

    [Fact]
    public void ApplySizeConstrainsTheControlAndTheViewbox()
    {
        var code = ReadSource("desktop/EDetection.Desktop/Controls/BrandMark.xaml.cs");

        Assert.Contains("Width = clamped;", code);
        Assert.Contains("Height = clamped;", code);
        Assert.Contains("BrandMarkViewbox.Width = clamped;", code);
        Assert.Contains("BrandMarkViewbox.Height = clamped;", code);
        Assert.Contains("public double Size", code);
        Assert.Contains("public bool ShowDot", code);
        Assert.Contains("new PropertyMetadata(28.0", code);
    }

    [Fact]
    public void TitleBarAndAboutKeepTheirAgreedSizesAndSpacing()
    {
        var shell = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        Assert.Matches(@"<controls:BrandMark Size=""28""", shell);
        Assert.Contains("Margin=\"16,0,0,0\"", shell);
        Assert.Contains("Spacing=\"8\"", shell);
        Assert.Matches(@"<localControls:BrandMark Size=""48""", about);
    }

    [Fact]
    public void CanonicalIconAndLogoSourcesRemainUntouched()
    {
        var svg = ReadSource("desktop/EDetection.Desktop/Assets/Icons/app-icon.svg");
        var docsLogo = ReadSource("docs/images/e-detection-logo.svg");

        foreach (var markup in new[] { svg, docsLogo })
        {
            Assert.Contains("viewBox=\"0 0 256 256\"", markup);
            Assert.Contains("28 150", Regex.Replace(markup, @"[,]", " ").Replace("L", " "));
        }

        Assert.Contains("218", svg);
        Assert.Contains("88", svg);
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(
                    directory.FullName,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
