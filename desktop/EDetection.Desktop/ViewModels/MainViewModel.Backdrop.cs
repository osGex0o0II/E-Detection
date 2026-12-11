using CommunityToolkit.Mvvm.ComponentModel;
using EDetection.Desktop.Services;

namespace EDetection.Desktop.ViewModels;

public sealed partial class MainViewModel
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ThemeMode))]
    public partial int SelectedThemeIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(BackdropMode))]
    [NotifyPropertyChangedFor(nameof(SelectedBackdropMaterialIndex))]
    public partial string SelectedBackdropMaterial { get; set; } = BackdropSupportPolicy.Mica;

    /// <summary>
    /// ComboBox row for the material.  <see cref="SelectedBackdropMaterial"/>
    /// remains the persisted value and the legacy index is still dual-written;
    /// this property only translates between the three fixed rows and the
    /// official English material names.
    /// </summary>
    public int SelectedBackdropMaterialIndex
    {
        get => BackdropSupportPolicy.ToSelectionIndex(SelectedBackdropMaterial);
        set
        {
            if (BackdropSupportPolicy.TryFromSelectionIndex(value, out var material))
            {
                SelectedBackdropMaterial = material;
                return;
            }

            // Ignore an out-of-range transient row instead of persisting an
            // undefined material, but resync the selector to the current value.
            OnPropertyChanged();
        }
    }

    [ObservableProperty]
    public partial bool EnablePoetryStatus { get; set; }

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
