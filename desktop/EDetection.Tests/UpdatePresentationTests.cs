using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class UpdatePresentationTests
{
    [Theory]
    [InlineData(0, "未知")]
    [InlineData(-1, "未知")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1024L * 1024L, "1.0 MB")]
    [InlineData(12_897_484, "12.3 MB")]
    public void FormatInstallerSize_UsesMegabytesOnlyForRealMegabyteAssets(
        long installerSize,
        string expected)
    {
        Assert.Equal(expected, UpdatePresentation.FormatInstallerSize(installerSize));
    }

    [Fact]
    public void SummarizeReleaseNotes_RemovesHtmlMarkdownAndCompressesBlankLines()
    {
        const string notes = """
            <h2>修复</h2>
            <p>修复 <a href="https://example.test">更新流程</a> 的确认步骤。</p>
            <!-- internal note -->
            - 自动检查不再直接下载
            - **状态行**显示安装包大小

            <br><br>
            `UpdatePresentation` 负责摘要。
            """;

        var summary = UpdatePresentation.SummarizeReleaseNotes(notes);

        Assert.DoesNotContain("<", summary);
        Assert.DoesNotContain("#", summary);
        Assert.DoesNotContain("**", summary);
        Assert.DoesNotContain("`", summary);
        Assert.DoesNotContain("-->", summary);
        Assert.DoesNotContain("\n\n\n", summary);
        Assert.Contains("修复 更新流程 的确认步骤。", summary);
        Assert.Contains("自动检查不再直接下载", summary);
        Assert.Contains("状态行显示安装包大小", summary);
        Assert.Contains("UpdatePresentation 负责摘要。", summary);
    }

    [Fact]
    public void SummarizeReleaseNotes_LimitsTheResultToSixHundredCharacters()
    {
        var summary = UpdatePresentation.SummarizeReleaseNotes(new string('长', 900));

        Assert.True(summary.Length <= UpdatePresentation.ReleaseNotesLimit);
        Assert.EndsWith("…", summary);
    }

    [Fact]
    public void SummarizeReleaseNotes_EmptyInputStaysEmpty()
    {
        Assert.Equal("", UpdatePresentation.SummarizeReleaseNotes(null));
        Assert.Equal("", UpdatePresentation.SummarizeReleaseNotes("   "));
    }

    [Fact]
    public void BuildPromptContent_ShowsVersionDateSizeNotesAndNotice()
    {
        var result = UpdateTestData.Metadata(size: 12_897_484) with
        {
            ReleaseNotes = "### 新增\n- 自动检查更新",
            Notice = "使用官方缓存。",
        };

        var content = UpdatePresentation.BuildPromptContent(result, "2.0.4");
        var expectedDate = result.PublishedAt!.Value
            .ToLocalTime()
            .ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

        Assert.Contains("当前版本：2.0.4", content);
        Assert.Contains($"发布日期：{expectedDate}", content);
        Assert.Contains("安装包大小：12.3 MB", content);
        Assert.Contains("更新内容：", content);
        Assert.Contains("新增", content);
        Assert.Contains("自动检查更新", content);
        Assert.Contains("提示：使用官方缓存。", content);
    }

    [Fact]
    public void BuildPromptContent_FallsBackWhenNotesAreMissing()
    {
        var result = UpdateTestData.Metadata() with { ReleaseNotes = "" };

        var content = UpdatePresentation.BuildPromptContent(result, "2.0.4");

        Assert.Contains("打开发布页查看更新内容。", content);
    }
}
