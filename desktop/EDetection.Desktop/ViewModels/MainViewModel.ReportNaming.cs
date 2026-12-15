using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EDetection.NativeCore.Services;
using Microsoft.UI.Xaml;

namespace EDetection.Desktop.ViewModels;

public partial class MainViewModel
{
    private string _lastValidReportFileNameTemplate = ReportFileNamePolicy.DefaultTemplate;
    private string _reportFileNameError = "";

    [ObservableProperty]
    public partial string ReportFileNameTemplate { get; set; } = ReportFileNamePolicy.DefaultTemplate;

    public string ReportFileNamePreview => ReportFileNamePolicy.TryResolveTemplate(
        ReportFileNameTemplate,
        DateTime.Now,
        TimeSpan.Zero,
        out var baseName,
        out _)
        ? $"示例文件名：{baseName}（自动添加 .xlsx 扩展名）"
        : "输入有效模板后将自动添加 .xlsx 扩展名";

    public string ReportFileNameErrorText => _reportFileNameError;

    public Visibility ReportFileNameErrorVisibility => string.IsNullOrWhiteSpace(_reportFileNameError)
        ? Visibility.Collapsed
        : Visibility.Visible;

    partial void OnReportFileNameTemplateChanged(string value)
    {
        if (ReportFileNamePolicy.TryValidateTemplate(value, out var error))
        {
            _lastValidReportFileNameTemplate = ReportFileNamePolicy.NormalizeOrDefault(value);
            _reportFileNameError = "";
            OnPropertyChanged(nameof(ReportFileNamePreview));
            OnPropertyChanged(nameof(ReportFileNameErrorText));
            OnPropertyChanged(nameof(ReportFileNameErrorVisibility));
            if (_settingsLoaded)
            {
                SavePreferenceSettings();
            }

            return;
        }

        _reportFileNameError = error ?? "报告文件名模板无效。";
        OnPropertyChanged(nameof(ReportFileNamePreview));
        OnPropertyChanged(nameof(ReportFileNameErrorText));
        OnPropertyChanged(nameof(ReportFileNameErrorVisibility));
    }

    private string EffectiveReportFileNameTemplate =>
        ReportFileNamePolicy.NormalizeOrDefault(ReportFileNameTemplate);

    private bool TryValidateReportFileNameTemplateForRun(out string? error)
    {
        if (!WriteReport)
        {
            error = null;
            return true;
        }

        if (ReportFileNamePolicy.TryValidateTemplate(ReportFileNameTemplate, out error))
        {
            return true;
        }

        _reportFileNameError = error ?? "报告文件名模板无效。";
        OnPropertyChanged(nameof(ReportFileNameErrorText));
        OnPropertyChanged(nameof(ReportFileNameErrorVisibility));
        error = _reportFileNameError;
        return false;
    }

    [RelayCommand]
    private void RestoreDefaultReportFileNameTemplate()
    {
        ReportFileNameTemplate = ReportFileNamePolicy.DefaultTemplate;
    }
}
