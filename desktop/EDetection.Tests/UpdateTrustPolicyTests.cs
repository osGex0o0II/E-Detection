using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdateTrustPolicyTests
{
    [Theory]
    [InlineData("E-Detection-Setup.exe", true)]
    [InlineData("e-detection-setup.exe", true)]
    [InlineData("EDetection-Setup-win-arm64.exe", false)]
    [InlineData("E-Detection-Setup-portable.exe", false)]
    [InlineData("EDetection-Setup-win-x64.exe", false)]
    [InlineData("E-Detection.exe", false)]
    [InlineData("other.exe", false)]
    public void OnlyTheExactInstallerNameIsAccepted(string name, bool expected)
    {
        Assert.Equal(expected, UpdateTrustPolicy.IsInstallerName(name));
    }

    [Theory]
    [InlineData("sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]
    [InlineData("sha256:abc", false)]
    [InlineData("", false)]
    [InlineData("sha1:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", false)]
    public void DigestMustBeACompleteSha256(string digest, bool expected)
    {
        Assert.Equal(expected, UpdateTrustPolicy.TryParseSha256(digest, out _));
    }

    [Fact]
    public void ChecksumTextPrefersTheInstallersLine()
    {
        var first = new string('A', 64);
        var second = new string('B', 64);
        var text = $"""
            {first}  other.exe
            {second}  E-Detection-Setup.exe
            """;

        Assert.True(UpdateTrustPolicy.TryParseChecksumText(
            text,
            UpdateTestData.InstallerName,
            out var digest));
        Assert.Equal(second, digest);
    }

    [Theory]
    [InlineData("https://github.com/osGex0o0II/E-Detection/releases/download/v2.0.5/E-Detection-Setup.exe", true)]
    [InlineData("https://github.com/osGex0o0II/E-Detection/releases/download/v2.0.5/Other.exe", false)]
    [InlineData("https://example.test/E-Detection-Setup.exe", false)]
    [InlineData("http://github.com/osGex0o0II/E-Detection/releases/download/v2.0.5/E-Detection-Setup.exe", false)]
    public void OnlyOfficialHttpsAssetsAreEligible(string url, bool expected)
    {
        Assert.Equal(
            expected,
            UpdateTrustPolicy.TryGetOfficialInstallerUri(url, out _));
    }

    [Fact]
    public void AutoDownloadRequiresSizeExactNameOfficialUrlAndDigest()
    {
        var metadata = UpdateTestData.Metadata(
            size: 10,
            digest: "sha256:AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA");
        Assert.True(UpdateTrustPolicy.CanAutoDownload(metadata));
        Assert.False(UpdateTrustPolicy.CanAutoDownload(metadata with { InstallerSize = 0 }));
        Assert.False(UpdateTrustPolicy.CanAutoDownload(metadata with { InstallerName = "other.exe" }));
        Assert.False(UpdateTrustPolicy.CanAutoDownload(metadata with { InstallerDigest = "" }));
        Assert.False(UpdateTrustPolicy.CanAutoDownload(metadata with
        {
            InstallerDownloadUrl = "https://example.test/E-Detection-Setup.exe",
        }));
        Assert.False(UpdateTrustPolicy.CanAutoDownload(metadata with
        {
            MetadataTrust = UpdateTrustPolicy.OfficialPageTrust,
        }));
    }

    [Theory]
    [InlineData(true, "abc", "abc", "完整性通过，发布者已验证")]
    [InlineData(true, "abc", "def", "完整性通过，发布者未验证")]
    [InlineData(false, "", "", "完整性通过，发布者未验证")]
    public void PublisherTextReservesPinnedAuthenticodeVerification(
        bool valid,
        string expectedThumbprint,
        string actualThumbprint,
        string expectedText)
    {
        Assert.Equal(
            expectedText,
            UpdateTrustPolicy.DescribePublisher(valid, expectedThumbprint, actualThumbprint));
    }

    [Fact]
    public void TransportRequiresHttpsWithoutUserInfo()
    {
        Assert.True(UpdateTrustPolicy.IsHttpsWithoutUserInfo(new Uri("https://example.test/file")));
        Assert.False(UpdateTrustPolicy.IsHttpsWithoutUserInfo(new Uri("http://example.test/file")));
        Assert.False(UpdateTrustPolicy.IsHttpsWithoutUserInfo(new Uri("https://user:pass@example.test/file")));
    }
}
