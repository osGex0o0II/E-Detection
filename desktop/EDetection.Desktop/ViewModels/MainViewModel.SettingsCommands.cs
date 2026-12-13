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
        ILlmAssistantSettings
{
    /// <summary>
    /// About data is created with the shell but performs no registry, memory or
    /// file queries until the About category calls EnsureLoadedAsync.
    /// </summary>
    public AboutViewModel About { get; } = new();

    // Auto-save is the only detection-settings save path.  The status row is
    // path-free and only describes the two real states the user can act on.
    public string DetectionConfigStatusText =>
        IsRunning
            ? "检测运行中：检测阈值与检测规则暂时锁定。"
            : IsDetectionConfigDirty
                ? "检测设置修改将在停止输入后自动保存。"
                : "检测设置已自动保存。";

    public event EventHandler? ImportDetectionConfigRequested;

    public event EventHandler? ExportDetectionConfigRequested;

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void ImportDetectionConfig()
    {
        if (IsRunning)
        {
            return;
        }

        CommitPendingEditsRequested?.Invoke(this, EventArgs.Empty);
        ImportDetectionConfigRequested?.Invoke(this, EventArgs.Empty);
    }

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void ExportDetectionConfig()
    {
        if (IsRunning)
        {
            return;
        }

        CommitPendingEditsRequested?.Invoke(this, EventArgs.Empty);
        ExportDetectionConfigRequested?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Validates an imported file and immediately applies and persists it.  A
    /// failed write leaves the edited values in place with the validation or
    /// save error in the page feedback, so the user can correct and retry.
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

        CancelDetectionAutoSave();
        ApplyDetectionConfig(config);
        RefreshDetectionConfigDirty();
        NotifyDetectionConfigSessionChanged();
        RefreshLocalDiagnostics();
        if (!FlushDetectionConfig())
        {
            return false;
        }

        ShowSettingsFeedback("检测设置已导入并自动保存。", InfoBarSeverity.Success);
        AddLog("设置", "检测设置已导入并自动保存。");
        return true;
    }

    /// <summary>
    /// Flushes pending edits first, then writes a copy of the saved values.
    /// It never changes the active path or the settings.json ConfigPath.
    /// </summary>
    public bool TryExportDetectionConfig(string path)
    {
        if (IsRunning)
        {
            ShowSettingsFeedback("检测运行中不可导出检测设置。", InfoBarSeverity.Warning);
            return false;
        }

        if (!FlushDetectionConfig())
        {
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

        lines.Add(Diagnostics.BuildClipboardText(includeHeader: false));
        try
        {
            CopyTextToClipboard(DiagnosticsRedactor.Redact(string.Join(Environment.NewLine, lines)));
            AddLog("状态检查", "已复制运行诊断信息。");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException
                                   or InvalidOperationException
                                   or UnauthorizedAccessException)
        {
            // The command lives on the workbench, so report there rather than
            // in the hidden Settings page's transient bar.
            RunSetupFeedbackText = "复制运行诊断失败，请解锁桌面后重试。";
            RunSetupFeedbackSeverity = InfoBarSeverity.Warning;
            IsRunSetupFeedbackOpen = true;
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
            "技术详情",
            About.TechnicalDetails,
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
            $"应用进程架构: {About.ProcessArchitectureText}",
            $"安装方式: {About.InstallMode}",
            "",
            Diagnostics.BuildClipboardText(includeHeader: false),
        ]);
        try
        {
            CopyTextToClipboard(DiagnosticsRedactor.Redact(text));
            AddLog("状态检查", "已复制脱敏诊断信息。");
            ShowSettingsFeedback("诊断信息已复制。", InfoBarSeverity.Success);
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

    [RelayCommand(CanExecute = nameof(CanEditRunConfiguration))]
    private void ResetSettingsToDefaults()
    {
        if (IsRunning)
        {
            return;
        }

        CancelDetectionAutoSave();
        ApplySettingsDefaults(_settings.CreateDefault());
        _activeDetectionConfigPath = Path.GetFullPath(DetectionConfigService.ResolveConfigPath(ConfigPath));
        ApplyDetectionConfig(_detectionConfig.CreateDefault());
        RefreshDetectionConfigDirty();
        var thresholdsSaved = FlushDetectionConfig();
        if (!thresholdsSaved)
        {
            // Do not let the in-memory reset masquerade as saved detector settings.
            _activeDetectionConfigPath = "";
            IsDetectionConfigDirty = true;
        }

        NotifyDetectionConfigSessionChanged();
        var preferencesSaved = SaveSettings();
        RefreshDesktopHealth();
        RefreshLocalDiagnostics();
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
        if (thresholdsSaved && preferencesSaved)
        {
            ShowSettingsFeedback("设置已恢复默认值。", InfoBarSeverity.Success);
            AddLog("设置", "设置已恢复默认值。");
        }
    }

    [RelayCommand]
    private void SaveLlmApiKey()
    {
        if (string.IsNullOrWhiteSpace(LlmEndpoint))
        {
            ShowSettingsFeedback("请填写 OpenAI 兼容的服务地址。", InfoBarSeverity.Warning);
            return;
        }

        if (IsCurrentLlmPresetKeyless)
        {
            ShowSettingsFeedback("此服务不需要密钥。", InfoBarSeverity.Warning);
            return;
        }

        var slot = CurrentLlmCredentialSlot;
        SaveSecureSecret(
            PendingLlmApiKey,
            secret => _credentials.SaveLlmApiKey(slot, secret),
            () => PendingLlmApiKey = "");
    }

    [RelayCommand(CanExecute = nameof(HasLlmApiKey))]
    private void ClearLlmApiKey()
    {
        var slot = CurrentLlmCredentialSlot;
        ClearSecureSecret(
            () => _credentials.ClearLlmApiKey(slot),
            () => _credentials.HasLlmApiKey(slot),
            "访问密钥已清除。");
    }

    private bool CanTestLlmConnection() => !IsTestingLlmConnection;

    [RelayCommand(CanExecute = nameof(CanTestLlmConnection))]
    private async Task TestLlmConnectionAsync()
    {
        IsTestingLlmConnection = true;
        LlmConnectionStatus.Run("正在测试智能助手连接…");
        try
        {
            var response = await _llmAssistant.TestConnectionAsync(this);
            // The status row stays a stable, readable result; response bodies
            // and provider diagnostics go only to the runtime log.
            LlmConnectionStatus.Succeed("智能助手连接成功");
            AddLog(
                "智能助手",
                string.IsNullOrWhiteSpace(response)
                    ? "连接测试成功，服务已响应。"
                    : $"连接测试成功，服务响应: {response}");
        }
        catch (Exception ex) when (ex is HttpRequestException
                                   or InvalidOperationException
                                   or TaskCanceledException
                                   or UriFormatException
                                   or JsonException)
        {
            LlmConnectionStatus.Fail("智能助手连接失败");
            AddLog("智能助手提醒", $"连接测试失败: {ex.Message}");
        }
        finally
        {
            IsTestingLlmConnection = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasAnySavedSecret))]
    private void ClearAllSavedSecrets()
    {
        try
        {
            // The app-local store is one file; deleting it also removes the
            // legacy ntfy/Bark and per-channel resources.  Do not follow with
            // per-resource clears, which would recreate an empty file.
            _credentials.ClearAllSavedSecrets();
            PendingLlmApiKey = "";
            RefreshSecureCredentialStatus();
            if (HasAnySavedSecret)
            {
                ShowSettingsFeedback("未能清除全部已保存的密钥，请稍后重试。", InfoBarSeverity.Warning);
                return;
            }

            ShowSettingsFeedback("已清除保存的密钥。", InfoBarSeverity.Success);
            AddLog("安全", "已清除保存的智能助手与推送渠道密钥。");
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
                DesktopNotificationTestStatus.Succeed("已发送测试通知");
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

        AddLog("桌面通知", "已打开 Windows 通知设置。");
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
            ShowSettingsFeedback("访问密钥已保存在本应用。", InfoBarSeverity.Success);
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
        var slot = CurrentLlmCredentialSlot;
        HasLlmApiKey = _credentials.HasLlmApiKey(slot);
        LlmApiKeyStatusText = HasLlmApiKey
            ? "已保存在本应用"
            : "尚未保存";
        HasAnySavedLlmApiKey = _credentials.HasAnySavedSecret();
        RefreshPushChannelSecretStatuses();
        OnPropertyChanged(nameof(HasAnySavedSecret));
        ClearAllSavedSecretsCommand.NotifyCanExecuteChanged();
    }

}
