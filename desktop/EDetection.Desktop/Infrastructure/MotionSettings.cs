using System.Runtime.Versioning;
using Windows.Foundation.Metadata;
using Windows.UI.ViewManagement;

namespace EDetection.Desktop.Infrastructure;

/// <summary>
/// Centralised reduced-motion preference.  AnimationsEnabledChanged only
/// exists on Windows 10 2004 (build 19041) and later, while the desktop app
/// supports Windows 10 1809 (17763), so the event must be probed before it is
/// ever subscribed.  Disposing removes the handler again.
/// </summary>
public sealed class MotionSettings : IDisposable
{
    private const string UISettingsTypeName = "Windows.UI.ViewManagement.UISettings";
    private const string AnimationsEnabledChangedEventName = "AnimationsEnabledChanged";

    private readonly UISettings _uiSettings = new();
    private bool _eventSubscribed;
    private bool _disposed;

    public MotionSettings()
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            return;
        }

        if (!ApiInformation.IsEventPresent(UISettingsTypeName, AnimationsEnabledChangedEventName))
        {
            return;
        }

        SubscribeToAnimationsEnabledChanged();
    }

    public event EventHandler? AnimationsEnabledChanged;

    public bool AnimationsEnabled => _uiSettings.AnimationsEnabled;

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (_eventSubscribed && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            UnsubscribeFromAnimationsEnabledChanged();
            _eventSubscribed = false;
        }
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private void SubscribeToAnimationsEnabledChanged()
    {
        _uiSettings.AnimationsEnabledChanged += UiSettings_AnimationsEnabledChanged;
        _eventSubscribed = true;
    }

    [SupportedOSPlatform("windows10.0.19041.0")]
    private void UnsubscribeFromAnimationsEnabledChanged() =>
        _uiSettings.AnimationsEnabledChanged -= UiSettings_AnimationsEnabledChanged;

    [SupportedOSPlatform("windows10.0.19041.0")]
    private void UiSettings_AnimationsEnabledChanged(
        UISettings sender,
        UISettingsAnimationsEnabledChangedEventArgs args) =>
        AnimationsEnabledChanged?.Invoke(this, EventArgs.Empty);
}
