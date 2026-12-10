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
    /// <summary>
    /// About data is created with the shell but performs no registry, memory or
    /// file queries until the About category calls EnsureLoadedAsync.
    /// </summary>
    public AboutViewModel About { get; } = new();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetectionConfigStatusText))]
    public partial bool HasPendingImportedDetectionConfig { get; set; }

    // The settings surface never prints a path or file name.  These four
    // states are also the only status copy the regular UI shows.
    public string DetectionConfigStatusText =>
        string.IsNullOrWhiteSpace(_activeDetectionConfigPath)
            ? "检测设置尚未载入"
            : HasPendingImportedDetectionConfig
                ? "导入尚未应用"
                : IsDetectionConfigDirty
                    ? "有未保存修改"
                    : "检测设置已载入";

    /// <summary>
    /// True while a detector editor has focus or an uncommitted edit.  The
    /// NumberBox text is committed on focus loss, so the dirty comparison alone
    /// would leave Apply disabled during typing.
    /// </summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanApplyDetectionSettings))]
    [NotifyPropertyChangedFor(nameof(DetectionSaveActionVisibility))]
    [NotifyCanExecuteChangedFor(nameof(ApplyDetectionSettingsCommand))]
    public partial bool HasPendingDetectionEdit { get; set; }

    public bool CanApplyDetectionSettings =>
        CanEditRunConfiguration
        && !string.IsNullOrWhiteSpace(_activeDetectionConfigPath)
        && (IsDetectionConfigDirty || HasPendingDetectionEdit);

    public string DetectionApplyHintText => IsRunning
        ? "检测运行中：运行结束后可应用；其他设置自动保存"
        : "检测设置修改后点击“应用”；其他设置自动保存";

    // The run-setup readiness row offers the same commit action as the
    // settings page header, so a dirty detector config does not require
    // hunting through another page.
    public Visibility DetectionSaveActionVisibility =>
        CanApplyDetectionSettings ? Visibility.Visible : Visibility.Collapsed;

    public event EventHandler? ImportDetectionConfigRequested;

    public event EventHandler? ExportDetectionConfigRequested;

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void ImportDetectionConfig()
    {
        if (IsRunning)
        {
            return;
        }

        ImportDetectionConfigRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void ExportDetectionConfig()
    {
        if (IsRunning)
        {
            return;
        }

        ExportDetectionConfigRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Validates an imported file and replaces the edited values in one step.
    /// The persisted active path stays untouched; an empty active path falls
    /// back to the default user config so Apply still has a valid target.
    /// Imported values remain unsaved until Apply, which is what the
    /// "导入尚未应用" status communicates.
    /// </summary>
    public bool TryImportDetectionConfig(string path)
    {
        if (IsRunning)
        {
            ShowSettingsFeedback("检测运行中不可导入检测设置。", InfoBarSeverity.Warning);
            return false;
        }

        if (!_detectionConfig.TryLoadValidated(path, out var config, out var error))
        {
            ShowSettingsFeedback(error ?? "检测设置无法导入。", InfoBarSeverity.Warning);
            AddLog("设置警告", "检测设置导入失败。");
            return false;
        }

        if (string.IsNullOrWhiteSpace(_activeDetectionConfigPath))
        {
            _activeDetectionConfigPath = Path.GetFullPath(DetectionConfigService.DefaultUserConfigPath);
        }

        ApplyDetectionConfig(config);
        HasPendingImportedDetectionConfig = !DetectionConfigSettingsComparer.AreEqual(
            config,
            _loadedDetectionConfig);
        RefreshDetectionConfigDirty();
        NotifyDetectionConfigSessionChanged();
        RefreshLocalDiagnostics();
        ShowSettingsFeedback(
            HasPendingImportedDetectionConfig
                ? "检测设置已导入，尚未应用。"
                : "检测设置已载入。",
            InfoBarSeverity.Success);
        return true;
    }

    /// <summary>
    /// Writes a copy of the values currently in the editors.  It never changes
    /// the active path, the saved baseline, or the settings.json ConfigPath.
    /// </summary>
    public bool TryExportDetectionConfig(string path)
    {
        if (IsRunning)
        {
            ShowSettingsFeedback("检测运行中不可导出检测设置。", InfoBarSeverity.Warning);
            return false;
        }

        try
        {
            if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("请选择支持的检测设置文件。", nameof(path));
            }

            _detectionConfig.Save(path, CaptureDetectionConfig());
            ShowSettingsFeedback("检测设置已导出。", InfoBarSeverity.Success);
            return true;
        }
        catch (Exception ex) when (ex is IOException
                                   or UnauthorizedAccessException
                                   or ArgumentException
                                   or NotSupportedException
                                   or System.Security.SecurityException)
        {
            // Exception messages can contain the chosen path; the settings
            // surface stays path-free and only the generic failure is shown.
            ShowSettingsFeedback("检测设置导出失败。", InfoBarSeverity.Warning);
            AddLog("设置警告", "检测设置导出失败。");
            return false;
        }
    }

    [RelayCommand]
    private void RefreshAboutDiagnostics()
    {
        RefreshDiagnostics();
        RefreshDesktopHealth();
        About.Refresh();
    }

    [RelayCommand]
    private void CopyRunDiagnostics()
    {
        // The workbench failure panel needs run/report state, not the full
        // About page snapshot (build metadata, hardware, install paths).  Keep
        // this copy short and path-redacted so it can be pasted into a run
        // support thread.
        var lines = new List<string>
        {
            "运行诊断: 已脱敏本机路径和凭据",
            $"状态: {WorkbenchStatusText}",
            $"报告: {(string.IsNullOrWhiteSpace(WorkbenchReportPath) ? "未生成" : WorkbenchReportPath)}",
        };
        if (LastFailureText != "暂无失败")
        {
            lines.Add($"最近错误: {LastFailureText}");
        }

        lines.Add(Diagnostics.BuildClipboardText());
        try
        {
            CopyTextToClipboard(DiagnosticsRedactor.Redact(string.Join(Environment.NewLine, lines)));
            AddLog("状态检查", "已复制运行诊断信息。");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
                                   or InvalidOperationException
                                   or UnauthorizedAccessException)
        {
            ShowSettingsFeedback("复制运行诊断失败，请解锁桌面后重试。", InfoBarSeverity.Warning);
            AddLog("状态检查提醒", "复制运行诊断失败。");
        }
    }

    [RelayCommand]
    private async Task CopyAboutDiagnosticsAsync()
    {
        // Copy what the About page shows, not only the live run diagnostics.
        // The About snapshot is lazy, so wait for it before composing text.
        await About.EnsureLoadedAsync();
        var text = string.Join(Environment.NewLine,
        [
            "诊断信息: 已脱敏本机路径和凭据",
            $"检查时间: {DateTime.Now:yyyy-MM-dd HH:mm:ss}",
            "",
            "应用与构建",
            $"版本: {About.ProductVersion}",
            $"构建: {About.CommitText}",
            $"配置: {About.ConfigurationText}",
            $"构建日期: {About.BuildDateText}",
            $"运行时: {About.RuntimeText}",
            "",
            "桌面健康",
            $"状态摘要: {DesktopHealth.SummaryText}",
            $"系统通知: {DesktopHealth.NotificationText}",
            $"登录自启动: {DesktopHealth.StartupText}",
            $"设置保存: {DesktopHealth.SettingsText}",
            $"应用文件: {DesktopHealth.PackageText}",
            $"检测功能: {DesktopHealth.BackendText}",
            $"安装状态: {DesktopHealth.InstallText}",
            "",
            "系统与硬件",
            $"操作系统: {About.OsName}",
            $"系统版本: {About.OsVersionText}",
            $"系统内部版本: {About.OsBuildText}",
            $"处理器: {About.CpuName}",
            $"逻辑处理器: {About.CpuCores}",
            $"内存: {About.Memory}",
            $"系统架构: {About.Architecture}",
            $"{About.ProcessArchitectureText}",
            $"安装方式: {About.InstallMode}",
            "",
            Diagnostics.BuildClipboardText(),
        ]);
        try
        {
            CopyTextToClipboard(DiagnosticsRedactor.Redact(text));
            AddLog("状态检查", "已复制脱敏诊断信息。");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
                                   or InvalidOperationException
                                   or UnauthorizedAccessException)
        {
            // Clipboard access can fail while the workstation is locked.
            // Keep the command from crashing the shell and tell the user.
            ShowSettingsFeedback("复制诊断信息失败，请解锁桌面后重试。", InfoBarSeverity.Warning);
            AddLog("状态检查提醒", "复制诊断信息失败。");
        }
    }

    [RelayCommand(CanExecute = nameof(CanApplyDetectionSettings))]
    private void ApplyDetectionSettings()
    {
        if (IsRunning)
        {
            return;
        }

        // A click can arrive after the editor reverted to its saved value; the
        // pending flag is what kept the button enabled, so consume it instead
        // of writing an unchanged file.
        if (!IsDetectionConfigDirty)
        {
            HasPendingDetectionEdit = false;
            HasPendingImportedDetectionConfig = false;
            return;
        }

        if (!SaveDetectionConfig())
        {
            return;
        }

        HasPendingDetectionEdit = false;
        HasPendingImportedDetectionConfig = false;
        SaveSettings();
        ShowSettingsFeedback("检测设置已保存并应用。", InfoBarSeverity.Success);
        AddLog("设置", "检测设置已保存并应用。");
        NotifyDetectionConfigSessionChanged();
    }

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void ResetSettingsToDefaults()
    {
        if (IsRunning)
        {
            return;
        }

        HasPendingDetectionEdit = false;
        HasPendingImportedDetectionConfig = false;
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
        ClearSecureSecret(_credentials.ClearLlmApiKey, () => _credentials.HasLlmApiKey, "访问密钥已清除。");
    }

    private bool CanTestLlmConnection() => !IsTestingLlmConnection;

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
            LlmConnectionStatus.Succeed($"LLM 连接测试成功 · {detail}");
            AddLog("智能助手", "LLM 连接测试成功。");
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException
                                   or JsonException)
        {
            LlmConnectionStatus.Fail($"LLM 连接测试失败: {ex.Message}");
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
        ClearSecureSecret(_credentials.ClearNtfyToken, () => _credentials.HasNtfyToken, "ntfy 访问密钥已清除。");
    }

    [RelayCommand]
    private void SaveBarkDeviceKey()
    {
        SaveSecureSecret(PendingBarkDeviceKey, _credentials.SaveBarkDeviceKey, () => PendingBarkDeviceKey = "");
    }

    [RelayCommand(CanExecute = nameof(HasBarkDeviceKey))]
    private void ClearBarkDeviceKey()
    {
        ClearSecureSecret(_credentials.ClearBarkDeviceKey, () => _credentials.HasBarkDeviceKey, "Bark 设备密钥已清除。");
    }

    [RelayCommand(CanExecute = nameof(HasAnySavedSecret))]
    private void ClearAllSavedSecrets()
    {
        try
        {
            _credentials.ClearLlmApiKey();
            _credentials.ClearNtfyToken();
            _credentials.ClearBarkDeviceKey();
            RefreshSecureCredentialStatus();
            if (HasAnySavedSecret)
            {
                ShowSettingsFeedback("未能清除全部已保存的密钥，请稍后重试。", InfoBarSeverity.Warning);
                return;
            }

            PendingLlmApiKey = "";
            PendingNtfyToken = "";
            PendingBarkDeviceKey = "";
            ShowSettingsFeedback("已清除保存的密钥。", InfoBarSeverity.Success);
            AddLog("安全", "已清除保存的 LLM、ntfy 与 Bark 密钥。");
        }
        catch (Exception ex)
        {
            ShowSettingsFeedback($"清除保存的密钥失败: {ex.Message}", InfoBarSeverity.Warning);
        }
    }

    [RelayCommand]
    private void TestDesktopNotification()
    {
        if (!EnableDesktopNotifications)
        {
            DesktopNotificationTestStatus.Fail("桌面通知未启用");
            return;
        }

        DesktopNotificationTestStatus.Run("正在发送桌面通知测试…");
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
                DesktopNotificationTestStatus.Succeed("桌面通知测试已发送");
            }

            return;
        }

        AddLog("桌面通知提醒", $"Windows 未显示桌面通知: {request.Title}");
        if (request.Kind is DesktopNotificationKind.Success && !request.ForwardToRemoteNotifications)
        {
            DesktopNotificationTestStatus.Fail("Windows 未显示桌面通知，请检查系统通知设置");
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
            return;
        }

        if (string.IsNullOrWhiteSpace(NtfyServerUrl) || string.IsNullOrWhiteSpace(NtfyTopic))
        {
            NtfyTestStatus.Fail("ntfy 设置不完整，请填写服务地址和主题");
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
                AddLog("消息推送", "已发送 ntfy 测试推送。");
                return;
            }

            NtfyTestStatus.Fail("ntfy 推送未启用或设置不完整");
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException)
        {
            NtfyTestStatus.Fail($"ntfy 测试推送失败: {ex.Message}");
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
            return;
        }

        if (string.IsNullOrWhiteSpace(BarkServerUrl) || !HasBarkDeviceKey)
        {
            BarkTestStatus.Fail("Bark 设置不完整，请填写服务地址并保存设备密钥");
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
                AddLog("消息推送", "已发送 Bark 测试推送。");
                return;
            }

            BarkTestStatus.Fail("Bark 推送未启用或设置不完整");
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException)
        {
            BarkTestStatus.Fail($"Bark 测试推送失败: {ex.Message}");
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
            ShowSettingsFeedback("请输入要保存的密钥。", InfoBarSeverity.Warning);
            return;
        }

        try
        {
            save(value);
            clearInput();
            RefreshSecureCredentialStatus();
            ShowSettingsFeedback("密钥已保存到本机安全存储。", InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowSettingsFeedback($"保存密钥失败: {ex.Message}", InfoBarSeverity.Warning);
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
                ShowSettingsFeedback("未能清除密钥，请稍后重试。", InfoBarSeverity.Warning);
                return;
            }

            ShowSettingsFeedback(successMessage, InfoBarSeverity.Success);
        }
        catch (Exception ex)
        {
            ShowSettingsFeedback($"清除密钥失败: {ex.Message}", InfoBarSeverity.Warning);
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
        OnPropertyChanged(nameof(HasAnySavedSecret));
        ClearAllSavedSecretsCommand.NotifyCanExecuteChanged();
    }

}
