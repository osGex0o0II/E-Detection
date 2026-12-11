using EDetection.Desktop.Services;

namespace EDetection.Tests;

public sealed class LlmPresetCatalogTests
{
    [Fact]
    public void Catalog_ContainsFiveUniqueNonEmptyPresets()
    {
        Assert.Equal(5, LlmPresetCatalog.Presets.Count);
        Assert.Equal(5, LlmPresetCatalog.Presets.Select(preset => preset.Id).Distinct(StringComparer.Ordinal).Count());

        foreach (var preset in LlmPresetCatalog.Presets)
        {
            Assert.False(string.IsNullOrWhiteSpace(preset.Id));
            Assert.False(string.IsNullOrWhiteSpace(preset.DisplayName));
            if (LlmPresetCatalog.IsCustom(preset))
            {
                Assert.Equal("", preset.Endpoint);
                Assert.Equal("", preset.Model);
                continue;
            }

            Assert.False(string.IsNullOrWhiteSpace(preset.Model));
            Assert.True(preset.Endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        || preset.Endpoint.StartsWith("http://localhost", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void Catalog_DeclaresTheExpectedProvidersAndDefaults()
    {
        Assert.Equal("https://api.openai.com/v1", LlmPresetCatalog.OpenAi.Endpoint);
        Assert.Equal("gpt-4.1-mini", LlmPresetCatalog.OpenAi.Model);
        Assert.True(LlmPresetCatalog.OpenAi.RequiresApiKey);

        Assert.Equal("https://api.deepseek.com/v1", LlmPresetCatalog.DeepSeek.Endpoint);
        Assert.Equal("deepseek-chat", LlmPresetCatalog.DeepSeek.Model);
        Assert.True(LlmPresetCatalog.DeepSeek.RequiresApiKey);

        Assert.Equal("http://localhost:11434/v1", LlmPresetCatalog.LocalOllama.Endpoint);
        Assert.Equal("qwen3:8b", LlmPresetCatalog.LocalOllama.Model);
        Assert.False(LlmPresetCatalog.LocalOllama.RequiresApiKey);

        Assert.Equal("https://open.bigmodel.cn/api/paas/v4", LlmPresetCatalog.ZhipuGlm.Endpoint);
        Assert.Equal("glm-4-flash", LlmPresetCatalog.ZhipuGlm.Model);
        Assert.True(LlmPresetCatalog.ZhipuGlm.RequiresApiKey);

        Assert.True(LlmPresetCatalog.IsCustom(LlmPresetCatalog.Custom));
        Assert.Equal(LlmPresetCatalog.CustomPresetIndex, LlmPresetCatalog.IndexOf(LlmPresetCatalog.Custom));
    }

    [Theory]
    [InlineData("https://api.openai.com/v1", "gpt-4.1-mini", "openai")]
    [InlineData("  https://API.OPENAI.COM/v1/  ", "GPT-4.1-MINI", "openai")]
    [InlineData("https://api.deepseek.com/v1/", " deepseek-chat ", "deepseek")]
    [InlineData("http://localhost:11434/v1", "qwen3:8b", "local-ollama")]
    [InlineData("https://open.bigmodel.cn/api/paas/v4/", "glm-4-flash", "zhipu-glm")]
    public void Match_TrimsIgnoresCaseAndTrailingSlashes(
        string endpoint,
        string model,
        string expectedId)
    {
        var match = LlmPresetCatalog.Match(endpoint, model);

        Assert.NotNull(match);
        Assert.Equal(expectedId, match.Id);
    }

    [Theory]
    [InlineData("", "")]
    [InlineData("https://example.com/v1", "example-model")]
    [InlineData("https://api.openai.com/v1", "other-model")]
    [InlineData("https://api.openai.com/other", "gpt-4.1-mini")]
    public void Match_DoesNotFallBackToCustom(string endpoint, string model)
    {
        Assert.Null(LlmPresetCatalog.Match(endpoint, model));
    }

    [Fact]
    public void Normalize_TrimsWhitespaceAndTrailingSlashesOnly()
    {
        Assert.Equal("https://api.example.com/v1", LlmPresetCatalog.Normalize("  https://api.example.com/v1///  "));
        Assert.Equal("", LlmPresetCatalog.Normalize(null));
        Assert.Equal("", LlmPresetCatalog.Normalize("   "));
        Assert.Equal("qwen3:8b", LlmPresetCatalog.NormalizeModel(" qwen3:8b "));
    }

    [Fact]
    public void ResolveSlot_UsesPresetIdAndEndpointOnly()
    {
        Assert.Equal("openai", LlmPresetCatalog.ResolveSlot("https://api.openai.com/v1"));
        Assert.Equal("deepseek", LlmPresetCatalog.ResolveSlot(" https://API.DEEPSEEK.com/v1/ "));
        Assert.Equal("openai", LlmPresetCatalog.ResolveSlot("https://api.openai.com/v1"));
    }

    [Fact]
    public void ResolveSlot_UsesStableTwelveCharacterHashForCustomEndpoints()
    {
        var first = LlmPresetCatalog.ResolveSlot("https://gateway.example.com/openai/");
        var second = LlmPresetCatalog.ResolveSlot("  https://gateway.example.com/openai  ");

        Assert.Equal(first, second);
        Assert.Equal(12, first.Length);
        Assert.All(first, character => Assert.True(char.IsAsciiHexDigit(character)));
        Assert.NotEqual(
            first,
            LlmPresetCatalog.ResolveSlot("https://gateway.example.com/other"));
    }
}
