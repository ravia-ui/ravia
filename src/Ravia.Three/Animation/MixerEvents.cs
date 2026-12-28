namespace Ravia.Three;

/// <summary>What <see cref="AnimationMixer.Finished"/> and <see cref="AnimationMixer.Looped"/> report.</summary>
/// <param name="Action">The action.</param>
/// <param name="Direction">1 forwards, -1 backwards.</param>
/// <param name="LoopDelta">Rounds since the last update, negative backwards; 0 when the action finished.</param>
public readonly record struct AnimationEvent(AnimationAction Action, int Direction, double LoopDelta);

internal interface IActiveListItem
{
    int CacheIndex { get; set; }
}

/// <summary>
/// A list whose first <see cref="Active"/> items are in use. Items move by swapping, exactly as in r186's
/// <c>AnimationMixer</c>: the order decides how rotations blend.
/// </summary>
internal sealed class ActiveList<T>
    where T : class, IActiveListItem
{
    private readonly List<T> _items = [];

    internal int Active { get; private set; }

    internal int Count => _items.Count;

    internal T this[int index] => _items[index];

    internal bool IsActive(T item) => item.CacheIndex >= 0 && item.CacheIndex < Active;

    internal void Add(T item)
    {
        item.CacheIndex = _items.Count;
        _items.Add(item);
    }

    internal void Lend(T item) => Swap(item, Active++);

    internal void TakeBack(T item) => Swap(item, --Active);

    /// <summary>Removes an item that is not in use.</summary>
    internal void Remove(T item)
    {
        Swap(item, _items.Count - 1);
        _items.RemoveAt(_items.Count - 1);
        item.CacheIndex = -1;
    }

    private void Swap(T item, int to)
    {
        int from = item.CacheIndex;
        T other = _items[to];
        (_items[to], _items[from]) = (item, other);
        other.CacheIndex = from;
        item.CacheIndex = to;
    }
}
