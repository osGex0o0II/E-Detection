using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using EDetection.NativeCore.Services;

namespace EDetection.Tests;

public sealed class ReportFileNamePolicyTests
{
    [Fact]
    public void DefaultTemplateResolvesToThePublishedFileName()
    {
        var localNow = new DateTime(2026, 12, 15, 14, 30, 15, DateTimeKind.Local);

        Assert.True(
            ReportFileNamePolicy.TryResolveTemplate(
                ReportFileNamePolicy.DefaultTemplate,
                localNow,
                TimeSpan.FromSeconds(12),
                out var baseName,
                out var error),
            error);
        Assert.Equal("电气异常报告_20261215_143015", baseName);
        Assert.Equal("电气异常报告_{date}_{time}", ReportFileNamePolicy.DefaultTemplate);
    }

    [Fact]
    public void PlaceholdersAndEscapedBracesExpand()
    {
        var localNow = new DateTime(2026, 12, 15, 14, 30, 15, DateTimeKind.Local);

        Assert.True(
            ReportFileNamePolicy.TryResolveTemplate(
                "{report_type}_{date}_{time}_{datetime}_{duration}_{{保留}}",
                localNow,
                TimeSpan.FromSeconds(42.9),
                out var baseName,
                out var error),
            error);
        Assert.Equal("电气异常报告_20261215_143015_20261215_143015_42s_{保留}", baseName);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("报告_{unknown}")]
    [InlineData("报告_{date")]
    [InlineData("报告_date}")]
    [InlineData("..\\书写")]
    [InlineData("CON")]
    [InlineData("NUL.xlsx")]
    [InlineData("=1+1")]
    [InlineData("@上报")]
    [InlineData("报告/子目录")]
    [InlineData("报告.")]
    [InlineData("报告 ")]
    [InlineData("报告*")]
    [InlineData("报告\u0001")]
    public void InvalidTemplatesAreRejected(string template)
    {
        Assert.False(ReportFileNamePolicy.TryValidateTemplate(template, out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.Equal(ReportFileNamePolicy.DefaultTemplate, ReportFileNamePolicy.NormalizeOrDefault(template));
    }

    [Fact]
    public void TemplateLongerThanTheLimitIsRejected()
    {
        var template = new string('报', ReportFileNamePolicy.MaxTemplateLength + 1);

        Assert.False(ReportFileNamePolicy.TryValidateTemplate(template, out _));
    }

    [Fact]
    public void TrailingExtensionIsNormalized()
    {
        Assert.True(
            ReportFileNamePolicy.TryResolveTemplate(
                "年度报告.xlsx",
                new DateTime(2026, 12, 15, 14, 30, 15),
                TimeSpan.Zero,
                out var baseName,
                out var error),
            error);
        Assert.Equal("年度报告", baseName);
    }

    [Fact]
    public void UniquePathsUseNumberSuffixesAndAvoidOccupiedDirectories()
    {
        var root = Path.Combine(Path.GetTempPath(), $"edetection-report-name-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var first = ReportFileNamePolicy.BuildUniquePath(root, "报告");
            Assert.Equal(Path.Combine(root, "报告.xlsx"), first);
            File.WriteAllText(first, "x");

            var second = ReportFileNamePolicy.BuildUniquePath(root, "报告");
            Assert.Equal(Path.Combine(root, "报告_1.xlsx"), second);

            Directory.CreateDirectory(Path.Combine(root, "报告_1.xlsx"));
            var third = ReportFileNamePolicy.BuildUniquePath(root, "报告");
            Assert.Equal(Path.Combine(root, "报告_2.xlsx"), third);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FullPathLengthIsBounded()
    {
        Assert.True(ReportFileNamePolicy.IsFullPathWithinLimit(new string('a', 259)));
        Assert.False(ReportFileNamePolicy.IsFullPathWithinLimit(new string('a', 260)));
        Assert.False(ReportFileNamePolicy.IsFullPathWithinLimit(""));
    }

    [Fact]
    public void AppSettingsCarriesAnEditableDefaultTemplateWithoutChangingSettingsVersion()
    {
        var defaults = new AppSettings();
        Assert.Equal(ReportFileNamePolicy.DefaultTemplate, defaults.ReportFileNameTemplate);

        var settings = new AppSettings { ReportFileNameTemplate = "检测_{date}" };
        var restored = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(
            System.Text.Json.JsonSerializer.Serialize(settings));

        Assert.NotNull(restored);
        Assert.Equal("检测_{date}", restored.ReportFileNameTemplate);
        Assert.Equal(10, SettingsService.CurrentSettingsVersion);
        var source = ReadSource("desktop/EDetection.Desktop.Core/Services/SettingsService.cs");
        Assert.Contains("ReportFileNamePolicy.NormalizeOrDefault", source, StringComparison.Ordinal);
    }

    private static string ReadSource(string relativePath)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "EDetection.slnx")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, relativePath));
    }
}
