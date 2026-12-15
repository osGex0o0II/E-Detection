using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace EDetection.Desktop.Services;

/// <summary>
/// Readable failure from the encrypted secret store.  <see cref="Code"/> is the
/// only diagnostic detail callers may log; messages never contain key material.
/// </summary>
public sealed class SecretVaultException : Exception
{
    public SecretVaultException(string code, string message, Exception? innerException = null)
        : base(message, innerException) =>
        Code = code;

    public string Code { get; }
}

/// <summary>
/// Stores every application secret in one DPAPI-encrypted file under the
/// per-user settings directory.  The file is the whole credential lifecycle:
/// an uninstall deletes it, and a normal settings reset leaves it intact.
/// <para>
/// The outer JSON is deliberately self-describing
/// (<c>{"v":1,"alg":"dpapi-currentuser","data":"..."}</c>) so a future
/// migration can recognize an older envelope.  The inner JSON is a resource
/// dictionary with the existing resource names, which keeps the push-channel
/// slot semantics unchanged.
/// </para>
/// </summary>
public sealed class FileSecretVault
{
    public const int CurrentVersion = 1;

    public const string Algorithm = "dpapi-currentuser";

    public const string FileName = "secrets.dat";

    public const string MarkerFileName = "secrets.migrated";

    public const string LegacyLlmResourcePrefix = "E-Detection.Desktop.LLM.ApiKey";

    public const int MaxFileBytes = 256 * 1024;

    public const int MaxSecretBytes = 16 * 1024;

    private const int MaxResourceNameLength = 512;

    private static readonly byte[] Entropy =
        Encoding.UTF8.GetBytes("E-Detection.Desktop.FileSecretVault.v1");

    private static readonly JsonSerializerOptions InnerJsonOptions = new()
    {
        WriteIndented = false,
    };

    private static readonly JsonSerializerOptions EnvelopeJsonOptions = new()
    {
        WriteIndented = false,
    };

