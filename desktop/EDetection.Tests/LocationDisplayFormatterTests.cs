using EDetection.NativeCore.Models;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class LocationDisplayFormatterTests
{
    [Fact]
    public void TopLevelUsesTheInputLeafWithTheTopLevelSuffix()
    {
        var location = LocationDisplayFormatter.FormatLocation(
            @"C:\Temp\电力监控系统临时文件夹",
            "1TM4-2026-11-16.csv",
            "1TM4");

        Assert.Equal("电力监控系统临时文件夹（顶层） · 1TM4", location);
    }

    [Fact]
    public void RelativeSubdirectoriesAreJoinedToTheInputLeaf()
    {
        var location = LocationDisplayFormatter.FormatLocation(
            @"C:\Temp\数据中心",
            "1号配电房/1TM4.csv",
            "1TM4");

        Assert.Equal("数据中心/1号配电房 · 1TM4", location);
    }

    [Fact]
    public void OnlyTwoSubdirectorySegmentsAreDisplayed()
    {
        var location = LocationDisplayFormatter.FormatLocation(
            @"C:\Temp\数据中心",
            "一层/二号配电房/三号柜/1TM4.csv",
            "1TM4");

        Assert.Equal("数据中心/一层/二号配电房 · 1TM4", location);
    }

    [Fact]
    public void AbsoluteUncAndTraversalSegmentsNeverLeak()
    {
        var absolute = LocationDisplayFormatter.FormatLocation(
            @"D:\data\数据中心",
            @"D:\data\数据中心\1号配电房\1TM4.csv",
            "1TM4");
        var unc = LocationDisplayFormatter.FormatLocation(
            @"\\server\share\数据中心",
            @"..\..\1号配电房\1TM4.csv",
            "1TM4");

        Assert.Equal("数据中心（顶层） · 1TM4", absolute);
        Assert.Equal("数据中心/1号配电房 · 1TM4", unc);
        Assert.DoesNotContain("D:", absolute, StringComparison.Ordinal);
        Assert.DoesNotContain(@"\\", unc, StringComparison.Ordinal);
        Assert.DoesNotContain("..", unc, StringComparison.Ordinal);
    }

    [Fact]
    public void ExplicitAliasAppendsTheRawDeviceId()
    {
        Assert.Equal(
            "4号变压器（1TM4）",
            LocationDisplayFormatter.FormatDevice("1TM4", "4号变压器"));
        Assert.Equal("1TM4", LocationDisplayFormatter.FormatDevice("1TM4"));
    }

    [Fact]
    public void NativeRootMarkerAndEmptyInputsFallBackReadably()
    {
        Assert.Equal(
            "电力监控系统临时文件夹（顶层） · 未知设备",
            LocationDisplayFormatter.FormatLocation(
                @"C:\Temp\电力监控系统临时文件夹",
                "1TM4.csv",
                null,
                "根目录"));
        Assert.Equal(
            "输入目录（顶层） · 1TM4",
            LocationDisplayFormatter.FormatLocation(null, null, "1TM4"));
    }

    [Fact]
    public void DeviceSummaryNoLongerPrintsTheNativeRootMarker()
    {
        var summary = new ReportDeviceSummary
        {
            Building = "根目录",
            DevicePath = "根目录",
            Transformer = "1TM4",
            Priority = "高",
            HighestSeverity = "高",
            AnomalyRecords = 3,
        };

        Assert.Equal("1TM4", summary.Title);
        Assert.DoesNotContain("根目录", summary.Subtitle, StringComparison.Ordinal);
    }

    [Fact]
    public void TopLevelFileUsesTheBusinessPrefixInsteadOfTheSourceFileName()
    {
        const string sourceFile = "数据中心1TM4变压器运行日报_2026_12_12.csv";

        Assert.Equal(
            "数据中心",
            LocationDisplayFormatter.FormatBusinessLocation(
                sourceFile,
                sourceFile,
                "根目录",
                "1TM4"));
        Assert.Equal(
            "数据中心 - 1TM4",
            LocationDisplayFormatter.FormatBusinessDevice(
                sourceFile,
                sourceFile,
                "根目录",
                "1TM4"));
    }

    [Fact]
    public void TopLevelBusinessPrefixStripsDateTokensAnywhereInThePrefix()
    {
        const string first = "数据中心_2026-07-12_1TM4变压器运行日报.csv";
        const string second = "数据中心_2026年7月13日_1TM4变压器运行日报.csv";

        Assert.Equal(
            "数据中心 - 1TM4",
            LocationDisplayFormatter.FormatBusinessDevice(first, first, "根目录", "1TM4"));
        Assert.Equal(
            "数据中心 - 1TM4",
            LocationDisplayFormatter.FormatBusinessDevice(second, second, "根目录", "1TM4"));
        Assert.Equal(
            "00000001_数据中心",
            LocationDisplayFormatter.FormatBusinessLocation(
                "00000001_数据中心1TM4.csv",
                "00000001_数据中心1TM4.csv",
                "根目录",
                "1TM4"));
    }

    [Fact]
    public void NestedFileUsesItsRelativeDirectoryAndTheHyphenIdentity()
    {
        Assert.Equal(
            "数据中心/1号配电房 - 1TM4",
            LocationDisplayFormatter.FormatBusinessDevice(
                "1TM4.csv",
                "数据中心/1号配电房/1TM4.csv",
                "根目录",
                "1TM4"));
    }

    [Fact]
    public void DeviceSummaryCanShowBusinessLocationAndDevice()
    {
        var summary = new ReportDeviceSummary
        {
            Building = "数据中心",
            BusinessLocation = "数据中心",
            Transformer = "1TM4",
            Priority = "高",
            HighestSeverity = "高",
            AnomalyRecords = 3,
        };

        Assert.Equal("数据中心 - 1TM4", summary.Title);
    }
}
