using System.Numerics;
using EDetection.Desktop.Infrastructure;
using EDetection.Desktop.Services;
using EDetection.Desktop.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.Foundation.Metadata;

namespace EDetection.Desktop.Views;

public sealed partial class SettingsView : UserControl
{
    private const double SettingsContentMaxWidth = 900;
    private const double NotificationCompactBreakpoint = 600;
    private const double AboutCompactBreakpoint = 560;
    private const double StackedThresholdBreakpoint = 640;
    private static readonly TimeSpan PageEnterDuration = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan PageExitDuration = TimeSpan.FromMilliseconds(167);
    private const double PageBodyEnterTranslationDistance = 10;
    private const double PageBodyExitTranslationDistance = 6;

    private bool _suppressCategoryScroll;
    private string _lastCategorySectionName = "WindowSection";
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
        InitializeSettingsFeedback();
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
        DismissSettingsFeedback();
        if ((_profileInput != ViewModel?.InputDirectory || !_profileDirty) && ProfileEditor.IsLoaded)
            _ = LoadProfilesAsync();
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
            // The first responsive pass can run while the cached page is still
            // measured at zero; re-evaluate once the scroll viewport exists so
            // the 720-DIP header poem row and About single-column layout are
            // applied at 200% text.
            UpdateResponsiveLayout();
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

        // The shared title/poem header must never move between the workbench
        // and Settings.  Only the body (navigation + scroll content) enters
        // from below; the root cross-fades so the header and body both settle
        // in 250 ms without a blank frame.
        SettingsRoot.OpacityTransition = null;
        SettingsPageBody.TranslationTransition = null;
        SettingsRoot.Opacity = 0;
        SettingsPageBody.Translation = new Vector3(0, (float)PageBodyEnterTranslationDistance, 0);
        SettingsRoot.OpacityTransition = new ScalarTransition { Duration = PageEnterDuration };
        SettingsPageBody.TranslationTransition = new Vector3Transition { Duration = PageEnterDuration };
    }

    public void PlayEntranceAnimation(bool animationsEnabled)
    {
        if (!animationsEnabled)
        {
            ResetVisualState();
            return;
        }

        SettingsRoot.Opacity = 1;
        SettingsPageBody.Translation = Vector3.Zero;
    }

    public void PlayExitAnimation(bool animationsEnabled)
    {
        if (!animationsEnabled)
        {
            ResetVisualState();
            return;
        }

        SettingsRoot.OpacityTransition = new ScalarTransition { Duration = PageExitDuration };
        SettingsPageBody.TranslationTransition = new Vector3Transition { Duration = PageExitDuration };
        SettingsRoot.Opacity = 0;
        SettingsPageBody.Translation = new Vector3(0, -(float)PageBodyExitTranslationDistance, 0);
    }

    public void ResetVisualState()
    {
        SettingsRoot.OpacityTransition = null;
        SettingsRoot.Opacity = 1;
        SettingsPageBody.TranslationTransition = null;
        SettingsPageBody.Translation = Vector3.Zero;
    }

    /// <summary>
    /// Detaches the system animation-preference subscription and the debounce
    /// timer when the shell is torn down.
    /// </summary>
    public void DisposeMotionSettings()
    {
        DisposeSettingsFeedback();
        _settingsSearchTimer.Stop();
        _settingsSearchTimer.Tick -= SettingsSearchTimer_Tick;
        SettingsHeaderPoetryPanel.CancelCrossFade();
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

        // The theme transition cannot be cancelled once it has started, but
        // removing it before the next content swap guarantees an immediate
        // final state.
        SettingsCategoryHost.ContentTransitions = null;
    }

    private void DetectionNumberBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is Windows.System.VirtualKey.Shift
            or Windows.System.VirtualKey.Control
            or Windows.System.VirtualKey.Menu)
        {
            return;
        }

        // Enter commits the NumberBox text.  The auto-save flush runs on the
        // next dispatcher turn so the two-way binding has received the value.
        if (e.Key == Windows.System.VirtualKey.Enter)
        {
            CommitPendingDetectionEdits();
            DispatcherQueue.TryEnqueue(() => ViewModel?.FlushDetectionConfig());
        }
    }

    private void DetectionNumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) =>
        ViewModel?.NotifyDetectionSettingEdited();

    private void DetectionNumberBox_LostFocus(object sender, RoutedEventArgs e)
    {
        // NumberBox only updates Value after the inner TextBox loses focus.
        // Commit the visible text ourselves first so the flush below cannot
        // observe the previous value, then flush after the binding update.
        CommitPendingDetectionEdits();
        DispatcherQueue.TryEnqueue(() => ViewModel?.FlushDetectionConfig());
    }

    /// <summary>
    /// Commits TextBox/PasswordBox text that is still waiting for focus loss
    /// (input/output paths, poetry source, report file name template and
    /// push-channel fields).  Called at page switches, import/export, close and
    /// tray boundaries.
    /// </summary>
    public bool CommitPendingTextEdits() =>
        TextEditCommitter.CommitPendingEdits(SettingsRoot);

    /// <summary>
    /// Commits the visible text of every detector NumberBox, including text the
    /// user typed but did not submit with Enter or focus loss.  This is called
    /// at page/category/window/tray boundaries before the auto-save flush; a
    /// value that NumberBox itself would reject is left to the platform's
    /// normal invalid-input handling.
    /// </summary>
    public bool CommitPendingDetectionEdits()
    {
        var committed = false;
        foreach (var numberBox in FindDescendants<NumberBox>(SettingsContentStack))
        {
            var editor = FindDescendants<TextBox>(numberBox).FirstOrDefault();
            var text = editor?.Text;
            if (string.IsNullOrWhiteSpace(text)
                || !TryParseDetectionNumberBoxText(numberBox, text, out var value))
            {
                continue;
            }

            if (!double.IsNaN(numberBox.Value)
                && Math.Abs(numberBox.Value - value) < 0.0000001)
            {
                continue;
            }

            numberBox.Value = value;
            committed = true;
        }

        return committed;
    }

    /// <summary>
    /// Uses the NumberBox formatter's own parser when available so localized
    /// digits, grouping and decimal separators match the control exactly; the
    /// shared policy remains the tested fallback for hosts without one.
    /// </summary>
    private static bool TryParseDetectionNumberBoxText(
        NumberBox numberBox,
        string text,
        out double value)
    {
        if (numberBox.NumberFormatter is Windows.Globalization.NumberFormatting.INumberParser parser
            && parser.ParseDouble(text) is double parsed
            && double.IsFinite(parsed)
            && parsed >= numberBox.Minimum
            && parsed <= numberBox.Maximum)
        {
            value = parsed;
            return true;
        }

        return DetectionNumberBoxTextPolicy.TryParse(
            text,
            numberBox.Minimum,
            numberBox.Maximum,
            out value);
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
