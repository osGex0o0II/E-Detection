using EDetection.Desktop.Infrastructure;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using System.Numerics;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView : UserControl
{
    private const double SettingsContentMaxWidth = 900;
    private const double CompactContentBreakpoint = 720;
    private const double StackedActionBreakpoint = CompactContentBreakpoint;
    private const double StackedFooterBreakpoint = 820;
    private const double StackedThresholdBreakpoint = 640;
    private static readonly TimeSpan PageEnterDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PageExitDuration = TimeSpan.FromMilliseconds(167);
    private static readonly TimeSpan CategoryFadeDuration = TimeSpan.FromMilliseconds(167);
    private static readonly TimeSpan SearchHostFadeDuration = TimeSpan.FromMilliseconds(167);
    private const float PageTranslationDistance = 24;

    private bool _suppressCategoryScroll;
    private string _lastCategorySectionName = "DefaultsSection";
    private readonly IReadOnlyList<SettingsSearchEntry> _searchEntries;
    private readonly MotionSettings _motionSettings = new();
    private int _categoryFadeGeneration;
    private int _searchHostFadeGeneration;

    public SettingsView()
    {
        InitializeComponent();
        _searchEntries = BuildSearchEntries();
        _settingsSearchTimer = DispatcherQueue.CreateTimer();
        _settingsSearchTimer.Interval = TimeSpan.FromMilliseconds(SettingsSearchDebounceMilliseconds);
        _settingsSearchTimer.IsRepeating = false;
        _settingsSearchTimer.Tick += SettingsSearchTimer_Tick;
        _motionSettings.AnimationsEnabledChanged += MotionSettings_AnimationsEnabledChanged;
        _suppressCategoryScroll = true;
        SettingsNavigation.SelectedItem = SettingsNavigation.MenuItems[0];
        _suppressCategoryScroll = false;
        Loaded += SettingsView_Loaded;
    }

    public event EventHandler? BackRequested;

    public event EventHandler? AboutRequested;

    public void FocusSearchOrNavigation()
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            // The search panel is either in the pane header or hosted above the
            // content in compact mode; it stays visible in both, so it is the
            // right first stop for a keyboard user.
            if (SettingsSearchBox.Focus(FocusState.Programmatic))
            {
                return;
            }

            SettingsNavigation.Focus(FocusState.Programmatic);
        });
    }

    private void AboutButton_Click(object sender, RoutedEventArgs e) =>
        AboutRequested?.Invoke(this, EventArgs.Empty);

    private MainViewModel? ViewModel => DataContext as MainViewModel;

    public void NavigateToThresholdSettings()
    {
        NavigateToSectionByName("ThresholdsSection");
    }

    public void NavigateToDetectionRules()
    {
        NavigateToSectionByName("DetectionRulesSection");
    }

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
        _motionSettings.Dispose();
    }

    private void MotionSettings_AnimationsEnabledChanged(object? sender, EventArgs e)
    {
        if (_motionSettings.AnimationsEnabled)
        {
            return;
        }

        // A preference change can arrive in the middle of a fade.  Cancel the
        // queued completion and show the final state immediately.
        _categoryFadeGeneration++;
        _searchHostFadeGeneration++;
        foreach (var section in GetSettingSections())
        {
            section.OpacityTransition = null;
            section.Opacity = 1;
        }

        SettingsSearchPanel.OpacityTransition = null;
        SettingsSearchPanel.Opacity = 1;
    }

    /// <summary>
    /// Fades the sections of a newly selected category in place.  The sections
    /// stay the same instances, so search targeting, scroll offsets, UIA
    /// automation ids and expander state all keep working; only the compositor
    /// opacity is animated.
    /// </summary>
    private void BeginCategoryFadeIn(FrameworkElement section)
    {
        section.OpacityTransition = new ScalarTransition { Duration = CategoryFadeDuration };
        section.Opacity = 0;
    }

    private void PlayCategoryFadeIn(IReadOnlyList<FrameworkElement> sections)
    {
        var generation = ++_categoryFadeGeneration;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation != _categoryFadeGeneration)
            {
                return;
            }

            foreach (var section in sections)
            {
                section.Opacity = 1;
            }
        });
    }

    /// <summary>
    /// The compact layout moves the live search panel above the content.  A
    /// brief compositor fade keeps the same panel and the same focused search
    /// box; no element is rebuilt, so typed text and keyboard state survive.
    /// </summary>
    private void PlaySearchHostFadeIn()
    {
        if (!_motionSettings.AnimationsEnabled)
        {
            ResetSearchHostFade();
            return;
        }

        var generation = ++_searchHostFadeGeneration;
        SettingsSearchPanel.OpacityTransition = new ScalarTransition { Duration = SearchHostFadeDuration };
        SettingsSearchPanel.Opacity = 0;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (generation != _searchHostFadeGeneration)
            {
                return;
            }

            SettingsSearchPanel.Opacity = 1;
        });
    }

    private void ResetSearchHostFade()
    {
        _searchHostFadeGeneration++;
        SettingsSearchPanel.OpacityTransition = null;
        SettingsSearchPanel.Opacity = 1;
    }

    private void BackButton_Click(object sender, RoutedEventArgs e) =>
        BackRequested?.Invoke(this, EventArgs.Empty);

    private void SettingsBackButton_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        AnimatedIcon.SetState(SettingsBackAnimatedIcon, "PointerOver");

    private void SettingsBackButton_PointerExited(object sender, PointerRoutedEventArgs e) =>
        AnimatedIcon.SetState(SettingsBackAnimatedIcon, "Normal");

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

    private void OpenThresholdSettings_Click(object sender, RoutedEventArgs e) =>
        NavigateToThresholdSettings();

    private void OpenDetectionRules_Click(object sender, RoutedEventArgs e) =>
        NavigateToDetectionRules();
}
