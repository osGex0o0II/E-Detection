using System.Collections.ObjectModel;

namespace EDetection.Desktop.Collections;

/// <summary>
/// Updates an observable collection in place instead of clearing and
/// re-adding every item.  Clearing a ListView source resets its item
/// containers, which replays entrance/add transitions for the whole list and
/// throws away virtualization state on every keystroke or log line.
/// </summary>
public static class ObservableCollectionSync
{
    public static void Sync<T>(
        ObservableCollection<T> target,
        IReadOnlyList<T> source,
        IEqualityComparer<T>? comparer = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(source);

        if (ReferenceEquals(target, source))
        {
            return;
        }

        comparer ??= EqualityComparer<T>.Default;

        RemoveItemsMissingFromSource(target, source, comparer);
        AlignOrder(target, source, comparer);
    }

    private static void RemoveItemsMissingFromSource<T>(
        ObservableCollection<T> target,
        IReadOnlyList<T> source,
        IEqualityComparer<T> comparer)
    {
        // The remaining list is a multiset so duplicate values are handled the
        // same way as the source filter would handle them.
        var remaining = new List<T>(source);
        for (var i = target.Count - 1; i >= 0; i--)
        {
            var index = IndexOf(remaining, target[i], 0, comparer);
            if (index >= 0)
            {
                remaining.RemoveAt(index);
                continue;
            }

            target.RemoveAt(i);
        }
    }

    private static void AlignOrder<T>(
        ObservableCollection<T> target,
        IReadOnlyList<T> source,
        IEqualityComparer<T> comparer)
    {
        for (var i = 0; i < source.Count; i++)
        {
            if (i < target.Count && comparer.Equals(target[i], source[i]))
            {
                continue;
            }

            var existingIndex = IndexOf(target, source[i], i + 1, comparer);
            if (existingIndex >= 0)
            {
                target.Move(existingIndex, i);
            }
            else
            {
                target.Insert(i, source[i]);
            }
        }

        while (target.Count > source.Count)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    private static int IndexOf<T>(
        IReadOnlyList<T> items,
        T value,
        int startIndex,
        IEqualityComparer<T> comparer)
    {
        for (var i = startIndex; i < items.Count; i++)
        {
            if (comparer.Equals(items[i], value))
            {
                return i;
            }
        }

        return -1;
    }
}
