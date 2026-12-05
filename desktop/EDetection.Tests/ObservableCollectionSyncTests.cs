using System.Collections.ObjectModel;
using System.Collections.Specialized;
using EDetection.Desktop.Collections;

namespace EDetection.Tests;

public sealed class ObservableCollectionSyncTests
{
    [Fact]
    public void Sync_RemovesFilteredItemsWithoutReplacingSurvivors()
    {
        var first = new Item("first");
        var second = new Item("second");
        var third = new Item("third");
        var target = new ObservableCollection<Item> { first, second, third };

        ObservableCollectionSync.Sync(target, new[] { first, third });

        Assert.Equal(new[] { first, third }, target);
        Assert.Same(first, target[0]);
        Assert.Same(third, target[1]);
    }

    [Fact]
    public void Sync_InsertsAtFrontWithoutResettingTheCollection()
    {
        var first = new Item("first");
        var second = new Item("second");
        var newest = new Item("newest");
        var target = new ObservableCollection<Item> { first, second };
        var actions = new List<NotifyCollectionChangedAction>();
        target.CollectionChanged += (_, args) => actions.Add(args.Action);

        ObservableCollectionSync.Sync(target, new[] { newest, first, second });

        Assert.Equal(new[] { newest, first, second }, target);
        Assert.Contains(NotifyCollectionChangedAction.Add, actions);
        Assert.DoesNotContain(NotifyCollectionChangedAction.Reset, actions);
    }

    [Fact]
    public void Sync_ReordersExistingItemsWithMove()
    {
        var first = new Item("first");
        var second = new Item("second");
        var target = new ObservableCollection<Item> { first, second };
        var actions = new List<NotifyCollectionChangedAction>();
        target.CollectionChanged += (_, args) => actions.Add(args.Action);

        ObservableCollectionSync.Sync(target, new[] { second, first });

        Assert.Equal(new[] { second, first }, target);
        Assert.Equal(new[] { NotifyCollectionChangedAction.Move }, actions);
    }

    [Fact]
    public void Sync_HandlesDuplicateValuesAsAMultiset()
    {
        var value = new Item("same");
        var target = new ObservableCollection<Item> { value, value };

        ObservableCollectionSync.Sync(target, new[] { value });

        Assert.Single(target);
        Assert.Same(value, target[0]);
    }

    private sealed record Item(string Name);
}
