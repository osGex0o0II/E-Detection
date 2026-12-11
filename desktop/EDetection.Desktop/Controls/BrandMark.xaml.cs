using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Controls;

/// <summary>
/// Shared 256-based application mark.  The title bar and About page set only
/// <see cref="Size"/> and <see cref="ShowDot"/>; the waveform path and dot
/// coordinates stay in one XAML file so the two surfaces cannot drift.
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
