namespace EDetection.Desktop.Services;

/// <summary>
/// Testable bridge to the old Windows Credential Locker.  The shell supplies a
/// WinRT-backed implementation; tests supply an in-memory one.
/// </summary>
public interface ILegacyCredentialSource
{
    IReadOnlyList<ILegacyCredential> Enumerate();
}

public interface ILegacyCredential
{
    string Resource { get; }

    string ReadSecret();

    void Remove();
}

/// <summary>
/// One-time import policy for the old locker entries.  The migration is
/// idempotent and marker-driven:
/// <list type="bullet">
/// <item>marker present: never touch the locker or the new store again;</item>
/// <item>store present without marker: the app already ran, so mark it and
/// never merge old entries over current data;</item>
/// <item>import/read-back failure: keep every old credential and no marker so
/// the next launch retries.</item>
/// </list>
/// </summary>
public static class LegacySecretMigration
{
    public static bool Migrate(FileSecretVault vault, ILegacyCredentialSource source)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(source);

        if (vault.MarkerExists)
        {
            return false;
        }

        if (vault.StoreExists)
        {
            WriteMarker(vault);
            return false;
        }

        IReadOnlyList<ILegacyCredential> credentials;
        try
        {
            credentials = source.Enumerate();
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                $"Legacy credential enumeration failed (code: {ex.GetType().Name}); migration will retry.");
            return false;
        }

        // Obsolete LLM keys must not block or be imported; remove them from
        // the old locker and continue with push-channel credentials only.
        var migratable = new List<ILegacyCredential>();
        foreach (var credential in credentials)
        {
            if (FileSecretVault.IsLegacyLlmResource(credential.Resource))
            {
                try
                {
                    credential.Remove();
                }
                catch (Exception ex)
                {
                    StartupDiagnostics.Write(
                        $"Legacy LLM credential removal failed (code: {ex.GetType().Name}).");
                }

                continue;
            }

            migratable.Add(credential);
        }

        credentials = migratable;
        if (credentials.Count == 0)
        {
            WriteMarker(vault);
            return true;
        }

        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var credential in credentials)
        {
            string secret;
            try
            {
                secret = credential.ReadSecret();
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(
                    $"Legacy credential read failed for resource '{credential.Resource}' (code: {ex.GetType().Name}).");
                return false;
            }

            if (!string.IsNullOrWhiteSpace(secret))
            {
                entries[credential.Resource] = secret;
            }
        }

        if (entries.Count == 0)
        {
            WriteMarker(vault);
            return true;
        }

        try
        {
            vault.ImportAll(entries);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                $"Legacy credential import failed (code: {ex.GetType().Name}); old resources were kept.");
            return false;
        }

        // Read back every value before deleting the source.  A partial write
        // must not destroy the only copy of a secret.
        foreach (var (resource, secret) in entries)
        {
            if (!string.Equals(vault.Get(resource), secret, StringComparison.Ordinal))
            {
                StartupDiagnostics.Write(
                    $"Legacy credential verification failed for resource '{resource}'; old resources were kept.");
                try
                {
                    // Remove the unverified new file so the next launch sees no
                    // store and retries the locker import.
                    vault.ClearAll();
                }
                catch (Exception cleanupException)
                {
                    StartupDiagnostics.Write(
                        $"Legacy credential rollback failed (code: {cleanupException.GetType().Name}).");
                }

                return false;
            }
        }

        foreach (var credential in credentials)
        {
            try
            {
                credential.Remove();
            }
            catch (Exception ex)
            {
                StartupDiagnostics.Write(
                    $"Legacy credential removal failed for resource '{credential.Resource}' (code: {ex.GetType().Name}).");
            }
        }

        WriteMarker(vault);
        return true;
    }

    private static void WriteMarker(FileSecretVault vault)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(vault.MarkerPath)!);
            File.WriteAllText(
                vault.MarkerPath,
                $"migrated {DateTimeOffset.UtcNow:O}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException)
        {
            StartupDiagnostics.Write(
                $"Legacy credential marker write failed (code: {ex.GetType().Name}).");
        }
    }
}
