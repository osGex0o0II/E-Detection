using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Controls;

/// <summary>
/// Shared small-size application mark.  The title bar and About page set only
/// <see cref="Size"/> and <see cref="ShowDot"/>; the waveform path and dot
/// coordinates stay in one XAML file so the two surfaces cannot drift.
/// <para>
/// The XAML is a 28-unit optical master, not a scaled copy of the canonical
/// 256-unit icon.  The icon/SVG assets remain canonical for packaging; this
/// control only keeps the in-app mark sharp at 28/48 DIP and 200% scaling.
/// </para>
/// <para>
/// The mark is decorative.  Callers that need a name should provide one on
/// their surrounding text; this control stays in the raw automation view.
/// </para>
/// </summary>
public sealed partial class BrandMark : UserControl
{
    public static readonly DependencyProperty SizeProperty = DependencyProperty.Register(
        nameof(Size),
        typeof(double),
        typeof(BrandMark),
        new PropertyMetadata(28.0, OnSizeChanged));

    public static readonly DependencyProperty ShowDotProperty = DependencyProperty.Register(
        nameof(ShowDot),
        typeof(bool),
        typeof(BrandMark),
        new PropertyMetadata(true, OnShowDotChanged));

    public BrandMark()
    {
        InitializeComponent();
        ApplySize((double)GetValue(SizeProperty));
        ApplyShowDot((bool)GetValue(ShowDotProperty));
    }

    /// <summary>Rendered width and height in DIPs.</summary>
    public double Size
    {
        get => (double)GetValue(SizeProperty);
        set => SetValue(SizeProperty, value);
    }

    /// <summary>Whether the alert dot is drawn next to the waveform.</summary>
    public bool ShowDot
    {
        get => (bool)GetValue(ShowDotProperty);
        set => SetValue(ShowDotProperty, value);
    }

    private static void OnSizeChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((BrandMark)sender).ApplySize((double)args.NewValue);

    private static void OnShowDotChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((BrandMark)sender).ApplyShowDot((bool)args.NewValue);

    private void ApplySize(double size)
    {
        if (BrandMarkViewbox is null)
        {
            return;
        }

        var clamped = double.IsFinite(size) && size > 0 ? size : 28.0;
        // Set the control and the viewbox together.  Leaving the UserControl
        // on its default stretch size let the title-bar row measure a
        // fractional width and resample the 28-unit artwork at 200%.
        Width = clamped;
        Height = clamped;
        BrandMarkViewbox.Width = clamped;
        BrandMarkViewbox.Height = clamped;
    }

    private void ApplyShowDot(bool showDot)
    {
        if (BrandMarkDot is not null)
        {
            BrandMarkDot.Visibility = showDot ? Visibility.Visible : Visibility.Collapsed;
        }
    }
}
