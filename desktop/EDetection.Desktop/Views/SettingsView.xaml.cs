using EDetection.Desktop.Infrastructure;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using System.Numerics;
using Windows.Foundation.Metadata;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView : UserControl
{
    private const double SettingsContentMaxWidth = 900;
    private const double CompactContentBreakpoint = 720;
    private const double StackedActionBreakpoint = CompactContentBreakpoint;
    private const double StackedThresholdBreakpoint = 640;
    private static readonly TimeSpan PageEnterDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PageExitDuration = TimeSpan.FromMilliseconds(167);
    private const float PageTranslationDistance = 24;

    private bool _suppressCategoryScroll;
    private bool _isDetectionCategory = true;
    private string _lastCategorySectionName = "ThresholdsSection";
    private readonly IReadOnlyList<SettingsSearchEntry> _searchEntries;
    private readonly MotionSettings _motionSettings = new();
    private readonly TransitionCollection? _categoryTransitions;
    private bool _textScaleEventSubscribed;

    public SettingsView()
    {
        InitializeComponent();
        _categoryTransitions = SettingsCategoryHost.ContentTransitions;
        _searchEntries = BuildSearchEntries();
        _settingsSearchTimer = DispatcherQueue.CreateTimer();
        _settingsSearchTimer.Interval = TimeSpan.FromMilliseconds(SettingsSearchDebounceMilliseconds);
        _settingsSearchTimer.IsRepeating = false;
        _settingsSearchTimer.Tick += SettingsSearchTimer_Tick;
        _motionSettings.AnimationsEnabledChanged += MotionSettings_AnimationsEnabledChanged;
        SubscribeTextScaleChanges();
        _suppressCategoryScroll = true;
        SettingsNavigation.SelectedItem = SettingsNavigation.MenuItems[0];
        _suppressCategoryScroll = false;
        Loaded += SettingsView_Loaded;
    }

    public event EventHandler? BackRequested;

    public void FocusSearchOrNavigation()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            // The search field lives in the persistent pane header, so it is
            // the right first stop for a keyboard user in every layout.
            if (SettingsSearchBox.Focus(FocusState.Programmatic))
            {
                return;
            }

            SettingsNavigation.Focus(FocusState.Programmatic);
        });
    }

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    public void PrepareForDisplay(string? initialSectionName = null)
    {
        // Reopening settings used to snap back to the first category and scroll
        // top, which lost the user's place.  Keep the last category unless a
        // caller explicitly asks for a section.
        var targetSection = string.IsNullOrWhiteSpace(initialSectionName)
            ? _lastCategorySectionName
            : initialSectionName;
        _suppressCategoryScroll = true;
        SettingsNavigation.SelectedItem = SettingsNavigation.MenuItems[0];
        _suppressCategoryScroll = false;
        SelectCategoryBySection(GetCategorySectionName(targetSection));
        SettingsScroll.ChangeView(null, 0, null, disableAnimation: true);
        DispatcherQueue.TryEnqueue(() =>
        {
            SettingsScroll.UpdateLayout();
            SettingsScroll.ChangeView(null, 0, null, disableAnimation: true);
            NavigateToSectionByName(targetSection);
        });
    }

    public void PrepareEntranceAnimation(bool animationsEnabled)
    {
        if (!animationsEnabled)
        {
            ResetVisualState();
            return;
        }

        SettingsRoot.OpacityTransition = new ScalarTransition { Duration = PageEnterDuration };
        SettingsRoot.TranslationTransition = new Vector3Transition
        {
            Duration = PageEnterDuration,
            Components = Vector3TransitionComponents.X,
        };
        SettingsRoot.Opacity = 0;
        SettingsRoot.Translation = new Vector3(PageTranslationDistance, 0, 0);
    }

    public void PlayEntranceAnimation(bool animationsEnabled)
    {
        if (!animationsEnabled)
        {
            ResetVisualState();
            return;
        }

        SettingsRoot.Opacity = 1;
        SettingsRoot.Translation = Vector3.Zero;
    }

    public void PlayExitAnimation(bool animationsEnabled)
    {
        if (!animationsEnabled)
        {
            ResetVisualState();
            return;
        }

        // Both directions use the same side so opening and closing read as one
        // movement instead of a left/right ping-pong.
        SettingsRoot.OpacityTransition = new ScalarTransition { Duration = PageExitDuration };
        SettingsRoot.TranslationTransition = new Vector3Transition
        {
            Duration = PageExitDuration,
            Components = Vector3TransitionComponents.X,
        };
        SettingsRoot.Opacity = 0;
        SettingsRoot.Translation = new Vector3(PageTranslationDistance, 0, 0);
    }

    public void ResetVisualState()
    {
        SettingsRoot.OpacityTransition = null;
        SettingsRoot.TranslationTransition = null;
        SettingsRoot.Opacity = 1;
        SettingsRoot.Translation = Vector3.Zero;
    }

    /// <summary>
    /// Detaches the system animation-preference subscription and the debounce
    /// timer when the shell is torn down.
    /// </summary>
    public void DisposeMotionSettings()
    {
        _settingsSearchTimer.Stop();
        _settingsSearchTimer.Tick -= SettingsSearchTimer_Tick;
        _motionSettings.AnimationsEnabledChanged -= MotionSettings_AnimationsEnabledChanged;
        UnsubscribeTextScaleChanges();
        _motionSettings.Dispose();
    }

    private void SubscribeTextScaleChanges()
    {
        if (!ApiInformation.IsEventPresent(
                "Windows.UI.ViewManagement.UISettings",
                "TextScaleFactorChanged"))
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged += UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = true;
    }

    private void UnsubscribeTextScaleChanges()
    {
        if (!_textScaleEventSubscribed)
        {
            return;
        }

        _uiSettings.TextScaleFactorChanged -= UiSettings_TextScaleFactorChanged;
        _textScaleEventSubscribed = false;
    }

    private void UiSettings_TextScaleFactorChanged(
        Windows.UI.ViewManagement.UISettings sender,
        object args) =>
        DispatcherQueue.TryEnqueue(UpdateResponsiveLayout);

    private void MotionSettings_AnimationsEnabledChanged(object? sender, EventArgs e)
    {
        if (_motionSettings.AnimationsEnabled)
        {
            // Restore the platform transition so the next switch animates
            // again.  Assigning transitions never animates by itself.
            SettingsCategoryHost.ContentTransitions = _categoryTransitions;
            return;
        }

        // A pointer-over state set before the preference changed must not stay
        // frozen mid-animation when reduced motion turns on.  The theme
        // transition cannot be cancelled once it has started, but removing it
        // before the next content swap guarantees an immediate final state.
        AnimatedIcon.SetState(SettingsBackAnimatedIcon, "Normal");
        SettingsCategoryHost.ContentTransitions = null;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) =>
        BackRequested?.Invoke(this, EventArgs.Empty);

    private void SettingsBackButton_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        // The animated icon is decorative motion.  Keep its resting state when
        // the user prefers reduced motion, matching the category transition
        // and page entrance gates.
        if (_motionSettings.AnimationsEnabled)
        {
            AnimatedIcon.SetState(SettingsBackAnimatedIcon, "PointerOver");
        }
    }

    private void SettingsBackButton_PointerExited(object sender, PointerRoutedEventArgs e) =>
        AnimatedIcon.SetState(SettingsBackAnimatedIcon, "Normal");

    private void ApplyDetectionSettings_Click(object sender, RoutedEventArgs e)
    {
        // The click already moved focus off the editor, but doing it explicitly
        // makes the NumberBox text commit before the bound command re-evaluates
        // the dirty state.
        ApplyDetectionSettingsButton.Focus(FocusState.Programmatic);
    }

    private void DetectionNumberBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is Windows.System.VirtualKey.Shift
            or Windows.System.VirtualKey.Control
            or Windows.System.VirtualKey.Menu)
        {
            return;
        }

        // Typed digits live in the NumberBox text until focus leaves.  Mark the
        // edit pending so Apply stays enabled while the commit is in flight.
        if (ViewModel is { } viewModel)
        {
            viewModel.HasPendingDetectionEdit = true;
        }
    }

    private void DetectionNumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (ViewModel is not { } viewModel)
        {
            return;
        }

        viewModel.HasPendingDetectionEdit = true;
        // The two-way binding may update the dirty flag just after this event.
        // Re-check on the next turn so reverting to the saved value does not
        // leave Apply enabled.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!viewModel.IsDetectionConfigDirty)
            {
                viewModel.HasPendingDetectionEdit = false;
            }
        });
    }

    private void DetectionNumberBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (ViewModel is { } viewModel && !viewModel.IsDetectionConfigDirty)
        {
            viewModel.HasPendingDetectionEdit = false;
        }
    }

    private void SettingsRoot_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != Windows.System.VirtualKey.Escape || Visibility != Visibility.Visible)
        {
            return;
        }

        // Escape belongs to the topmost layer first.  A ComboBox dropdown or an
        // AutoSuggestBox suggestion list lives in its own popup, so closing the
        // whole page here would discard the user's place and break the Windows
        // convention that Escape dismisses the innermost surface.
        if (HasOpenPopup())
        {
            return;
        }

        // PreviewKeyDown tunnels through the page before controls such as
        // AutoSuggestBox, TextBox, and ComboBox consume Escape.  A keyboard
        // accelerator on the root only fired when focus was outside those
        // controls and also rendered a stray accelerator tooltip.
        e.Handled = true;
        BackRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool HasOpenPopup()
    {
        var xamlRoot = XamlRoot;
        if (xamlRoot is null)
        {
            return false;
        }

        foreach (var popup in Microsoft.UI.Xaml.Media.VisualTreeHelper.GetOpenPopupsForXamlRoot(xamlRoot))
        {
            // Tooltips are popups too, but Escape must not be captured just
            // because a tooltip happens to be visible.
            if (popup.Child is Microsoft.UI.Xaml.Controls.ToolTip)
            {
                continue;
            }

            if (popup.Child is FrameworkElement { Visibility: Visibility.Visible })
            {
                return true;
            }
        }

        return false;
    }
}