    private readonly string _directory;
    private readonly string _storePath;
    private readonly string _markerPath;
    private readonly Func<byte[], byte[]> _protect;
    private readonly Func<byte[], byte[]> _unprotect;
    private readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);
    private Dictionary<string, string>? _cache;

    public FileSecretVault(
        string? settingsDirectory = null,
        Func<byte[], byte[]>? protect = null,
        Func<byte[], byte[]>? unprotect = null)
    {
        _directory = ResolveSettingsDirectory(settingsDirectory);
        _storePath = Path.Combine(_directory, FileName);
        _markerPath = Path.Combine(_directory, MarkerFileName);
        _protect = protect ?? ProtectWithDpapi;
        _unprotect = unprotect ?? UnprotectWithDpapi;
    }

    /// <summary>The fully resolved secrets.dat path, for diagnostics and tests.</summary>
    public string StorePath => _storePath;

    public string MarkerPath => _markerPath;

    public bool StoreExists => File.Exists(_storePath);

    public bool MarkerExists => File.Exists(_markerPath);

    /// <summary>
    /// Obsolete assistant API-key resources from before the feature removal.
    /// They are removed on load/migration and are never migrated into the
    /// current store.
    /// </summary>
    public static bool IsLegacyLlmResource(string? resource) =>
        resource is not null
        && resource.StartsWith(LegacyLlmResourcePrefix, StringComparison.Ordinal);

    public static string ResolveSettingsDirectory(string? settingsDirectory = null)
    {
        if (!string.IsNullOrWhiteSpace(settingsDirectory))
        {
            return Path.GetFullPath(settingsDirectory);
        }

        var overrideDirectory = Environment.GetEnvironmentVariable(
            SettingsService.SettingsDirectoryEnvironmentVariable);
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            return Path.GetFullPath(overrideDirectory);
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "E-Detection",
            "Desktop");
    }

    public IReadOnlyList<string> EnumerateResources() =>
        ReadStore(store => (IReadOnlyList<string>)store.Keys
            .OrderBy(resource => resource, StringComparer.Ordinal)
            .ToArray());

    public string Get(string resource)
    {
        if (!IsUsableResource(resource))
        {
            return "";
        }

        return ReadStore(store => store.TryGetValue(resource, out var secret) ? secret : "");
    }

    public bool Has(string resource) =>
        IsUsableResource(resource) && ReadStore(store => store.ContainsKey(resource));

    public void Save(string resource, string secret)
    {
        if (!IsUsableResource(resource))
        {
            throw new SecretVaultException(
                "invalid-resource",
                "密钥资源名无效，无法保存。");
        }

        if (string.IsNullOrWhiteSpace(secret))
        {
            return;
        }

        ValidateSecretSize(resource, secret);
        MutateStore(store => store[resource] = secret);
    }

    public void Remove(string resource)
    {
        if (!IsUsableResource(resource))
        {
            return;
        }

        MutateStore(store => store.Remove(resource));
    }

    /// <summary>
    /// Replaces the whole store in one atomic write.  The legacy migration uses
    /// this to move every old credential before deleting the source entries.
    /// </summary>
    public void ImportAll(IReadOnlyDictionary<string, string> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        _lock.EnterWriteLock();
        try
        {
            var store = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (resource, secret) in entries)
            {
                if (!IsUsableResource(resource))
                {
                    throw new SecretVaultException(
                        "invalid-resource",
                        "旧凭据中存在无效的资源名，迁移未执行。");
                }

                ValidateSecretSize(resource, secret);
                store[resource] = secret;
            }

            WriteStoreCore(store);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    /// <summary>
    /// Deletes the entire secrets file.  The migration marker deliberately
    /// survives so a cleared or uninstalled profile can never re-import old
    /// Windows Credential Locker entries.
    /// </summary>
    public void ClearAll()
    {
        _lock.EnterWriteLock();
        try
        {
            if (File.Exists(_storePath))
            {
                File.Delete(_storePath);
            }

            CleanupTemporaryFilesCore();
            _cache = new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException)
        {
            StartupDiagnostics.Write(
                $"Secret vault could not delete the store (code: {ex.GetType().Name}).");
            throw new SecretVaultException(
                "delete-failed",
                "无法删除本应用保存的密钥文件，请确认应用有写入权限后重试。",
                ex);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private T ReadStore<T>(Func<IReadOnlyDictionary<string, string>, T> read)
    {
        // Fast path: once the file has been parsed, ordinary reads share a
        // read lock.  The first read upgrades to the write lock because loading
        // may quarantine a damaged file.
        _lock.EnterReadLock();
        try
        {
            if (_cache is not null)
            {
                return read(_cache);
            }
        }
        finally
        {
            _lock.ExitReadLock();
        }

        _lock.EnterWriteLock();
        try
        {
            EnsureLoadedCore();
            return read(_cache!);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private void MutateStore(Action<Dictionary<string, string>> mutate)
    {
        _lock.EnterWriteLock();
        try
        {
            EnsureLoadedCore();
            var updated = new Dictionary<string, string>(_cache!, StringComparer.Ordinal);
            mutate(updated);
            if (AreEquivalent(_cache!, updated))
            {
                // Clearing a resource that was never present must not create an
                // empty secrets.dat (uninstall/cleanup relies on "no file").
                return;
            }

            WriteStoreCore(updated);
        }
        finally
        {
            _lock.ExitWriteLock();
        }
    }

    private static bool AreEquivalent(
        Dictionary<string, string> left,
        Dictionary<string, string> right)
    {
        if (left.Count != right.Count)
        {
            return false;
        }

        foreach (var (resource, secret) in left)
        {
            if (!right.TryGetValue(resource, out var other)
                || !string.Equals(secret, other, StringComparison.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private void EnsureLoadedCore()
    {
        if (_cache is not null)
        {
            return;
        }

        _cache = ReadStoreCore();
    }

    private Dictionary<string, string> ReadStoreCore()
    {
        if (!File.Exists(_storePath))
        {
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] raw;
        try
        {
            raw = File.ReadAllBytes(_storePath);
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException)
        {
            StartupDiagnostics.Write(
                $"Secret vault could not read the store (code: {ex.GetType().Name}).");
            throw new SecretVaultException(
                "read-failed",
                "无法读取本应用保存的密钥文件，请检查文件权限后重试。",
                ex);
        }

        if (raw.Length > MaxFileBytes)
        {
            QuarantineCore("oversized-file");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        SecretEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<SecretEnvelope>(raw, EnvelopeJsonOptions);
        }
        catch (JsonException)
        {
            QuarantineCore("invalid-envelope");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (envelope is null
            || envelope.Version != CurrentVersion
            || !string.Equals(envelope.Algorithm, Algorithm, StringComparison.Ordinal)
            || string.IsNullOrWhiteSpace(envelope.Data))
        {
            QuarantineCore("unsupported-envelope");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] encrypted;
        try
        {
            encrypted = Convert.FromBase64String(envelope.Data);
        }
        catch (FormatException)
        {
            QuarantineCore("invalid-base64");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        byte[] clear;
        try
        {
            clear = _unprotect(encrypted);
        }
        catch (Exception ex)
        {
            // A file from another Windows user or machine is not corruption:
            // never rename it, because the owner may still need it.  Surface a
            // readable message instead of pretending every secret is missing.
            StartupDiagnostics.Write(
                $"Secret vault cannot unprotect the store (code: {ex.GetType().Name}).");
            throw new SecretVaultException(
                "dpapi-unavailable",
                "无法解密已保存的密钥：它可能由其他 Windows 用户或另一台电脑创建，或系统数据保护不可用。请清除后重新保存。",
                ex);
        }

        if (clear.Length > MaxFileBytes)
        {
            QuarantineCore("oversized-payload");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        Dictionary<string, string>? store;
        try
        {
            store = JsonSerializer.Deserialize<Dictionary<string, string>>(
                clear,
                InnerJsonOptions);
        }
        catch (JsonException)
        {
            QuarantineCore("invalid-payload");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (store is null)
        {
            QuarantineCore("missing-payload");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        var normalized = new Dictionary<string, string>(StringComparer.Ordinal);
        var removedLegacyLlm = false;
        try
        {
            foreach (var (resource, secret) in store)
            {
                if (!IsUsableResource(resource) || secret is null)
                {
                    QuarantineCore("invalid-resource");
                    return new Dictionary<string, string>(StringComparer.Ordinal);
                }

                if (IsLegacyLlmResource(resource))
                {
                    removedLegacyLlm = true;
                    continue;
                }

                ValidateSecretSize(resource, secret);
                normalized[resource] = secret;
            }
        }
        catch (SecretVaultException)
        {
            QuarantineCore("oversized-secret");
            return new Dictionary<string, string>(StringComparer.Ordinal);
        }

        if (removedLegacyLlm)
        {
            CleanupLegacyLlmCore(normalized);
        }

        return normalized;
    }

    private void CleanupLegacyLlmCore(Dictionary<string, string> sanitized)
    {
        try
        {
            if (sanitized.Count == 0)
            {
                if (File.Exists(_storePath))
                {
                    File.Delete(_storePath);
                }

                _cache = new Dictionary<string, string>(StringComparer.Ordinal);
            }
            else
            {
                WriteStoreCore(sanitized);
            }

            StartupDiagnostics.Write("Secret vault removed legacy LLM resources.");
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException
                                   or SecretVaultException)
        {
            // Keep the sanitized in-memory view even when the rewrite failed;
            // the next load retries the cleanup.
            StartupDiagnostics.Write(
                $"Secret vault could not clean legacy LLM resources (code: {ex.GetType().Name}).");
        }
    }

    private void WriteStoreCore(Dictionary<string, string> store)
    {
        var ordered = new SortedDictionary<string, string>(store, StringComparer.Ordinal);
        var clearBytes = JsonSerializer.SerializeToUtf8Bytes(ordered, InnerJsonOptions);
        if (clearBytes.Length > MaxFileBytes)
        {
            throw new SecretVaultException(
                "file-too-large",
                "密钥存储超过 256 KiB，无法保存。请减少已保存的密钥数量。");
        }

        byte[] encrypted;
        try
        {
            encrypted = _protect(clearBytes);
        }
        catch (Exception ex)
        {
            StartupDiagnostics.Write(
                $"Secret vault cannot protect the store (code: {ex.GetType().Name}).");
            throw new SecretVaultException(
                "dpapi-unavailable",
                "系统数据保护不可用，无法加密并保存密钥。请确认当前 Windows 用户配置正常。",
                ex);
        }

        var envelope = new SecretEnvelope
        {
            Version = CurrentVersion,
            Algorithm = Algorithm,
            Data = Convert.ToBase64String(encrypted),
        };
        var raw = JsonSerializer.SerializeToUtf8Bytes(envelope, EnvelopeJsonOptions);
        if (raw.Length > MaxFileBytes)
        {
            throw new SecretVaultException(
                "file-too-large",
                "加密后的密钥存储超过 256 KiB，无法保存。");
        }

        Directory.CreateDirectory(_directory);
        var temporaryPath = $"{_storePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None))
            {
                stream.Write(raw, 0, raw.Length);
                stream.Flush(flushToDisk: true);
            }

            if (File.Exists(_storePath))
            {
                File.Replace(
                    temporaryPath,
                    _storePath,
                    destinationBackupFileName: null,
                    ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temporaryPath, _storePath);
            }
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException)
        {
            try
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
            catch
            {
            }

            StartupDiagnostics.Write(
                $"Secret vault could not write the store (code: {ex.GetType().Name}).");
            throw new SecretVaultException(
                "write-failed",
                "无法写入本应用保存的密钥文件，请检查磁盘空间与文件权限后重试。",
                ex);
        }

        _cache = new Dictionary<string, string>(store, StringComparer.Ordinal);
    }

    private void QuarantineCore(string code)
    {
        try
        {
            if (File.Exists(_storePath))
            {
                var quarantinePath =
                    $"{_storePath}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}";
                File.Move(_storePath, quarantinePath);
            }

            StartupDiagnostics.Write(
                $"Secret vault quarantined a damaged store (code: {code}).");
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or NotSupportedException)
        {
            StartupDiagnostics.Write(
                $"Secret vault could not quarantine a damaged store (code: {ex.GetType().Name}).");
        }

        _cache = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    private void CleanupTemporaryFilesCore()
    {
        if (!Directory.Exists(_directory))
        {
            return;
        }

        foreach (var temporaryPath in Directory.EnumerateFiles(
                     _directory,
                     $"{FileName}.*.tmp"))
        {
            try
            {
                File.Delete(temporaryPath);
            }
            catch
            {
            }
        }
    }

    private static void ValidateSecretSize(string resource, string secret)
    {
        var byteCount = Encoding.UTF8.GetByteCount(secret);
        if (byteCount > MaxSecretBytes)
        {
            StartupDiagnostics.Write(
                $"Secret vault rejected an oversized value for resource '{resource}'.");
            throw new SecretVaultException(
                "secret-too-large",
                "单个密钥不能超过 16 KiB。");
        }
    }

    private static bool IsUsableResource(string? resource) =>
        !string.IsNullOrWhiteSpace(resource)
        && resource.Length <= MaxResourceNameLength
        && resource.IndexOf('\0') < 0;

    private static byte[] ProtectWithDpapi(byte[] clearBytes)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
        }

        return ProtectedData.Protect(clearBytes, Entropy, DataProtectionScope.CurrentUser);
    }

    private static byte[] UnprotectWithDpapi(byte[] encryptedBytes)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("DPAPI is only available on Windows.");
        }

        return ProtectedData.Unprotect(encryptedBytes, Entropy, DataProtectionScope.CurrentUser);
    }

    private sealed class SecretEnvelope
    {
        [JsonPropertyName("v")]
        public int Version { get; set; }

        [JsonPropertyName("alg")]
        public string Algorithm { get; set; } = "";

        [JsonPropertyName("data")]
        public string Data { get; set; } = "";
    }
}
