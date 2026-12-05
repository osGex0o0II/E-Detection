using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
    : ObservableObject,
        INtfyNotificationSettings,
        ILlmAssistantSettings
{
    public bool TryLoadPendingDetectionConfig(bool discardUnsavedChanges)
    {
        if (IsRunning)
        {
            ShowSettingsFeedback("检测运行中不可切换阈值文件。", InfoBarSeverity.Warning);
            return false;
        }

        if (IsDetectionConfigDirty && !discardUnsavedChanges)
        {
            ShowSettingsFeedback("当前阈值尚未保存，请先保存或确认丢弃。", InfoBarSeverity.Warning);
            return false;
        }

        if (!_detectionConfig.TryLoadValidated(PendingConfigPath, out var config, out var error))
        {
            ShowSettingsFeedback(error ?? "阈值文件无法加载。", InfoBarSeverity.Warning);
            return false;
        }

        var path = Path.GetFullPath(DetectionConfigService.ResolveConfigPath(PendingConfigPath));
        _activeDetectionConfigPath = path;
        ConfigPath = path;
        ApplyDetectionConfig(config);
        AcceptDetectionConfigAsSaved();
        SaveSettings();
        NotifyDetectionConfigSessionChanged();
        RefreshLocalDiagnostics();
        ShowSettingsFeedback("已加载阈值文件。", InfoBarSeverity.Success);
        return true;
    }

    public bool TrySaveDetectionConfigAs(string path)
    {
        if (IsRunning)
        {
            ShowSettingsFeedback("检测运行中不可保存阈值文件。", InfoBarSeverity.Warning);
            return false;
        }

        try
        {
            if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("阈值文件必须为 .json 格式。", nameof(path));
            }

            var target = Path.GetFullPath(DetectionConfigService.ResolveConfigPath(path));
            _detectionConfig.Save(target, CaptureDetectionConfig());
            _activeDetectionConfigPath = target;
            ConfigPath = target;
            AcceptDetectionConfigAsSaved();
            SaveSettings();
            NotifyDetectionConfigSessionChanged();
            ShowSettingsFeedback("已将检测阈值另存为新文件。", InfoBarSeverity.Success);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            ShowSettingsFeedback($"另存为失败: {ex.Message}", InfoBarSeverity.Warning);
            return false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void SaveSettingsFromPage()
    {
        if (IsRunning)
        {
            return;
        }

        var thresholdsSaved = SaveDetectionConfig();
        RefreshDesktopHealth();
        RefreshLocalDiagnostics();
        if (thresholdsSaved)
        {
            SaveSettings();
            ShowSettingsFeedback("已保存至当前生效阈值文件。", InfoBarSeverity.Success);
            AddLog("设置", "设置已保存。");
        }
    }

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void ResetSettingsToDefaults()
    {
        if (IsRunning)
        {
            return;
        }

        ApplySettingsDefaults(_settings.CreateDefault());
        _activeDetectionConfigPath = Path.GetFullPath(DetectionConfigService.ResolveConfigPath(ConfigPath));
        ApplyDetectionConfig(_detectionConfig.CreateDefault());
        RefreshDetectionConfigDirty();
        var thresholdsSaved = SaveDetectionConfig();
        if (!thresholdsSaved)
        {
            // Do not let the in-memory reset masquerade as saved detector settings.
            _activeDetectionConfigPath = "";
            IsDetectionConfigDirty = true;
        }

        NotifyDetectionConfigSessionChanged();
        SaveSettings();
        RefreshDesktopHealth();
        RefreshLocalDiagnostics();
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
        if (thresholdsSaved)
        {
            ShowSettingsFeedback("设置已恢复默认值。", InfoBarSeverity.Success);
            AddLog("设置", "设置已恢复默认值。");
        }
    }

    [RelayCommand]
    private void SaveLlmApiKey()
    {
        SaveSecureSecret(PendingLlmApiKey, _credentials.SaveLlmApiKey, () => PendingLlmApiKey = "");
    }

    [RelayCommand(CanExecute = nameof(HasLlmApiKey))]
    private void ClearLlmApiKey()
    {
        ClearSecureSecret(_credentials.ClearLlmApiKey, () => _credentials.HasLlmApiKey, "LLM API Key 已清除。");
    }

    private bool CanTestLlmConnection() => !IsTestingLlmConnection;

    private bool CanRefreshPoetryStatus() => EnablePoetryStatus && !IsRefreshingPoetryStatus;

    [RelayCommand(CanExecute = nameof(CanRefreshPoetryStatus))]
    public async Task RefreshPoetryStatusAsync()
    {
        if (!EnablePoetryStatus || IsRefreshingPoetryStatus)
        {
            return;
        }

        IsRefreshingPoetryStatus = true;
        PoetryRefreshStatus.Run("正在刷新诗词…");
        try
        {
            var snapshot = await _poetryStatus.GetRandomAsync(
                PoetryServiceUrl,
                SelectedPoetryLanguageIndex);
            PoetryStatusText = snapshot.Text;
            PoetryStatusSourceText = string.IsNullOrWhiteSpace(snapshot.Source)
                ? "诗泉"
                : snapshot.Source;
            if (snapshot.IsFallback)
            {
                PoetryRefreshStatus.Fail("诗词服务不可用，已显示本地诗句");
            }
            else
            {
                PoetryRefreshStatus.Succeed("诗词已刷新");
            }
        }
        catch (Exception)
        {
            PoetryRefreshStatus.Fail("诗词刷新失败");
            throw;
        }
        finally
        {
            IsRefreshingPoetryStatus = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanTestLlmConnection))]
    private async Task TestLlmConnectionAsync()
    {
        IsTestingLlmConnection = true;
        LlmConnectionStatus.Run("正在测试 LLM 连接…");
        try
        {
            var response = await _llmAssistant.TestConnectionAsync(this);
            var detail = string.IsNullOrWhiteSpace(response)
                ? "服务已响应。"
                : $"服务已响应: {response}";
            LlmConnectionStatus.Succeed("LLM 连接测试成功");
            ShowSettingsFeedback($"LLM 连接测试成功，{detail}", InfoBarSeverity.Success);
            AddLog("智能助手", "LLM 连接测试成功。");
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException
                                   or JsonException)
        {
            LlmConnectionStatus.Fail("LLM 连接测试失败");
            ShowSettingsFeedback($"LLM 连接测试失败: {ex.Message}", InfoBarSeverity.Warning);
            AddLog("智能助手提醒", $"LLM 连接测试失败: {ex.Message}");
        }
        finally
        {
            IsTestingLlmConnection = false;
        }
    }

    [RelayCommand]
    private void SaveNtfyToken()
    {
        SaveSecureSecret(PendingNtfyToken, _credentials.SaveNtfyToken, () => PendingNtfyToken = "");
    }

    [RelayCommand(CanExecute = nameof(HasNtfyToken))]
    private void ClearNtfyToken()
    {
        ClearSecureSecret(_credentials.ClearNtfyToken, () => _credentials.HasNtfyToken, "ntfy Token 已清除。");
    }

    [RelayCommand]
    private void SaveBarkDeviceKey()
    {
        SaveSecureSecret(PendingBarkDeviceKey, _credentials.SaveBarkDeviceKey, () => PendingBarkDeviceKey = "");
    }

    [RelayCommand(CanExecute = nameof(HasBarkDeviceKey))]
    private void ClearBarkDeviceKey()
    {
        ClearSecureSecret(_credentials.ClearBarkDeviceKey, () => _credentials.HasBarkDeviceKey, "Bark 设备 Key 已清除。");
    }

    [RelayCommand]
    private void TestDesktopNotification()
    {
        if (!EnableDesktopNotifications)
        {
            ShowSettingsFeedback("请先启用桌面通知。", InfoBarSeverity.Warning);
            return;
        }

        DesktopNotificationRequested?.Invoke(
            this,
            new DesktopNotificationRequest(
                DesktopNotificationKind.Success,
                "E-Detection 桌面通知",
                $"桌面通知可以正常显示 · {DateTimeOffset.Now:HH:mm}",
                ForwardToRemoteNotifications: false));
    }

    public void ReportDesktopNotificationResult(DesktopNotificationRequest request, bool shown)
    {
        if (shown)
        {
            AddLog("桌面通知", $"已发送桌面通知: {request.Title}");
            if (request.Kind is DesktopNotificationKind.Success
                && !request.ForwardToRemoteNotifications
                && string.Equals(request.Title, "E-Detection 桌面通知", StringComparison.Ordinal))
            {
                ShowSettingsFeedback("已发送桌面通知测试。", InfoBarSeverity.Success);
            }

            return;
        }

        AddLog("桌面通知提醒", $"Windows 未显示桌面通知: {request.Title}");
        if (request.Kind is DesktopNotificationKind.Success && !request.ForwardToRemoteNotifications)
        {
            ShowSettingsFeedback("Windows 未显示桌面通知，请检查系统通知设置。", InfoBarSeverity.Warning);
        }
    }

    [RelayCommand]
    private void OpenSystemNotificationSettings()
    {
        if (!OpenUri(WindowsNotificationSettingsUri))
        {
            return;
        }

        ShowSettingsFeedback("已打开 Windows 通知设置。", InfoBarSeverity.Informational);
        AddLog("桌面通知", "已打开 Windows 通知设置。");
    }

    [RelayCommand]
    private void OpenSystemStartupSettings()
    {
        if (!OpenUri(WindowsStartupAppsSettingsUri))
        {
            return;
        }

        ShowSettingsFeedback("已打开 Windows 启动应用设置。", InfoBarSeverity.Informational);
        AddLog("窗口", "已打开 Windows 启动应用设置。");
    }

    private bool CanSendTestNtfyNotification() => !IsSendingTestNtfyNotification;

    [RelayCommand(CanExecute = nameof(CanSendTestNtfyNotification))]
    private async Task SendTestNtfyNotificationAsync()
    {
        if (!EnableNtfyNotifications)
        {
            NtfyTestStatus.Fail("ntfy 推送未启用");
            ShowSettingsFeedback("请先启用 ntfy 推送。", InfoBarSeverity.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(NtfyServerUrl) || string.IsNullOrWhiteSpace(NtfyTopic))
        {
            NtfyTestStatus.Fail("ntfy 配置不完整");
            ShowSettingsFeedback("请填写 ntfy 服务地址和主题。", InfoBarSeverity.Warning);
            return;
        }

        IsSendingTestNtfyNotification = true;
        NtfyTestStatus.Run("正在发送 ntfy 测试推送…");
        try
        {
            var request = new DesktopNotificationRequest(
                DesktopNotificationKind.Success,
                "E-Detection 测试推送",
                $"这是一条测试消息 · {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");

            if (await _ntfyNotifications.TrySendAsync(request, this))
            {
                NtfyTestStatus.Succeed("ntfy 测试推送已发送");
                ShowSettingsFeedback("测试推送已发送。", InfoBarSeverity.Success);
                AddLog("消息推送", "已发送 ntfy 测试推送。");
                return;
            }

            NtfyTestStatus.Fail("ntfy 推送未启用或配置不完整");
            ShowSettingsFeedback("ntfy 推送未启用或配置不完整。", InfoBarSeverity.Warning);
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException)
        {
            NtfyTestStatus.Fail("ntfy 测试推送失败");
            ShowSettingsFeedback($"测试推送失败: {ex.Message}", InfoBarSeverity.Warning);
            AddLog("推送提醒", $"ntfy 测试推送失败: {ex.Message}");
        }
        finally
        {
            IsSendingTestNtfyNotification = false;
        }
    }

    private bool CanSendTestBarkNotification() => !IsSendingTestBarkNotification;

    [RelayCommand(CanExecute = nameof(CanSendTestBarkNotification))]
    private async Task SendTestBarkNotificationAsync()
    {
        if (!EnableBarkNotifications)
        {
            BarkTestStatus.Fail("Bark 推送未启用");
            ShowSettingsFeedback("请先启用 Bark 推送。", InfoBarSeverity.Warning);
            return;
        }

        if (string.IsNullOrWhiteSpace(BarkServerUrl) || !HasBarkDeviceKey)
        {
            BarkTestStatus.Fail("Bark 配置不完整");
            ShowSettingsFeedback("请填写 Bark 服务地址并保存设备 Key。", InfoBarSeverity.Warning);
            return;
        }

        IsSendingTestBarkNotification = true;
        BarkTestStatus.Run("正在发送 Bark 测试推送…");
        try
        {
            var request = new DesktopNotificationRequest(
                DesktopNotificationKind.Success,
                "E-Detection 测试推送",
                $"这是一条测试消息 · {DateTimeOffset.Now:yyyy-MM-dd HH:mm}");

            if (await _barkNotifications.TrySendAsync(request, this))
            {
                BarkTestStatus.Succeed("Bark 测试推送已发送");
                ShowSettingsFeedback("测试推送已发送。", InfoBarSeverity.Success);
                AddLog("消息推送", "已发送 Bark 测试推送。");
                return;
            }

            BarkTestStatus.Fail("Bark 推送未启用或配置不完整");
            ShowSettingsFeedback("Bark 推送未启用或配置不完整。", InfoBarSeverity.Warning);
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException)
        {
            BarkTestStatus.Fail("Bark 测试推送失败");
            ShowSettingsFeedback($"测试推送失败: {ex.Message}", InfoBarSeverity.Warning);
            AddLog("推送提醒", $"Bark 测试推送失败: {ex.Message}");
        }
        finally
        {
            IsSendingTestBarkNotification = false;
        }
    }

    private void SaveSecureSecret(
        string value,
        Action<string> save,
        Action clearInput)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            ShowSettingsFeedback("请输入要保存的凭据。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            save(value);
            clearInput();
            RefreshSecureCredentialStatus();
            ShowSettingsFeedback("凭据已保存到 Windows 凭据。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowSettingsFeedback($"保存凭据失败: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    private void ClearSecureSecret(Action clear, Func<bool> stillHasSecret, string successMessage)
    {
        try
        {
            clear();
            RefreshSecureCredentialStatus();
            // The vault silently ignores removal failures, so confirm the read
            // path instead of trusting the call and claiming success.
            if (stillHasSecret())
            {
                ShowSettingsFeedback("未能清除凭据，请稍后重试或在 Windows 凭据管理器中手动删除。", InfoBarSeverity.Warning);
                return;
            }

            ShowSettingsFeedback(successMessage, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowSettingsFeedback($"清除凭据失败: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    private void RefreshSecureCredentialStatus()
    {
        LlmApiKeyStatusText = _credentials.LlmApiKeyStatusText;
        NtfyTokenStatusText = _credentials.NtfyTokenStatusText;
        BarkDeviceKeyStatusText = _credentials.BarkDeviceKeyStatusText;
        HasLlmApiKey = _credentials.HasLlmApiKey;
        HasNtfyToken = _credentials.HasNtfyToken;
        HasBarkDeviceKey = _credentials.HasBarkDeviceKey;
    }

}
