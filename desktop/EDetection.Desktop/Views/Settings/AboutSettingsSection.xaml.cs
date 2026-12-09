using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Views.Settings;

public sealed partial class AboutSettingsSection : UserControl
{
    public AboutSettingsSection()
    {
        InitializeComponent();
    }

    /// <summary>
    /// Called when the About category is shown.  The category panel is cached,
    /// so this can run repeatedly but the view model only performs the system
    /// queries once.
    /// </summary>
    public void EnsureLoaded()
    {
        if (DataContext is MainViewModel viewModel)
        {
            _ = viewModel.About.EnsureLoadedAsync();
        }
    }
}
