using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Services;
using Microsoft.UI.Xaml;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeMode))]
    public partial int SelectedThemeIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackdropMode))]
    [NotifyPropertyChangedFor(nameof(IsMicaBackdropSelected))]
    [NotifyPropertyChangedFor(nameof(IsMicaAltBackdropSelected))]
    [NotifyPropertyChangedFor(nameof(IsAcrylicBackdropSelected))]
    public partial string SelectedBackdropMaterial { get; set; } = BackdropSupportPolicy.Mica;

    public bool IsMicaBackdropSelected
    {
        get => SelectedBackdropMaterial == BackdropSupportPolicy.Mica;
        set
        {
            if (value)
            {
                SelectedBackdropMaterial = BackdropSupportPolicy.Mica;
            }
        }
    }

    public bool IsMicaAltBackdropSelected
    {
        get => SelectedBackdropMaterial == BackdropSupportPolicy.MicaAlt;
        set
        {
            if (value)
            {
                SelectedBackdropMaterial = BackdropSupportPolicy.MicaAlt;
            }
        }
    }

    public bool IsAcrylicBackdropSelected
    {
        get => SelectedBackdropMaterial == BackdropSupportPolicy.Acrylic;
        set
        {
            if (value)
            {
                SelectedBackdropMaterial = BackdropSupportPolicy.Acrylic;
            }
        }
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SettingsPoetryVisibility))]
    public partial bool EnablePoetryStatus { get; set; }

    public Visibility SettingsPoetryVisibility => EnablePoetryStatus
        ? Visibility.Visible
        : Visibility.Collapsed;

    partial void OnSelectedThemeIndexChanged(int value) => SaveAppearanceSettings();

    partial void OnSelectedBackdropMaterialChanged(string value)
    {
        var normalized = BackdropSupportPolicy.NormalizeMaterial(value);
        if (!string.Equals(normalized, value, StringComparison.Ordinal))
        {
            SelectedBackdropMaterial = normalized;
            return;
        }

        OnPropertyChanged(nameof(BackdropMode));
        SaveAppearanceSettings();
    }
}
