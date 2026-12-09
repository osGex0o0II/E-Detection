using EDetection.Desktop.ViewModels;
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

    private MainViewModel? _subscribedViewModel;

    private void SettingsRoot_DataContextChanged(FrameworkElement sender, DataContextChangedEventArgs args)
    {
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.ImportDetectionConfigRequested -= ViewModel_ImportDetectionConfigRequested;
            _subscribedViewModel.ExportDetectionConfigRequested -= ViewModel_ExportDetectionConfigRequested;
        }

        _subscribedViewModel = args.NewValue as MainViewModel;
        if (_subscribedViewModel is not null)
        {
            _subscribedViewModel.ImportDetectionConfigRequested += ViewModel_ImportDetectionConfigRequested;
            _subscribedViewModel.ExportDetectionConfigRequested += ViewModel_ExportDetectionConfigRequested;
        }
    }

    private async void ViewModel_ImportDetectionConfigRequested(object? sender, EventArgs e)
    {
        if (ViewModel is null || ViewModel.IsRunning)
        {
            return;
        }

        StorageFile? file;
        try
        {
            file = await PickFileAsync(".json");
        }
        catch (OperationCanceledException)
        {
            // The user dismissed the picker; cancellation stays silent.
            return;
        }
        catch (Exception ex)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法打开检测设置文件选择器", ex);
            return;
        }

        if (file is null)
        {
            return;
        }

        if (ViewModel.IsDetectionConfigDirty
            && !await ConfirmActionAsync(
                "导入检测设置？",
                "导入会替换当前尚未保存的检测设置；原文件不会被修改。导入后可检查结果并点击“应用”保存。",
                "导入并替换"))
        {
            return;
        }

        ViewModel.TryImportDetectionConfig(file.Path);
    }

    private async void ViewModel_ExportDetectionConfigRequested(object? sender, EventArgs e)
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
            // The user dismissed the picker; cancellation stays silent.
            return;
        }
        catch (Exception ex)
        {
            PickerFailureFeedback.ReportInSettings(ViewModel, "无法打开检测设置保存对话框", ex);
            return;
        }

        if (file is not null)
        {
            ViewModel.TryExportDetectionConfig(file.Path);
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
