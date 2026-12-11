using EDetection.Desktop.Models;

namespace EDetection.Desktop.Services;

/// <summary>
/// Minimal secret-vault surface used by <see cref="LlmCredentialStore"/>.  The
/// Windows implementation wraps PasswordVault; tests use an in-memory fake.
/// </summary>
public interface ILlmCredentialVault
{
    IReadOnlyList<string> EnumerateResources();

    string Get(string resource);

    bool Has(string resource);

    void Save(string resource, string secret);

    void Remove(string resource);
}

/// <summary>
/// Per-service assistant credentials.  Every saved secret lives in its own
/// resource slot, so switching the endpoint can never read or send the key
/// that belonged to the previous service.  The legacy unsuffixed resource is
/// migrated on first access and remains readable until it is cleaned up.
/// </summary>
public sealed class LlmCredentialStore(ILlmCredentialVault vault)
{
    public const string ResourcePrefix = "E-Detection.Desktop.LLM.ApiKey";
    public const string LegacyResource = ResourcePrefix;
    public const int RemoveAttempts = 3;

    private readonly HashSet<string> _knownSlots = new(StringComparer.Ordinal);

    public static string ResolveResource(string slot) =>
        $"{ResourcePrefix}.{SanitizeSlot(slot)}";

    public string Get(string? slot)
    {
        if (string.IsNullOrWhiteSpace(slot))
        {
            return "";
        }

        return ReadSecret(ResolveResource(slot));
    }

    public void Save(string? slot, string secret)
    {
        if (string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(secret))
        {
            return;
        }

        _knownSlots.Add(slot);
        try
        {
            vault.Save(ResolveResource(slot), secret);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                $"Could not save the assistant credential for slot '{slot}': {ex.Message}");
            throw;
        }
    }

    public void Clear(string? slot)
    {
        if (string.IsNullOrWhiteSpace(slot))
        {
            return;
        }

        _knownSlots.Add(slot);
        ClearResource(ResolveResource(slot));
    }

    public bool Has(string? slot)
    {
        if (string.IsNullOrWhiteSpace(slot))
        {
            return false;
        }

        _knownSlots.Add(slot);
        return HasResource(ResolveResource(slot));
    }

    /// <summary>
    /// Moves the legacy single-service secret into the active slot when that
    /// slot is still empty, then removes the legacy resource.  A failed write
    /// keeps the old resource and is deliberately non-blocking.
    /// </summary>
    public void MigrateLegacy(string? slot)
    {
        if (string.IsNullOrWhiteSpace(slot))
        {
            return;
        }

        _knownSlots.Add(slot);
        var targetResource = ResolveResource(slot);
        if (HasResource(targetResource) || !HasResource(LegacyResource))
        {
            return;
        }

        string legacySecret;
        try
        {
            legacySecret = ReadSecret(LegacyResource);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                $"Could not read the legacy assistant credential: {ex.Message}");
            return;
        }

        if (string.IsNullOrWhiteSpace(legacySecret))
        {
            return;
        }

        try
        {
            vault.Save(targetResource, legacySecret);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                $"Could not migrate the legacy assistant credential: {ex.Message}");
            return;
        }

        if (!HasResource(targetResource))
        {
            StartupDiagnostics.Write(
                "The legacy assistant credential migration did not produce a readable slot; keeping the old resource.");
            return;
        }

        ClearResource(LegacyResource);
    }

    public bool HasAnySavedSecret()
    {
        if (HasResource(LegacyResource))
        {
            return true;
        }

        foreach (var preset in LlmPresetCatalog.Presets)
        {
            if (HasResource(ResolveResource(preset.Id)))
            {
                return true;
            }
        }

        foreach (var slot in _knownSlots)
        {
            if (HasResource(ResolveResource(slot)))
            {
                return true;
            }
        }

        foreach (var resource in EnumerateLlmResources())
        {
            if (HasResource(resource))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Removes the legacy resource and every assistant slot.  PasswordVault
    /// enumeration finds custom slots from previous sessions; known slots and
    /// the built-in preset ids cover a transient enumeration failure.
    /// </summary>
    public void ClearAllSavedSecrets()
    {
        var resources = new HashSet<string>(StringComparer.Ordinal)
        {
            LegacyResource,
        };

        foreach (var preset in LlmPresetCatalog.Presets)
        {
            resources.Add(ResolveResource(preset.Id));
        }

        foreach (var slot in _knownSlots)
        {
            resources.Add(ResolveResource(slot));
        }

        foreach (var resource in EnumerateLlmResources())
        {
            resources.Add(resource);
        }

        foreach (var resource in resources)
        {
            ClearResource(resource);
        }

        _knownSlots.Clear();
    }

    public static bool IsLlmResource(string resource) =>
        string.Equals(resource, LegacyResource, StringComparison.Ordinal)
        || resource.StartsWith($"{ResourcePrefix}.", StringComparison.Ordinal);

    private IReadOnlyList<string> EnumerateLlmResources()
    {
        try
        {
            return vault.EnumerateResources()
                .Where(IsLlmResource)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                $"Could not enumerate assistant credential resources: {ex.Message}");
            return [];
        }
    }

    private string ReadSecret(string resource)
    {
        try
        {
            return vault.Get(resource);
        }
        catch
        {
            return "";
        }
    }

    private bool HasResource(string resource)
    {
        try
        {
            return vault.Has(resource);
        }
        catch
        {
            return false;
        }
    }

    private void ClearResource(string resource)
    {
        for (var attempt = 0; attempt < RemoveAttempts; attempt++)
        {
            if (!HasResource(resource))
            {
                return;
            }

            try
            {
                vault.Remove(resource);
            }
            catch
            {
                // A missing entry is success; a transient vault failure is
                // retried below.
            }

            if (!HasResource(resource))
            {
                return;
            }
        }

        StartupDiagnostics.Write(
            $"Credential cleanup could not remove resource '{resource}'; it may remain in Windows Credential Locker.");
    }

    private static string SanitizeSlot(string slot)
    {
        var safe = new string(slot
            .Where(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_')
            .Take(64)
            .ToArray());
        return safe.Length == 0 ? "unknown" : safe;
    }
}
