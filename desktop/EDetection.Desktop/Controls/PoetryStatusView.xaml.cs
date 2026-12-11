using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;

namespace EDetection.Desktop.Controls;

/// <summary>
/// Shared decorative poem surface.  Both the workbench status band and the
/// Settings header use this control so the type, source line and fade timing
/// stay identical.  The text is decorative, never a live region.
/// </summary>
public sealed partial class PoetryStatusView : UserControl
{
    public static readonly TimeSpan FadeOutDuration = TimeSpan.FromMilliseconds(90);

    public static readonly TimeSpan FadeInDuration = TimeSpan.FromMilliseconds(110);

    public static readonly DependencyProperty ShowSourceProperty = DependencyProperty.Register(
        nameof(ShowSource),
        typeof(bool),
        typeof(PoetryStatusView),
        new PropertyMetadata(true, OnShowSourceChanged));

    private DispatcherQueueTimer? _fadeTimer;

    public PoetryStatusView()
    {
        InitializeComponent();
        Unloaded += (_, _) => CancelCrossFade();
    }

    public bool ShowSource
    {
        get => (bool)GetValue(ShowSourceProperty);
        set => SetValue(ShowSourceProperty, value);
    }

    private static void OnShowSourceChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((PoetryStatusView)sender).UpdateSourceVisibility();

    private void UpdateSourceVisibility()
    {
        if (PoetrySourceText is null)
        {
            return;
        }

        PoetrySourceText.Visibility = ShowSource
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    /// <summary>
    /// Uses the same short native entrance as the rest of the status band.
    /// Callers pass the system reduced-motion decision so no hand-rolled
    /// animation survives that preference.
    /// </summary>
    public void ApplyEntranceTransition(bool enabled, double verticalOffset)
    {
        Transitions ??= new TransitionCollection();
        Transitions.Clear();
        if (!enabled)
        {
            return;
        }

        Transitions.Add(new EntranceThemeTransition
        {
            FromVerticalOffset = verticalOffset,
            IsStaggeringEnabled = false,
        });
    }

    /// <summary>
    /// Fades the poem out, applies the next queued line and fades it back in.
    /// Shell and Settings both call this method, so opacity and durations are
    /// shared rather than duplicated per page.
    /// </summary>
    public void CrossFade(Action applyContent, bool animationsEnabled)
    {
        if (!animationsEnabled)
        {
            CancelCrossFade();
            applyContent();
            return;
        }

        CancelCrossFade();
        OpacityTransition = new ScalarTransition { Duration = FadeOutDuration };
        Opacity = 0;

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = FadeOutDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            _fadeTimer = null;
            applyContent();
            OpacityTransition = new ScalarTransition { Duration = FadeInDuration };
            Opacity = 1;
        };
        _fadeTimer = timer;
        timer.Start();
    }

    public void CancelCrossFade()
    {
        _fadeTimer?.Stop();
        _fadeTimer = null;
        OpacityTransition = null;
        Opacity = 1;
    }
}
