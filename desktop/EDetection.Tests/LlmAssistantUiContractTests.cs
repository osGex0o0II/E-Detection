using System.Text.Json;
using System.Text.RegularExpressions;
using EDetection.Desktop.Models;

namespace EDetection.Tests;

public sealed class LlmAssistantUiContractTests
{
    [Fact]
    public void AssistantSection_ExposesPresetPickerEditableFieldsAndRestoreLink()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var section = ExtractSection(xaml, "LlmSection", "NotificationsCategoryPanel");

        Assert.Contains("x:Name=\"LlmPresetComboBox\"", section);
        Assert.Contains("ItemsSource=\"{Binding LlmPresetOptions}\"", section);
        Assert.Contains("DisplayMemberPath=\"DisplayName\"", section);
        Assert.Contains("SelectionChanged=\"LlmPresetComboBox_SelectionChanged\"", section);
        Assert.Contains("Text=\"{Binding LlmEndpoint, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"", section);
        Assert.Contains("Text=\"{Binding LlmModel, Mode=TwoWay, UpdateSourceTrigger=LostFocus}\"", section);
        Assert.Contains("Content=\"恢复此预设默认值\"", section);
        Assert.Contains("Visibility=\"{Binding LlmRestorePresetVisibility}\"", section);
        Assert.Contains("Click=\"RestoreLlmPresetDefaults_Click\"", section);
    }

    [Fact]
    public void AssistantSection_ShowsPerServiceKeyStatusAndLocalHint()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var section = ExtractSection(xaml, "LlmSection", "NotificationsCategoryPanel");

