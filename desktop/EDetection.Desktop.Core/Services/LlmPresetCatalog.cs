using System.Security.Cryptography;
using System.Text;
using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Built-in assistant presets.  There is no persisted preset selection: the
/// current endpoint/model pair is matched on startup and anything else is the
/// editable custom service.
/// </summary>
public static class LlmPresetCatalog
{
    public const string CustomPresetId = "custom";
    public const int CredentialHashLength = 12;

    public static readonly LlmProviderPreset OpenAi = new(
        "openai",
        "OpenAI",
        "https://api.openai.com/v1",
        "gpt-4.1-mini",
        RequiresApiKey: true);

    public static readonly LlmProviderPreset DeepSeek = new(
        "deepseek",
        "DeepSeek",
        "https://api.deepseek.com/v1",
        "deepseek-chat",
        RequiresApiKey: true);

    public static readonly LlmProviderPreset LocalOllama = new(
        "local-ollama",
        "本地 Ollama",
        "http://localhost:11434/v1",
        "qwen3:8b",
        RequiresApiKey: false);

    public static readonly LlmProviderPreset ZhipuGlm = new(
        "zhipu-glm",
        "智谱 GLM",
        "https://open.bigmodel.cn/api/paas/v4",
        "glm-4-flash",
        RequiresApiKey: true);

    public static readonly LlmProviderPreset Custom = new(
        CustomPresetId,
        "自定义",
        "",
        "",
        RequiresApiKey: false);

    public static IReadOnlyList<LlmProviderPreset> Presets { get; } =
    [
        OpenAi,
        DeepSeek,
        LocalOllama,
        ZhipuGlm,
        Custom,
    ];

    public static int CustomPresetIndex => Presets.Count - 1;

    /// <summary>
    /// Trims a service address and drops trailing slashes so duplicated
    /// separators never split the same service into two credential slots.
    /// </summary>
    public static string Normalize(string? endpoint) =>
        string.IsNullOrWhiteSpace(endpoint) ? "" : endpoint.Trim().TrimEnd('/');

    public static string NormalizeEndpoint(string? endpoint) => Normalize(endpoint);

    public static string NormalizeModel(string? model) =>
        string.IsNullOrWhiteSpace(model) ? "" : model.Trim();

    /// <summary>
    /// Finds a built-in preset by its complete endpoint/model pair.  The custom
    /// entry is intentionally never returned, so an unknown pair stays custom
    /// instead of silently inheriting an empty preset.
    /// </summary>
    public static LlmProviderPreset? Match(string? endpoint, string? model)
    {
        var normalizedEndpoint = Normalize(endpoint);
        var normalizedModel = NormalizeModel(model);
        if (normalizedEndpoint.Length == 0 || normalizedModel.Length == 0)
        {
            return null;
        }

        return Presets.FirstOrDefault(preset =>
            !IsCustom(preset)
            && string.Equals(Normalize(preset.Endpoint), normalizedEndpoint, StringComparison.OrdinalIgnoreCase)
            && string.Equals(NormalizeModel(preset.Model), normalizedModel, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Finds a built-in preset from the endpoint alone.  Credential slots are
    /// per service, so changing only the model must keep the same saved key.
    /// </summary>
    public static LlmProviderPreset? MatchEndpoint(string? endpoint)
    {
        var normalizedEndpoint = Normalize(endpoint);
        if (normalizedEndpoint.Length == 0)
        {
            return null;
        }

        return Presets.FirstOrDefault(preset =>
            !IsCustom(preset)
            && string.Equals(Normalize(preset.Endpoint), normalizedEndpoint, StringComparison.OrdinalIgnoreCase));
    }

    public static int IndexOf(LlmProviderPreset? preset)
    {
        if (preset is null)
        {
            return CustomPresetIndex;
        }

        for (var index = 0; index < Presets.Count; index++)
        {
            if (string.Equals(Presets[index].Id, preset.Id, StringComparison.Ordinal))
            {
                return index;
            }
        }

        return CustomPresetIndex;
    }

    public static LlmProviderPreset? FindById(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        return Presets.FirstOrDefault(preset =>
            string.Equals(preset.Id, id.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsCustom(LlmProviderPreset preset) =>
        string.Equals(preset.Id, CustomPresetId, StringComparison.Ordinal);

    /// <summary>
    /// A built-in service uses its id as the credential slot; any other
    /// address uses the first 12 hex characters of the normalized endpoint's
    /// SHA-256 digest.
    /// </summary>
    public static string ResolveSlot(string? endpoint)
    {
        var normalizedEndpoint = Normalize(endpoint);
        var matchedPreset = MatchEndpoint(normalizedEndpoint);
        if (matchedPreset is not null)
        {
            return matchedPreset.Id;
        }

        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEndpoint));
        return Convert.ToHexString(hash)[..CredentialHashLength].ToLowerInvariant();
    }

    private static bool IsCustom(string id) =>
        string.Equals(id, CustomPresetId, StringComparison.Ordinal);
}
