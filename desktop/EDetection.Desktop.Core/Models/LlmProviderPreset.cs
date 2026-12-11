namespace EDetection.Desktop.Models;

/// <summary>
/// Describes one selectable assistant service.  Presets carry only public
/// connection data; the access secret never leaves the Windows Credential
/// Locker and is addressed by <see cref="LlmPresetCatalog.ResolveSlot"/>.
/// </summary>
public sealed record LlmProviderPreset(
    string Id,
    string DisplayName,
    string Endpoint,
    string Model,
    bool RequiresApiKey);
