using EDetection.Desktop.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Controls;

/// <summary>
/// Growable status line for a network operation.  The ProgressRing is a raw,
/// non-live visual; only the status text is announced.
/// </summary>
public sealed partial class InlineStatusRow : UserControl
{
    public static readonly DependencyProperty IsBusyProperty = DependencyProperty.Register(
        nameof(IsBusy),
        typeof(bool),
        typeof(InlineStatusRow),
        new PropertyMetadata(false, OnVisualStateChanged));

    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text),
        typeof(string),
        typeof(InlineStatusRow),
        new PropertyMetadata("", OnVisualStateChanged));

    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status),
        typeof(InlineOperationState),
        typeof(InlineStatusRow),
        new PropertyMetadata(InlineOperationState.Idle, OnVisualStateChanged));

    /// <summary>
    /// Opt-in for status rows that should occupy no layout space until an
    /// operation starts or reports a result.  The default keeps every other
    /// status row visible so existing forms do not jump.
    /// </summary>
    public static readonly DependencyProperty CollapseWhenIdleProperty = DependencyProperty.Register(
        nameof(CollapseWhenIdle),
        typeof(bool),
        typeof(InlineStatusRow),
        new PropertyMetadata(false, OnVisualStateChanged));

    public InlineStatusRow()
    {
        InitializeComponent();
        UpdateVisuals();
    }

    public bool IsBusy
    {
        get => (bool)GetValue(IsBusyProperty);
        set => SetValue(IsBusyProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public InlineOperationState Status
    {
        get => (InlineOperationState)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    public bool CollapseWhenIdle
    {
        get => (bool)GetValue(CollapseWhenIdleProperty);
        set => SetValue(CollapseWhenIdleProperty, value);
    }

    private static void OnVisualStateChanged(DependencyObject sender, DependencyPropertyChangedEventArgs args) =>
        ((InlineStatusRow)sender).UpdateVisuals();

    private void UpdateVisuals()
    {
        if (BusyRing is null)
        {
            return;
        }

        BusyRing.IsActive = IsBusy;
        BusyRing.Visibility = IsBusy ? Visibility.Visible : Visibility.Collapsed;

        var showIcon = !IsBusy && Status is InlineOperationState.Success or InlineOperationState.Failure;
        StatusIcon.Visibility = showIcon ? Visibility.Visible : Visibility.Collapsed;
        StatusIcon.Glyph = Status switch
        {
            InlineOperationState.Success => "\uE73E",
            InlineOperationState.Failure => "\uE783",
            _ => "",
        };

        StatusText.Text = Text;

        if (CollapseWhenIdle)
        {
            // Busy and terminal states keep the row in the layout; only a
            // fresh idle row disappears, so a completed result never blinks
            // out from under the user.
            Visibility = !IsBusy && Status == InlineOperationState.Idle
                ? Visibility.Collapsed
                : Visibility.Visible;
        }
    }
}
