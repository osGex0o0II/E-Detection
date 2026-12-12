using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Models;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.ViewModels;

public sealed partial class DesktopHealthViewModel(
    DesktopHealthService health,
    StartupService startup,
    SettingsService settings) : ObservableObject
{
    [ObservableProperty]
    public partial string SummaryText { get; set; } = "应用状态待检查";

    [ObservableProperty]
    public partial int AttentionCount { get; set; }

    [ObservableProperty]
    public partial string NotificationText { get; set; } = "系统通知待检查";

    [ObservableProperty]
    public partial string StartupText { get; set; } = "启动集成待检查";

    [ObservableProperty]
    public partial string SettingsText { get; set; } = "设置状态待检查";

    [ObservableProperty]
    public partial string PackageText { get; set; } = "应用文件待检查";

    [ObservableProperty]
    public partial string BackendText { get; set; } = "检测功能待检查";

    [ObservableProperty]
    public partial string InstallText { get; set; } = "安装状态待检查";

    public InfoBarSeverity Severity => AttentionCount > 0
        ? InfoBarSeverity.Warning
        : InfoBarSeverity.Success;

    partial void OnAttentionCountChanged(int value) =>
        OnPropertyChanged(nameof(Severity));

    public void Refresh()
    {
        var snapshot = health.Build(
            startup.GetStatus(), settings);
        Apply(snapshot);
    }

    private void Apply(DesktopHealthSnapshot snapshot)
    {
        SummaryText = snapshot.SummaryText;
        AttentionCount = snapshot.AttentionCount;
        NotificationText = snapshot.NotificationText;
        StartupText = snapshot.StartupText;
        SettingsText = snapshot.SettingsText;
        PackageText = snapshot.PackageText;
        BackendText = snapshot.BackendText;
        InstallText = snapshot.InstallText;
    }
}
