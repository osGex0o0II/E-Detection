using Microsoft.UI.Xaml;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private async void ResetSettings_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await ConfirmActionAsync(
                    "重置设置？",
                    "将恢复检测阈值、检测设置文件路径、输入/输出目录、报告生成、窗口与托盘、主题与背景、诗词、通知开关与 ntfy/Bark 地址、更新检查方式、日志与报告历史上限的默认值。已保存的 LLM、ntfy 与 Bark 密钥不会被删除；如需清除请使用“清除已保存的密钥”。",
                    "重置设置"))
            {
                return;
            }

            ViewModel?.ResetSettingsToDefaultsCommand.Execute(null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法显示重置确认对话框", ex);
        }
    }

    private async void ClearRecentReports_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await ConfirmActionAsync("清空报告历史？", "这会移除应用中的报告历史记录，不会删除磁盘上的 Excel 报告。", "清空历史"))
            {
                ViewModel?.ClearRecentReportsCommand.Execute(null);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法显示清空确认对话框", ex);
        }
    }

    private async void ClearRuntimeLogs_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (await ConfirmActionAsync("清空运行记录？", "这会移除应用中的运行记录，无法恢复。", "清空记录"))
            {
                ViewModel?.ClearRuntimeLogsCommand.Execute(null);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法显示清空确认对话框", ex);
        }
    }

    private async void ClearSavedSecrets_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!await ConfirmActionAsync(
                    "清除已保存的密钥？",
                    "将从 Windows 凭据管理器删除已保存的 LLM、ntfy 与 Bark 密钥，并让使用这些密钥的测试与远程推送停止工作。其他设置和运行记录不会改变。",
                    "清除密钥"))
            {
                return;
            }

            ViewModel?.ClearAllSavedSecretsCommand.Execute(null);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法显示清除密钥确认对话框", ex);
        }
    }

    private async Task<bool> ConfirmActionAsync(string title, string content, string primaryButtonText) =>
        await ConfirmationDialog.ConfirmDestructiveActionAsync(
            XamlRoot,
            this,
            title,
            content,
            primaryButtonText);

    private async void BrowseConfigPath_Click(object sender, RoutedEventArgs e)
    {
        StorageFile? file;
        try
        {
            file = await PickFileAsync(".json");
        }
        catch (OperationCanceledException)
        {
            // The user dismissed the picker; keep the existing paths unchanged.
            return;
        }
        catch (Exception ex)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法打开检测设置文件选择器", ex);
            return;
        }

        if (file is not null && ViewModel is not null)
        {
            // Selecting a file only fills the pending path.  Loading stays a
            // separate, explicit action so a browse cannot replace the active
            // detection settings by accident.
            ViewModel.PendingConfigPath = file.Path;
            ViewModel.ReportPendingDetectionConfigSelected();
        }
    }

    private async void LoadDetectionConfig_Click(object sender, RoutedEventArgs e) =>
        await LoadPendingConfigWithConfirmationAsync();

    private async Task LoadPendingConfigWithConfirmationAsync()
    {
        if (ViewModel is null || ViewModel.IsRunning)
        {
            return;
        }

        if (ViewModel.IsDetectionConfigDirty
            && !await ConfirmActionAsync(
                "放弃未保存的检测设置？",
                "载入另一份检测设置会替换当前尚未保存的内容；原文件不会因此被覆盖。",
                "放弃修改并载入"))
        {
            return;
        }

        ViewModel.TryLoadPendingDetectionConfig(discardUnsavedChanges: true);
    }

    private async void SaveDetectionConfigAs_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is null || ViewModel.IsRunning)
        {
            return;
        }

        StorageFile? file;
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedFileName = "detection-config",
                DefaultFileExtension = ".json",
            };
            picker.FileTypeChoices.Add("检测设置文件", [".json"]);
            if (App.CurrentWindow is not null)
            {
                InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentWindow));
            }

            file = await picker.PickSaveFileAsync();
        }
        catch (OperationCanceledException)
        {
            // The user dismissed the picker; keep the existing paths unchanged.
            return;
        }
        catch (Exception ex)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法打开检测设置保存对话框", ex);
            return;
        }

        if (file is not null)
        {
            ViewModel.TrySaveDetectionConfigAs(file.Path);
        }
    }

    private static async Task<StorageFile?> PickFileAsync(params string[] fileTypes)
    {
        var picker = new FileOpenPicker();
        foreach (var fileType in fileTypes)
        {
            picker.FileTypeFilter.Add(fileType);
        }

        if (App.CurrentWindow is not null)
        {
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(App.CurrentWindow));
        }

        return await picker.PickSingleFileAsync();
    }
}