        Assert.Contains("IsEnabled=\"{Binding IsLlmApiKeyInputEnabled}\"", section);
        Assert.Contains("Text=\"{Binding LlmApiKeyStatusText}\"", section);
        Assert.Contains("AutomationProperties.AutomationId=\"LlmApiKeyStatusText\"", section);
        Assert.Contains("Visibility=\"{Binding LlmApiKeyHintVisibility}\"", section);
        Assert.Contains("Text=\"此服务不需要密钥\"", section);
        Assert.Contains("Text=\"{Binding LlmDestinationHintText}\"", section);
        Assert.Contains("AutomationProperties.AutomationId=\"LlmDestinationHint\"", section);
    }

    [Fact]
    public void AssistantVisibleCopy_DropsLlmAndApiKeyTerms()
    {
        var xaml = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.xaml");
        var actions = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Actions.cs");
        var search = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Search.cs");
        var section = ExtractSection(xaml, "LlmSection", "NotificationsCategoryPanel");

        Assert.DoesNotContain("LLM", section);
        Assert.DoesNotContain("API Key", section);
        Assert.DoesNotContain("LLM 密钥", actions);
        Assert.DoesNotContain("LLM 与", actions);
        Assert.DoesNotContain("new(\"LLM", search);
        Assert.Contains("已保存的智能助手密钥不会被删除", actions);
        Assert.Contains("智能助手与全部推送渠道密钥", actions);
    }

    [Fact]
    public void ConnectionStatus_OnlyShowsGenericResultWhileDetailsGoToTheLog()
    {
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var test = ExtractMethod(commands, "TestLlmConnectionAsync");

        Assert.Contains("LlmConnectionStatus.Succeed(\"智能助手连接成功\")", test);
        Assert.Contains("LlmConnectionStatus.Fail(\"智能助手连接失败\")", test);
        Assert.Contains("AddLog(\"智能助手提醒\", $\"连接测试失败: {ex.Message}\")", test);
        Assert.DoesNotContain("LlmConnectionStatus.Fail($", test);
    }

    [Fact]
    public void PresetSelection_ChangesOnlyEndpointAndModelAndAsksBeforeReplacingCustomValues()
    {
        var assistant = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Assistant.cs");
        var view = ReadSource("desktop/EDetection.Desktop/Views/SettingsView.Assistant.cs");
        var select = ExtractMethod(assistant, "SelectLlmPreset");

        Assert.Contains("LlmEndpoint = preset.Endpoint;", select);
        Assert.Contains("LlmModel = preset.Model;", select);
        Assert.Contains("SelectedLlmPresetIndex = index;", select);
        Assert.DoesNotContain("EnableLlmAssistant =", select);
        Assert.DoesNotContain("SaveLlmApiKey", select);
        Assert.DoesNotContain("ClearLlmApiKey", select);

        Assert.Contains("ShouldConfirmLlmPresetReplacement(requestedIndex)", view);
        Assert.Contains("将替换当前服务地址和模型，已保存密钥不会删除。", view);
        Assert.Contains("SelectLlmPreset(requestedIndex);", view);
        Assert.Contains("恢复此预设默认值？", view);
        Assert.Contains("只会恢复服务地址和模型，不会修改启用开关或删除已保存的密钥。", view);
    }

    [Fact]
    public void EditingEndpointOrModel_SwitchesTheSelectorToCustom()
    {
        var assistant = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Assistant.cs");
        var endpointChanged = ExtractMethod(assistant, "OnLlmEndpointChanged");
        var modelChanged = ExtractMethod(assistant, "OnLlmModelChanged");

        Assert.Contains("MarkLlmPresetSelectionCustom();", endpointChanged);
        Assert.Contains("RefreshSecureCredentialStatus();", endpointChanged);
        Assert.Contains("MarkLlmPresetSelectionCustom();", modelChanged);
        Assert.Contains("public void SyncLlmPresetSelectionFromSettings()", assistant);
        Assert.Contains("LlmPresetCatalog.Match(LlmEndpoint, LlmModel)", assistant);
        Assert.Contains("LlmPresetCatalog.CustomPresetIndex", assistant);
    }

    [Fact]
    public void CurrentCredentialSlot_IsDerivedFromTheEndpointAndKeyStatusUsesThatSlot()
    {
        var assistant = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Assistant.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var refresh = ExtractMethod(commands, "RefreshSecureCredentialStatus");

        Assert.Contains("public string CurrentLlmCredentialSlot => LlmPresetCatalog.ResolveSlot(LlmEndpoint);", assistant);
        Assert.Contains("var slot = CurrentLlmCredentialSlot;", refresh);
        Assert.Contains("_credentials.HasLlmApiKey(slot);", refresh);
        Assert.Contains("MigrateLegacyLlmApiKeyForCurrentEndpoint", assistant);
        Assert.Contains("MigrateLegacyLlmApiKeyForCurrentEndpoint();", ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.cs"));
        Assert.Contains("已保存到 Windows 凭据管理器", refresh);
        Assert.Contains("尚未保存", refresh);
        Assert.Contains("_credentials.HasAnySavedSecret()", refresh);
    }

    [Fact]
    public void ResetAndClearAll_CoverEveryAssistantCredentialSlot()
    {
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");
        var commands = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsCommands.cs");
        var clearAll = ExtractMethod(commands, "ClearAllSavedSecrets");

        Assert.Contains("SyncLlmPresetSelectionFromSettings();", persistence);
        Assert.Contains("_credentials.ClearAllSavedSecrets();", clearAll);
        Assert.DoesNotContain("_credentials.ClearLlmApiKey();", commands);
        Assert.Contains("HasAnySavedLlmApiKey", ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.Properties.cs"));
    }

    [Fact]
    public void SettingsPersistenceAndModel_KeepSecretsAndPresetsOutOfJson()
    {
        var persistence = ReadSource("desktop/EDetection.Desktop/ViewModels/MainViewModel.SettingsPersistence.cs");
        var model = ReadSource("desktop/EDetection.Desktop.Core/Models/AppSettings.cs");
        var settingsVersion = ReadSource("desktop/EDetection.Desktop.Core/Models/SettingsServiceVersion.cs");
        var save = ExtractMethod(persistence, "TrySaveSettings");

        Assert.Contains("LlmEndpoint = LlmEndpoint,", save);
        Assert.Contains("LlmModel = LlmModel,", save);
        Assert.DoesNotContain("LlmApiKey", save);
        Assert.DoesNotContain("LlmPreset", save);

        Assert.DoesNotContain("ApiKey", model);
        Assert.DoesNotContain("Preset", model);
        Assert.Contains("Current = 10", settingsVersion);
    }

    [Fact]
    public void SettingsJson_KeepsOnlyTheConnectionFieldsAndVersionTen()
    {
        var json = JsonSerializer.Serialize(new AppSettings
        {
            SettingsVersion = 10,
            LlmEndpoint = "https://api.deepseek.com/v1",
            LlmModel = "deepseek-chat",
        });

        Assert.Contains("\"LlmEndpoint\":\"https://api.deepseek.com/v1\"", json);
        Assert.Contains("\"LlmModel\":\"deepseek-chat\"", json);
        Assert.Contains("\"SettingsVersion\":10", json);
        Assert.DoesNotContain("ApiKey", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Preset", json, StringComparison.OrdinalIgnoreCase);
    }

    private static string ExtractSection(string source, string startName, string endName)
    {
        var start = source.IndexOf($"x:Name=\"{startName}\"", StringComparison.Ordinal);
        var end = source.IndexOf($"x:Name=\"{endName}\"", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start, $"Could not extract {startName}.");
        return source[start..end];
    }

    private static string ExtractMethod(string source, string methodName)
    {
        var match = Regex.Match(
            source,
            $@"(?:(?:private|public|internal|protected)\s+)?(?:static\s+)?(?:partial\s+)?(?:async\s+)?(?:bool|void|Task|string)[^(]*\b{methodName}\b[\s\S]*?\n    }}\n",
            RegexOptions.Singleline);
        Assert.True(match.Success, $"{methodName} was not found.");
        return match.Value;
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
