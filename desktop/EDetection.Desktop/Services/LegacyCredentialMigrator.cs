using Windows.Security.Credentials;

namespace EDetection.Desktop.Services;

/// <summary>
/// WinRT adapter for <see cref="LegacySecretMigration"/>.  The policy and test
/// coverage live in the WinUI-free Core assembly; this type only knows how to
/// enumerate and remove PasswordVault entries.
/// </summary>
public sealed class LegacyCredentialMigrator(FileSecretVault vault)
{
    public FileSecretVault Vault => vault;

    public bool MigrateIfNeeded() =>
        LegacySecretMigration.Migrate(vault, new PasswordVaultCredentialSource());

    internal static void RemoveLegacyCredentials()
    {
        foreach (var credential in new PasswordVaultCredentialSource().Enumerate())
        {
            try { credential.Remove(); }
            catch (Exception ex) { StartupDiagnostics.WriteException("Legacy credential cleanup", ex); }
        }
    }

    private sealed class PasswordVaultCredentialSource : ILegacyCredentialSource
    {
        public IReadOnlyList<ILegacyCredential> Enumerate()
        {
            var vault = new PasswordVault();
            return vault.RetrieveAll()
                .Where(credential => IsLegacyResource(credential.Resource))
                .Select(credential => (ILegacyCredential)new PasswordVaultCredential(vault, credential))
                .ToArray();
        }

        private static bool IsLegacyResource(string? resource) =>
            resource is not null
            && (FileSecretVault.IsLegacyLlmResource(resource)
                || resource.StartsWith("E-Detection.Desktop.PushChannel.", StringComparison.Ordinal)
                || string.Equals(resource, "E-Detection.Desktop.Ntfy.Token", StringComparison.Ordinal)
                || string.Equals(resource, "E-Detection.Desktop.Bark.DeviceKey", StringComparison.Ordinal));
    }

    private sealed class PasswordVaultCredential(
        PasswordVault vault,
        PasswordCredential credential) : ILegacyCredential
    {
        public string Resource => credential.Resource;

        public string ReadSecret()
        {
            credential.RetrievePassword();
            return credential.Password;
        }

        public void Remove() => vault.Remove(credential);
    }
}
