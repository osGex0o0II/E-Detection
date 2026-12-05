using EDetection.Desktop.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace EDetection.Desktop.Controls;

/// <summary>
/// Fixed-height status line for a network operation.  The ProgressRing is a
/// raw, non-live visual; only the status text is announced.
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
    }
}
