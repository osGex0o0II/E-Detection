using System.Text.RegularExpressions;

namespace EDetection.Tests;

public sealed class SecretStorageSourceTests
{
    [Fact]
    public void FileVaultIsDpapiEncryptedAtomicAndBounded()
    {
        var vault = ReadSource("desktop/EDetection.Desktop.Core/Services/FileSecretVault.cs");

        Assert.Contains("DataProtectionScope.CurrentUser", vault);
        Assert.Contains("ProtectedData.Protect", vault);
        Assert.Contains("ProtectedData.Unprotect", vault);
        Assert.Contains("ReaderWriterLockSlim", vault);
        Assert.Contains("Flush(flushToDisk: true)", vault);
        Assert.Contains("File.Replace(", vault);
        Assert.Contains("File.Move(", vault);
        Assert.Contains("MaxFileBytes = 256 * 1024", vault);
        Assert.Contains("MaxSecretBytes = 16 * 1024", vault);
        Assert.Contains(".corrupt-", vault);
        Assert.Contains("\"dpapi-currentuser\"", vault);
        Assert.Contains("SecretVaultException", vault);
        Assert.DoesNotContain("File.WriteAllText(_storePath", vault);
        Assert.DoesNotContain("Encoding.UTF8.GetString(clearBytes)", vault);
    }

    [Fact]
    public void SecureCredentialServiceNoLongerUsesWindowsCredentialLocker()
    {
        var service = ReadSource("desktop/EDetection.Desktop/Services/SecureCredentialService.cs");
        var pushItem = ReadSource("desktop/EDetection.Desktop/ViewModels/PushChannelItemViewModel.cs");
        var settingsView = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var actions = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var pushCommands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.PushChannels.cs");

        Assert.Contains("FileSecretVault", service);
        Assert.Contains("_vault.ClearAll()", service);
        Assert.DoesNotContain("Windows.Security.Credentials", service);
        Assert.DoesNotContain("PasswordVault", service);
        foreach (var source in new[] { pushItem, settingsView, actions, commands, pushCommands })
        {
            Assert.DoesNotContain("Windows 凭据管理器", source);
        }

        Assert.Contains("已保存在本应用", service);
        Assert.Contains("已保存在本应用", pushItem);
        Assert.Contains("已保存在本应用", pushCommands);
    }

    [Fact]
    public void LegacyMigrationIsMarkerDrivenAndUsesTheShellAdapter()
    {
        var migration = ReadSource("desktop/EDetection.Desktop.Core/Services/LegacySecretMigration.cs");
        var adapter = ReadSource("desktop/EDetection.Desktop/Services/LegacyCredentialMigrator.cs");
        var app = ReadSource("desktop/EDetection.Desktop/App.xaml.cs");
        var host = ReadSource("desktop/EDetection.Desktop/Composition/AppHost.cs");

        Assert.Contains("if (vault.MarkerExists)", migration);
        Assert.Contains("if (vault.StoreExists)", migration);
        Assert.Contains("vault.ImportAll(entries)", migration);
        Assert.Contains("vault.Get(resource)", migration);
        Assert.Contains("vault.ClearAll()", migration);
        Assert.Contains("credential.Remove()", migration);
        Assert.Contains("PasswordVault", adapter);
        Assert.Contains("ILegacyCredentialSource", adapter);
        Assert.Contains("FileSecretVault.IsLegacyLlmResource", adapter);
        Assert.Contains("MigrateIfNeeded()", app);
        Assert.Contains("AddSingleton<FileSecretVault>()", host);
        Assert.Contains("AddSingleton<LegacyCredentialMigrator>()", host);
    }

