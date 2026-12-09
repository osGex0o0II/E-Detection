using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class AppInfoServiceTests
{
    [Fact]
    public void FormatDisplayVersionUsesSevenCharacterBuildHash()
    {
        const string fullVersion = "2.0.4+71c27b237399a9aac934a2343093824542ccbc5f";

        Assert.Equal("2.0.4+71c27b2", AppInfoService.FormatDisplayVersion(fullVersion));
        Assert.Equal("2.0.4", AppInfoService.FormatDisplayVersion("2.0.4"));
        Assert.Equal("2.0.4+abc", AppInfoService.FormatDisplayVersion("2.0.4+abc"));
        Assert.Equal("", AppInfoService.FormatDisplayVersion(""));
    }

    [Fact]
    public void FormatProductVersionDropsBuildMetadata()
    {
        const string fullVersion = "2.0.4+71c27b237399a9aac934a2343093824542ccbc5f";

        Assert.Equal("2.0.4", AppInfoService.FormatProductVersion(fullVersion));
        Assert.Equal("2.0.4", AppInfoService.FormatProductVersion("2.0.4"));
        Assert.Equal("2.0.4-rc.1", AppInfoService.FormatProductVersion("2.0.4-rc.1+abc"));
        Assert.Equal("", AppInfoService.FormatProductVersion(""));
    }

    [Fact]
    public void ParseReleaseInfoKeepsBuildMetadataAndIgnoresMalformedLines()
    {
        var values = AppInfoService.ParseReleaseInfo(
            "E-Detection\nVersion=2.0.4\nGitCommit=71c27b2\nGitCommitFull=71c27b237399a9aac934a2343093824542ccbc5f\n\nBroken\nConfiguration=Release");

        Assert.Equal("2.0.4", values["Version"]);
        Assert.Equal("71c27b2", values["GitCommit"]);
        Assert.Equal("71c27b237399a9aac934a2343093824542ccbc5f", values["GitCommitFull"]);
        Assert.Equal("Release", values["Configuration"]);
        Assert.DoesNotContain("E-Detection", values.Keys);
        Assert.DoesNotContain("Broken", values.Keys);
    }

    [Fact]
    public void GetBuildInfoPrefersPublishedReleaseInfo()
    {
        var directory = Path.Combine(Path.GetTempPath(), "e-detection-build-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.WriteAllText(
                Path.Combine(directory, "release-info.txt"),
                "Version=2.0.4\nConfiguration=Release\nGitCommit=71c27b2\nGitCommitFull=71c27b237399a9aac934a2343093824542ccbc5f\nPublishedAt=2026-12-09 12:34:56 +08:00\n");

            var service = new AppInfoService();
            var build = service.GetBuildInfo(typeof(AppInfoServiceTests).Assembly, directory);
            var assemblyVersion = AppInfoService.FormatProductVersion(
                service.GetInfo(typeof(AppInfoServiceTests).Assembly).Version);

            Assert.Equal(assemblyVersion, build.ProductVersion);
            Assert.Equal("71c27b237399a9aac934a2343093824542ccbc5f", build.Commit);
            Assert.Equal("71c27b2", build.ShortCommit);
            Assert.Equal("Release", build.Configuration);
            Assert.Equal("2026-12-09 12:34:56 +08:00", build.BuildDate);
            Assert.Contains("+71c27b2", build.DisplayVersion);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
