using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class DetectionNumberBoxTextPolicyTests
{
    [Theory]
    [InlineData("354", 0, 1000, 354)]
    [InlineData(" 0.9 ", 0, 1, 0.9)]
    [InlineData("-12.5", -50, 200, -12.5)]
    [InlineData("1000", 0, 100000, 1000)]
    [InlineData("1e3", 0, 100000, 1000)]
    public void ParsesVisibleEditorTextWithinTheControlBounds(
        string text,
        double minimum,
        double maximum,
        double expected)
    {
        Assert.True(DetectionNumberBoxTextPolicy.TryParse(text, minimum, maximum, out var value));
        Assert.Equal(expected, value);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1001")]
    [InlineData("-1")]
    public void RejectsEmptyInvalidNonFiniteAndOutOfRangeText(string text)
    {
        Assert.False(DetectionNumberBoxTextPolicy.TryParse(text, 0, 1000, out _));
    }
}
