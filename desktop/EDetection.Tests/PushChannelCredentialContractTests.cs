using System.Text.Json;
using EDetection.Desktop.Models;

namespace EDetection.Tests;

public sealed class PushChannelCredentialContractTests
{
    [Fact]
    public void VaultUsesTheChannelResourceAndKeepsLegacyResourcesReadable()
    {
        var vault = ReadSource("desktop/EDetection.Desktop/Services/SecureCredentialService.cs");
        var abstractions = ReadSource("desktop/EDetection.Desktop.Core/Services/AppNetworkAbstractions.cs");

        Assert.Contains(".PushChannel.", vault);
        Assert.Contains("PushChannelResourcePrefix", vault);
        Assert.Contains("\"legacy-ntfy\"", vault);
        Assert.Contains("\"legacy-bark\"", vault);
        Assert.Contains("NtfyTokenResource", vault);
        Assert.Contains("BarkDeviceKeyResource", vault);
        Assert.Contains("ClearAllPushChannelSecrets", vault);
        Assert.Contains("FileSecretVault", vault);
        Assert.Contains("_vault.EnumerateResources()", vault);
        Assert.Contains("_vault.ClearAll()", vault);
        Assert.DoesNotContain("Windows.Security.Credentials", vault);
        Assert.DoesNotContain("PasswordVault", vault);
        Assert.Contains("GetPushChannelSecret(string channelId, PushCredentialSlot slot)", abstractions);
        Assert.Contains("SavePushChannelSecret(string channelId, PushCredentialSlot slot, string secret)", abstractions);
        Assert.Contains("ClearPushChannelSecret(string channelId, PushCredentialSlot slot)", abstractions);
        Assert.Contains("HasPushChannelSecret(string channelId, PushCredentialSlot slot)", abstractions);
        Assert.Contains("ClearAllPushChannelSecrets()", abstractions);
    }

    [Fact]
    public void SettingsNeverSerializeChannelSecrets()
    {
        var settings = new AppSettings
        {
            PushPolicy = PushChannelPolicy.All,
            PushChannels =
            [
                new PushChannelSettings
                {
                    Id = "channel-1",
                    Provider = PushChannelProviders.Bark,
                    Name = "Bark",
                    Enabled = true,
                    ServerUrl = "https://api.day.app",
                    Group = "E-Detection",
                    CredentialSlot = (int)PushCredentialSlot.Primary,
                },
            ],
        };

        var json = JsonSerializer.Serialize(settings);

        Assert.DoesNotContain("device_key", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PendingSecret", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Authorization", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\"PushChannels\"", json, StringComparison.Ordinal);
        Assert.Contains("\"PushPolicy\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void RuntimeLoggingOnlyUsesTheSanitizedDispatcherResult()
    {
        var window = ReadSource("desktop/EDetection.Desktop/MainWindow.xaml.cs");
        var dispatcher = ReadSource("desktop/EDetection.Desktop.Core/Services/PushChannelDispatcher.cs");

        Assert.Contains("LogPushChannel(channelResult)", window);
        Assert.Contains("ViewModel.GetPushChannelSettingsSnapshot()", window);
        Assert.Contains("ViewModel.PushPolicy", window);
        Assert.DoesNotContain("Authorization", window);
        Assert.DoesNotContain("device_key", window, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PendingSecret", window);
        Assert.DoesNotContain("result.Body", window);
        Assert.Contains("DiagnosticsRedactor.Redact", dispatcher);
        Assert.Contains("DiagnosticsRedactor.Redact", ReadSource("desktop/EDetection.Desktop.Core/Services/NtfyNotificationService.cs"));
        Assert.Contains("DiagnosticsRedactor.Redact", ReadSource("desktop/EDetection.Desktop.Core/Services/BarkNotificationService.cs"));
    }

    [Fact]
    public void MultiChannelSurfaceExposesIndependentAddEditTestDeleteAndOrderingActions()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml");
        var codeBehind = ReadSource("desktop/EDetection.Desktop/Views/Settings/PushChannelsSettingsSection.xaml.cs");
        var viewModel = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.PushChannels.cs");

        foreach (var required in new[]
                 {
                     "ItemsSource=\"{Binding PushChannels}\"",
                     "Click=\"AddNtfyChannel_Click\"",
                     "Click=\"AddBarkChannel_Click\"",
                     "Text=\"{Binding Name, Mode=TwoWay",
                     "Text=\"{Binding ServerUrl, Mode=TwoWay",
                     "Text=\"{Binding Topic, Mode=TwoWay",
                     "Text=\"{Binding Group, Mode=TwoWay",
                     "Password=\"{Binding PendingSecret, Mode=TwoWay}\"",
                     "Click=\"SendTest_Click\"",
                     "Click=\"DeleteChannel_Click\"",
                     "Click=\"MoveUp_Click\"",
                     "Click=\"MoveDown_Click\"",
                 })
        {
            Assert.Contains(required, xaml, StringComparison.Ordinal);
        }

        foreach (var method in new[]
                 {
                     "AddPushChannel(string provider)",
                     "RemovePushChannel(PushChannelItemViewModel item)",
                     "MovePushChannel(PushChannelItemViewModel item, int offset)",
                     "SavePushChannelSecret(PushChannelItemViewModel item)",
                     "ClearPushChannelSecret(PushChannelItemViewModel item)",
                     "SendTestPushChannelAsync(PushChannelItemViewModel item)",
                 })
        {
            Assert.Contains(method, viewModel, StringComparison.Ordinal);
        }

        Assert.Contains("ConfirmationDialog.ConfirmDestructiveActionAsync", codeBehind);
        Assert.Contains("PushChannelCredentialMaintenance.DeleteChannel", viewModel);
        Assert.Contains("PushChannelCredentialMaintenance.ClearAll", viewModel);
        Assert.Contains("HasPushChannelSecret(", viewModel);
        Assert.Contains("密钥未能", viewModel);
    }

    private static string ReadSource(string relativePath)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "desktop", "EDetection.Desktop.slnx")))
            {
                return File.ReadAllText(Path.Combine(directory.FullName, relativePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }

        throw new DirectoryNotFoundException($"Could not locate the repository root from '{AppContext.BaseDirectory}'.");
    }
}
