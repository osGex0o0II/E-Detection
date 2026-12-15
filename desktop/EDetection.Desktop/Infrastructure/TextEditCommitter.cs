using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace EDetection.Desktop.Infrastructure;

/// <summary>
/// Flushes plain text editors whose bindings use the platform default
/// LostFocus trigger.  Window close, tray hide, page switches and command
/// boundaries run this before the view model is read, otherwise the last
/// typed directory, report-name template or push-channel field is silently lost.
/// </summary>
internal static class TextEditCommitter
{
    public static bool CommitPendingEdits(DependencyObject root)
    {
        var committed = false;
        foreach (var element in EnumerateDescendants(root))
        {
            if (element is not FrameworkElement { IsLoaded: true } control
                || !IsEffectivelyVisible(control))
            {
                continue;
            }

            switch (control)
            {
                case TextBox textBox when !HasNumberBoxAncestor(textBox):
                    if (textBox.GetBindingExpression(TextBox.TextProperty) is { } textBinding)
                    {
                        textBinding.UpdateSource();
                        committed = true;
                    }

                    break;
                case PasswordBox passwordBox:
                    if (passwordBox.GetBindingExpression(PasswordBox.PasswordProperty) is { } passwordBinding)
                    {
                        passwordBinding.UpdateSource();
                        committed = true;
                    }

                    break;
            }
        }

        return committed;
    }

    /// <summary>
    /// NumberBox owns an internal TextBox whose text must be parsed by the
    /// detector auto-save path, not written straight into the scalar binding.
    /// </summary>
    private static bool HasNumberBoxAncestor(DependencyObject element)
    {
        for (var current = VisualTreeHelper.GetParent(element);
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is NumberBox)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Collapsed category panels stay in the tree (cached), so their editors
    /// must not be committed: the user cannot see them, and an old value would
    /// overwrite newer data.  Visibility applies to the whole ancestor chain.
    /// </summary>
    private static bool IsEffectivelyVisible(DependencyObject element)
    {
        for (var current = element;
             current is not null;
             current = VisualTreeHelper.GetParent(current))
        {
            if (current is UIElement { Visibility: not Visibility.Visible })
            {
                return false;
            }
        }

        return true;
    }

    private static IEnumerable<DependencyObject> EnumerateDescendants(DependencyObject root)
    {
        var pending = new Queue<DependencyObject>();
        pending.Enqueue(root);
        while (pending.Count > 0)
        {
            var current = pending.Dequeue();
            var childCount = VisualTreeHelper.GetChildrenCount(current);
            for (var index = 0; index < childCount; index++)
            {
                var child = VisualTreeHelper.GetChild(current, index);
                pending.Enqueue(child);
                yield return child;
            }
        }
    }
}