    [Fact]
    public void LegacyLlmVaultCleanupOnlyTargetsTheRemovedAssistantPrefix()
    {
        var vault = ReadSource("desktop/EDetection.Desktop.Core/Services/FileSecretVault.cs");
        var migration = ReadSource("desktop/EDetection.Desktop.Core/Services/LegacySecretMigration.cs");
        var service = ReadSource("desktop/EDetection.Desktop/Services/SecureCredentialService.cs");

        Assert.Contains("LegacyLlmResourcePrefix = \"E-Detection.Desktop.LLM.ApiKey\"", vault);
        Assert.Contains("IsLegacyLlmResource", vault);
        Assert.Contains("CleanupLegacyLlmCore", vault);
        Assert.Contains("FileSecretVault.IsLegacyLlmResource", migration);
        Assert.Contains("_vault.EnumerateResources()", service);
        Assert.Contains("_vault.ClearAll()", service);
        Assert.DoesNotContain("ClearLlmApiKey", service);
    }

    [Fact]
    public void ClearSavedSecretsCopyAndTooltipShareTheWholeStoreScope()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var actions = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");

        Assert.Contains("删除全部已保存密钥", xaml);
        Assert.Contains("ToolTipService.ToolTip=\"从本应用存储删除全部已保存密钥\"", xaml);
        Assert.Contains("从本应用存储删除全部已保存密钥", actions);
    }

    [Fact]
    public void UninstallRemovesSecretsButKeepsSettingsAndReports()
    {
        var uninstall = ReadSource("desktop/scripts/Uninstall-Desktop.ps1");
        var installer = ReadSource("desktop/installer/E-Detection.Desktop.iss");

        Assert.Contains("function Remove-SavedSecrets", uninstall);
        Assert.Contains("secrets.dat", uninstall);
        Assert.Contains("secrets.migrated", uninstall);
        Assert.Contains("secrets.dat.*.tmp", uninstall);
        Assert.Contains("secrets.dat.corrupt-*", uninstall);
        Assert.Contains("PasswordVault", uninstall);
        Assert.DoesNotContain("Remove-Item -LiteralPath $settingsDirectory -Recurse -Force\" -ErrorAction", uninstall);

        Assert.Contains("[UninstallDelete]", installer);
        Assert.Contains(
            "Type: files; Name: \"{%LOCALAPPDATA|{localappdata}}\\E-Detection\\Desktop\\secrets.dat\"",
            installer);
        Assert.Contains(
            "Type: files; Name: \"{%LOCALAPPDATA|{localappdata}}\\E-Detection\\Desktop\\secrets.migrated\"",
            installer);
        Assert.DoesNotContain("Type: filesandordirs; Name: \"{%", installer);
        Assert.DoesNotContain("Type: filesandordirs; Name: \"{localappdata}", installer);
        Assert.Contains("if (CurUninstallStep = usPostUninstall) and RemoveSettingsRequested then", installer);
        Assert.Contains("DelTree(Settings, True, True, True)", installer);
        Assert.Contains("CompareText(ParamStr(I), '/RemoveSettings') = 0", installer);
        Assert.DoesNotContain("/RemoveSettings", installer[..installer.IndexOf("[Code]", StringComparison.Ordinal)]);
    }

    [Fact]
    public void SettingsAndLogsNeverSerializeSecretValues()
    {
        var settings = ReadSource("desktop/EDetection.Desktop.Core/Models/AppSettings.cs");
        var push = ReadSource("desktop/EDetection.Desktop.Core/Models/PushChannelSettings.cs");
        var vault = ReadSource("desktop/EDetection.Desktop.Core/Services/FileSecretVault.cs");

        foreach (var source in new[] { settings, push })
        {
            Assert.DoesNotContain("PendingSecret", source);
            Assert.DoesNotContain("ApiKey\"", source);
            Assert.DoesNotContain("device_key", source, StringComparison.OrdinalIgnoreCase);
        }

        // Diagnostics only receive resource names and error codes.
        foreach (Match write in Regex.Matches(vault, @"StartupDiagnostics\.Write\((?<body>[\s\S]*?)\);"))
        {
            var body = write.Groups["body"].Value;
            Assert.DoesNotContain("clearBytes", body);
            Assert.DoesNotContain("encrypted", body);
            Assert.DoesNotContain("secret}", body);
            Assert.DoesNotContain("secret)", body);
        }
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(
                    directory.FullName,
                    relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
