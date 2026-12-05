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
        where T : notnull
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
        where T : notnull
    {
        // A multiset avoids the quadratic RemoveAt(0) shift that a linear
        // IndexOf-per-item scan caused for a 2000-entry log list on every
        // appended line.
        var remaining = new Dictionary<T, int>(comparer);
        foreach (var item in source)
        {
            remaining[item] = remaining.TryGetValue(item, out var count) ? count + 1 : 1;
        }

        for (var i = target.Count - 1; i >= 0; i--)
        {
            var item = target[i];
            if (!remaining.TryGetValue(item, out var count))
            {
                target.RemoveAt(i);
                continue;
            }

            if (count == 1)
            {
                remaining.Remove(item);
            }
            else
            {
                remaining[item] = count - 1;
            }
        }
    }

    private static void AlignOrder<T>(
        ObservableCollection<T> target,
        IReadOnlyList<T> source,
        IEqualityComparer<T> comparer)
        where T : notnull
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
        where T : notnull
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
