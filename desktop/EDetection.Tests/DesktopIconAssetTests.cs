using System.Buffers.Binary;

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
