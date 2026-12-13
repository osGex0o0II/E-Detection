using System.Buffers.Binary;
using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class DesktopIconAssetTests
{
    private static readonly int[] ExpectedSizes =
    [
        16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256,
    ];

    [Theory]
    [InlineData("app.ico")]
    [InlineData("running.ico")]
    public void IcoCarriesEveryRequestedFrameAndPngDimensions(string fileName)
    {
        var bytes = File.ReadAllBytes(ReadAssetPath(fileName));

        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(0, 2)));
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(2, 2)));
        Assert.Equal(ExpectedSizes.Length, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(4, 2)));

        for (var index = 0; index < ExpectedSizes.Length; index++)
        {
            var entry = bytes.AsSpan(6 + index * 16, 16);
            var expected = ExpectedSizes[index];
            Assert.Equal(expected == 256 ? 0 : expected, entry[0]);
            Assert.Equal(expected == 256 ? 0 : expected, entry[1]);
            Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(entry[4..]));
            Assert.Equal(32, BinaryPrimitives.ReadUInt16LittleEndian(entry[6..]));

            var length = BinaryPrimitives.ReadInt32LittleEndian(entry[8..]);
            var offset = BinaryPrimitives.ReadInt32LittleEndian(entry[12..]);
            var png = bytes.AsSpan(offset, length);
            Assert.Equal(
                new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A },
                png[..8].ToArray());
            Assert.Equal(expected, BinaryPrimitives.ReadInt32BigEndian(png[16..20]));
            Assert.Equal(expected, BinaryPrimitives.ReadInt32BigEndian(png[20..24]));
        }
    }

    [Fact]
    public void SourceArtworkHasNoPlateAndUsesTheTwoBrandColours()
    {
        var svg = File.ReadAllText(ReadAssetPath("app-icon.svg"));
        var generator = File.ReadAllText(ReadRepoPath("eng/Generate-DesktopIcons.py"));

        Assert.DoesNotContain("#F8F8F8", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("fill=\"#FFF", svg, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("#242427", svg, StringComparison.Ordinal);
        Assert.Contains("#D13438", svg, StringComparison.Ordinal);
        Assert.Contains("SIZES = (16, 20, 24, 30, 32, 36, 40, 48, 60, 64, 72, 80, 96, 128, 256)", generator);
        Assert.Contains("WAVE_COLOR = (36, 36, 39, 255)", generator);
        Assert.Contains("DOT_COLOR = (209, 52, 56, 255)", generator);
        Assert.Contains("OUTLINE_COLOR = (243, 243, 243, 255)", generator);
    }

    [Fact]
    public void BrandMarkIsTheOnlyUiGeometryAndMatchesTheCanonicalArtwork()
    {
        var brandMark = ReadSource("desktop/EDetection.Desktop/Controls/BrandMark.xaml");
        var brandMarkCode = ReadSource("desktop/EDetection.Desktop/Controls/BrandMark.xaml.cs");
        var canonical = ReadSource("desktop/EDetection.Desktop/Assets/Icons/app-icon.svg");
        var docsLogo = ReadSource("docs/images/e-detection-logo.svg");
        var titleBar = ReadSource("desktop/EDetection.Desktop/Views/AppShellView.xaml");
        var about = ReadSource("desktop/EDetection.Desktop/Views/Settings/AboutSettingsSection.xaml");

        var expectedCanonicalPath = "28,150,70,150,98,74,132,198,160,106,176,150,228,150";
        Assert.Equal(expectedCanonicalPath, NormalizePath(canonical));
        Assert.Equal(expectedCanonicalPath, NormalizePath(docsLogo));

        // The in-app control is an optical 28-unit master, not the 256-unit
        // canonical geometry: at title-bar size the old scaled stroke blurred.
        Assert.Equal("2,15,7,15,10,6,14,21,18,10,20,15,26,15", NormalizePath(brandMark));
        Assert.Contains("Canvas Width=\"28\" Height=\"28\"", brandMark);
        Assert.Contains("StrokeThickness=\"2\"", brandMark);
        Assert.Contains("StrokeStartLineCap=\"Round\"", brandMark);
        Assert.Contains("StrokeEndLineCap=\"Round\"", brandMark);
        Assert.Contains("StrokeLineJoin=\"Round\"", brandMark);

        // Canonical 256-based dot: circle cx=218 cy=88 r=13 in both assets.
        Assert.Equal("218,88,13", NormalizeSvgDot(canonical));
        Assert.Equal("218,88,13", NormalizeSvgDot(docsLogo));
        Assert.Contains("Canvas.Left=\"23\"", brandMark);
        Assert.Contains("Canvas.Top=\"7\"", brandMark);
        Assert.Contains("Width=\"3\"", brandMark);
        Assert.Contains("Height=\"3\"", brandMark);

        Assert.Contains("nameof(Size)", brandMarkCode, StringComparison.Ordinal);
        Assert.Contains("nameof(ShowDot)", brandMarkCode, StringComparison.Ordinal);
        Assert.Contains("public double Size", brandMarkCode, StringComparison.Ordinal);
        Assert.Contains("public bool ShowDot", brandMarkCode, StringComparison.Ordinal);

        Assert.Matches(@"<(?:[\w]+:)?BrandMark\b[^>]*\bSize=""28""", titleBar);
        Assert.Matches(@"<(?:[\w]+:)?BrandMark\b[^>]*\bSize=""48""", about);
        foreach (var xaml in new[] { titleBar, about })
        {
            Assert.DoesNotContain("M30,90", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain("Canvas Width=\"160\"", xaml, StringComparison.Ordinal);
            Assert.DoesNotContain("ShowDot=\"False\"", xaml, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("<rect", docsLogo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#F8F8F8", docsLogo, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#E4E4E7", docsLogo, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("viewBox=\"0 0 256 256\"", docsLogo, StringComparison.Ordinal);
    }

    [Fact]
    public void BrandBrushesFollowLightDarkAndHighContrastThemes()
    {
        var common = ReadSource("desktop/EDetection.Desktop/Styles/Common.xaml");

        Assert.Equal(3, Regex.Matches(common, "x:Key=\"BrandMarkStrokeBrush\"").Count);
        Assert.Equal(3, Regex.Matches(common, "x:Key=\"BrandMarkDotBrush\"").Count);

        var light = ExtractThemeDictionary(common, "Light");
        var dark = ExtractThemeDictionary(common, "Dark");
        var highContrast = ExtractThemeDictionary(common, "HighContrast");

        Assert.Contains("x:Key=\"BrandMarkStrokeBrush\" Color=\"#242427\"", light);
        Assert.Contains("x:Key=\"BrandMarkDotBrush\" Color=\"#D13438\"", light);
        Assert.Contains("x:Key=\"BrandMarkStrokeBrush\" Color=\"#F3F3F3\"", dark);
        Assert.Contains("x:Key=\"BrandMarkDotBrush\" Color=\"#D13438\"", dark);
        Assert.Contains("x:Key=\"BrandMarkStrokeBrush\" Color=\"{ThemeResource SystemColorWindowTextColor}\"", highContrast);
        Assert.Contains("x:Key=\"BrandMarkDotBrush\" Color=\"{ThemeResource SystemColorHighlightColor}\"", highContrast);
    }

    [Fact]
    public void D13438LivesOnlyInTheThemeDictionary()
    {
        var desktopRoot = ReadRepoPath("desktop/EDetection.Desktop");
        foreach (var file in Directory.EnumerateFiles(desktopRoot, "*.xaml", SearchOption.AllDirectories))
        {
            if (file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                || file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            {
                continue;
            }

            if (string.Equals(Path.GetFileName(file), "Common.xaml", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var xaml = File.ReadAllText(file);
            Assert.DoesNotContain("#D13438", xaml, StringComparison.OrdinalIgnoreCase);
        }

        var common = ReadSource("desktop/EDetection.Desktop/Styles/Common.xaml");
        Assert.Equal(2, Regex.Matches(common, "#D13438", RegexOptions.IgnoreCase).Count);
    }

    private static string NormalizePath(string markup)
    {
        var match = Regex.Match(markup, @"\b(?:d|Data)=""(?<path>[^""]+)""");
        Assert.True(match.Success, "Expected an SVG path or XAML Path Data attribute.");
        return string.Join(
            ",",
            Regex.Matches(match.Groups["path"].Value, @"-?\d+(?:\.\d+)?")
                .Select(number => number.Value));
    }

    private static string NormalizeSvgDot(string markup)
    {
        var match = Regex.Match(
            markup,
            @"\bcx=""(?<cx>-?\d+(?:\.\d+)?)""\s+cy=""(?<cy>-?\d+(?:\.\d+)?)""\s+r=""(?<r>-?\d+(?:\.\d+)?)""");
        Assert.True(match.Success, "Expected an SVG circle with cx, cy and r.");
        return $"{match.Groups["cx"].Value},{match.Groups["cy"].Value},{match.Groups["r"].Value}";
    }

    private static string NormalizeBrandMarkDot(string markup)
    {
        var match = Regex.Match(
            markup,
            @"<Ellipse\b[^>]*\bCanvas\.Left=""(?<left>-?\d+(?:\.\d+)?)""[^>]*\bCanvas\.Top=""(?<top>-?\d+(?:\.\d+)?)""[^>]*\bWidth=""(?<width>-?\d+(?:\.\d+)?)""[^>]*\bHeight=""(?<height>-?\d+(?:\.\d+)?)""");
        Assert.True(match.Success, "Expected the BrandMark dot Ellipse.");
        var cx = double.Parse(match.Groups["left"].Value, System.Globalization.CultureInfo.InvariantCulture)
            + (double.Parse(match.Groups["width"].Value, System.Globalization.CultureInfo.InvariantCulture) / 2);
        var cy = double.Parse(match.Groups["top"].Value, System.Globalization.CultureInfo.InvariantCulture)
            + (double.Parse(match.Groups["height"].Value, System.Globalization.CultureInfo.InvariantCulture) / 2);
        var radius = double.Parse(match.Groups["width"].Value, System.Globalization.CultureInfo.InvariantCulture) / 2;
        return $"{cx:0},{cy:0},{radius:0}";
    }

    private static string ExtractThemeDictionary(string markup, string key)
    {
        var match = Regex.Match(
            markup,
            $@"<ResourceDictionary x:Key=""{Regex.Escape(key)}"">(?<body>[\s\S]*?)</ResourceDictionary>");
        Assert.True(match.Success, $"Expected the {key} theme dictionary.");
        return match.Groups["body"].Value;
    }

    private static string ReadSource(string relativePath) => File.ReadAllText(ReadRepoPath(relativePath));

    private static string ReadAssetPath(string fileName) =>
        ReadRepoPath("desktop/EDetection.Desktop/Assets/Icons/" + fileName);

    private static string ReadRepoPath(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
