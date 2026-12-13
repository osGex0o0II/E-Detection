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

    public static readonly TimeSpan FadeInDuration = TimeSpan.FromMilliseconds(90);

    public static readonly DependencyProperty ShowSourceProperty = DependencyProperty.Register(
        nameof(ShowSource),
        typeof(bool),
        typeof(PoetryStatusView),
        new PropertyMetadata(true, OnShowSourceChanged));

    private DispatcherQueueTimer? _fadeTimer;
    private bool _isPresented;
    private int _presentationGeneration;

    public PoetryStatusView()
    {
        InitializeComponent();
        Loaded += (_, _) => SettlePresentation();
        Unloaded += (_, _) => CancelCrossFade();
    }

    private void SettlePresentation()
    {
        OpacityTransition = null;
        Opacity = 1;
        Visibility = _isPresented ? Visibility.Visible : Visibility.Collapsed;
    }

    public bool ShowSource
    {
        get => (bool)GetValue(ShowSourceProperty);
        set => SetValue(ShowSourceProperty, value);
    }

    /// <summary>
    /// Drives the shell's running/idle and width decisions.  The value is the
    /// requested presence, not the current Visibility: a hiding control stays
    /// Visible during its 90 ms fade-out and only then collapses.
    /// </summary>
    public bool IsPresented => _isPresented;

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
    /// Shows or hides the poem without an entrance jump.  Showing commits an
    /// invisible first frame, then fades in; hiding fades out for the same
    /// short duration before collapsing and resetting opacity for the next
    /// appearance.  Reduced motion applies the end state immediately.  A
    /// cross-fade in flight is cancelled first so the two motions cannot
    /// fight over Opacity.
    /// </summary>
    public void SetPresent(bool present, bool animationsEnabled)
    {
        CancelCrossFade();
        _isPresented = present;
        var generation = ++_presentationGeneration;

        // Before the control joins the visual tree there is no frame to
        // animate.  Settle the requested state and let Loaded normalize it so
        // a startup show cannot strand the control at Opacity 0.
        if (!IsLoaded)
        {
            OpacityTransition = null;
            Opacity = 1;
            Visibility = present ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (!animationsEnabled)
        {
            Visibility = present ? Visibility.Visible : Visibility.Collapsed;
            OpacityTransition = null;
            Opacity = 1;
            return;
        }

        if (present)
        {
            Visibility = Visibility.Visible;
            // Commit the transparent frame before attaching the transition;
            // otherwise the first rendered frame can flash at full opacity.
            OpacityTransition = null;
            Opacity = 0;
            OpacityTransition = new ScalarTransition { Duration = FadeInDuration };
            DispatcherQueue.TryEnqueue(() =>
            {
                if (generation == _presentationGeneration
                    && _isPresented
                    && IsLoaded
                    && Visibility == Visibility.Visible)
                {
                    Opacity = 1;
                }
            });
            return;
        }

        OpacityTransition = new ScalarTransition { Duration = FadeOutDuration };
        Opacity = 0;
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = FadeOutDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (!ReferenceEquals(_fadeTimer, timer))
            {
                return;
            }

            _fadeTimer = null;
            if (generation != _presentationGeneration
                || _isPresented
                || !IsLoaded
                || Visibility != Visibility.Visible)
            {
                return;
            }

            Visibility = Visibility.Collapsed;
            OpacityTransition = null;
            Opacity = 1;
        };
        _fadeTimer = timer;
        timer.Start();
    }

    /// <summary>
    /// Fades the poem out, applies the next queued line and fades it back in.
    /// Shell and Settings both call this method, so opacity and durations are
    /// shared rather than duplicated per page.  A collapsed, unloaded or no
    /// longer presented surface drops the callback instead of consuming a
    /// poem the user cannot see; every tick checks the presentation
    /// generation so a hide/restore cannot be overwritten by an old timer.
    /// </summary>
    public void CrossFade(Action applyContent, bool animationsEnabled)
    {
        CancelCrossFade();
        if (!_isPresented || !IsLoaded || Visibility != Visibility.Visible)
        {
            return;
        }

        if (!animationsEnabled)
        {
            applyContent();
            return;
        }

        var generation = _presentationGeneration;
        OpacityTransition = new ScalarTransition { Duration = FadeOutDuration };
        Opacity = 0;

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = FadeOutDuration;
        timer.IsRepeating = false;
        timer.Tick += (_, _) =>
        {
            if (!ReferenceEquals(_fadeTimer, timer))
            {
                return;
            }

            _fadeTimer = null;
            if (generation != _presentationGeneration
                || !_isPresented
                || !IsLoaded
                || Visibility != Visibility.Visible)
            {
                return;
            }

            applyContent();
            OpacityTransition = new ScalarTransition { Duration = FadeInDuration };
            Opacity = 1;
        };
        _fadeTimer = timer;
        timer.Start();
    }

    public void CancelCrossFade()
    {
        _presentationGeneration++;
        _fadeTimer?.Stop();
        _fadeTimer = null;
        OpacityTransition = null;
        Opacity = 1;
        // A cancelled fade must settle on the requested presence instead of
        // leaving a hidden poem visible at full opacity.
        Visibility = _isPresented ? Visibility.Visible : Visibility.Collapsed;
    }
}
