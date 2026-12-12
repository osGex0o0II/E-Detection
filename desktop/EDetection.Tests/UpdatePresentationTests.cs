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
    public void SummarizeReleaseNotes_TurnsBlockHtmlIntoLinesAndKeepsTableContent()
    {
        const string notes = """
            <body>
            <p>第一段</p>
            <script>alert('bad')</script>
            <style>.hidden { color: red; }</style>
            <table>
              <tr><td>项目</td><td>结果</td></tr>
              <tr><td>更新</td><td>正常</td></tr>
            </table>
            <p>snake_case_name 保留，_强调_ 去掉。</p>
            </body>
            """;

        var summary = UpdatePresentation.SummarizeReleaseNotes(notes);

        Assert.DoesNotContain("<", summary);
        Assert.DoesNotContain("bad", summary);
        Assert.DoesNotContain(".hidden", summary);
        Assert.DoesNotContain("|", summary);
        Assert.DoesNotContain("---", summary);
        Assert.Contains("第一段", summary);
        Assert.Contains("项目", summary);
        Assert.Contains("更新", summary);
        Assert.Contains("正常", summary);
        Assert.Contains("snake_case_name", summary);
        Assert.Contains("强调", summary);
        Assert.Contains('\n', summary);
    }

    [Fact]
    public void SummarizeReleaseNotes_RemovesFencedCodeButKeepsSurroundingText()
    {
        const string notes = """
            说明
            ```powershell
            Get-Item .\secret.txt
            ```
            结束
            """;

        var summary = UpdatePresentation.SummarizeReleaseNotes(notes);

        Assert.DoesNotContain("```", summary);
        Assert.DoesNotContain("Get-Item", summary);
        Assert.Contains("说明", summary);
        Assert.Contains("结束", summary);
    }

    [Fact]
    public void SummarizeReleaseNotes_CompatibleWithMarkdownTables()
    {
        const string notes = """
            | 项目 | 结果 |
            | --- | --- |
            | 更新 | 正常 |
            | 窗口 | 已恢复 |
            """;

        var summary = UpdatePresentation.SummarizeReleaseNotes(notes);

        Assert.DoesNotContain("|", summary);
        Assert.DoesNotContain("---", summary);
        Assert.Contains("项目 结果", summary);
        Assert.Contains("更新 正常", summary);
        Assert.Contains("窗口 已恢复", summary);
    }

    [Fact]
    public void SummarizeReleaseNotes_UnderlineEmphasisDoesNotSplitSnakeCase()
    {
        var summary = UpdatePresentation.SummarizeReleaseNotes(
            "请保留 snake_case_name、body_text 与 _强调_ 文本。");

        Assert.Contains("snake_case_name", summary);
        Assert.Contains("body_text", summary);
        Assert.Contains("强调", summary);
        Assert.DoesNotContain("_强调_", summary);
        Assert.DoesNotContain("snakecasename", summary);
        Assert.DoesNotContain("bodytext", summary);
    }

    [Fact]
    public void SummarizeReleaseNotes_KeepsNegativeNumbersAndDropsOnlyTableSeparators()
    {
        var summary = UpdatePresentation.SummarizeReleaseNotes(
            """
            | 指标 | 数值 |
            | --- | --- |
            | 差值 | -1 |
            | 变化 | 2 |
            """);

        Assert.Contains("指标 数值", summary);
        Assert.Contains("差值 -1", summary);
        Assert.Contains("变化 2", summary);
        Assert.DoesNotContain("---", summary);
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

        Assert.Contains("暂无更新内容摘要。", content);
        Assert.DoesNotContain("打开发布页", content);
    }
}
