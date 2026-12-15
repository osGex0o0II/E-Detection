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
    : ObservableObject
{
    /// <summary>
    /// About data is created with the shell but performs no registry, memory or
    /// file queries until the About category calls EnsureLoadedAsync.
    /// </summary>
    public AboutViewModel About { get; } = new();

    // Auto-save is the only detection-settings save path.  The status row is
    // path-free and only describes the two real states the user can act on.
    public string DetectionConfigStatusText =>
        !IsRunning && IsDetectionConfigDirty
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
        RefreshLocalDiagnostics();
        AppearanceChanged?.Invoke(this, EventArgs.Empty);
        if (thresholdsSaved && preferencesSaved)
        {
            ShowSettingsFeedback("设置已恢复默认值。", InfoBarSeverity.Success);
            AddLog("设置", "设置已恢复默认值。");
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
            RefreshSecureCredentialStatus();
            if (HasAnySavedSecret)
            {
                ShowSettingsFeedback("未能清除全部已保存的密钥，请稍后重试。", InfoBarSeverity.Warning);
                return;
            }

            ShowSettingsFeedback("已清除保存的密钥。", InfoBarSeverity.Success);
            AddLog("安全", "已清除保存的全部密钥。");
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

    private void RefreshSecureCredentialStatus()
    {
        HasAnySavedSecret = _credentials.HasAnySavedSecret();
        RefreshPushChannelSecretStatuses();
        ClearAllSavedSecretsCommand.NotifyCanExecuteChanged();
    }

}
