using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView
{
    private bool _syncingLlmPresetComboBox;

    private async void LlmPresetComboBox_SelectionChanged(
        object sender,
        SelectionChangedEventArgs e)
    {
        if (_syncingLlmPresetComboBox || ViewModel is not { } viewModel)
        {
            return;
        }

        var requestedIndex = LlmPresetComboBox.SelectedIndex;
        if (requestedIndex < 0 || requestedIndex == viewModel.SelectedLlmPresetIndex)
        {
            return;
        }

        try
        {
            if (viewModel.ShouldConfirmLlmPresetReplacement(requestedIndex))
            {
                SetLlmPresetSelection(viewModel.SelectedLlmPresetIndex);
                if (!await ConfirmActionAsync(
                        "切换智能助手服务？",
                        "将替换当前服务地址和模型，已保存密钥不会删除。",
                        "切换服务"))
                {
                    return;
                }
            }

            viewModel.SelectLlmPreset(requestedIndex);
            SetLlmPresetSelection(viewModel.SelectedLlmPresetIndex);
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                   or System.Runtime.InteropServices.COMException)
        {
            SetLlmPresetSelection(viewModel.SelectedLlmPresetIndex);
            PickerFailureFeedback.ReportInSettings(viewModel, "无法显示服务切换确认对话框", ex);
        }
    }

    private async void RestoreLlmPresetDefaults_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel is not { CanRestoreLlmPresetDefaults: true } viewModel)
        {
            return;
        }

        try
        {
            if (!await ConfirmActionAsync(
                    "恢复此预设默认值？",
                    "只会恢复服务地址和模型，不会修改启用开关或删除已保存的密钥。",
                    "恢复默认值"))
            {
                return;
            }

            viewModel.RestoreLlmPresetDefaults();
        }
        catch (Exception ex) when (ex is InvalidOperationException
                                   or System.Runtime.InteropServices.COMException)
        {
            PickerFailureFeedback.ReportInSettings(viewModel, "无法显示恢复预设确认对话框", ex);
        }
    }

    private void SetLlmPresetSelection(int index)
    {
        _syncingLlmPresetComboBox = true;
        try
        {
            LlmPresetComboBox.SelectedIndex = index;
        }
        finally
        {
            _syncingLlmPresetComboBox = false;
        }
    }
}
