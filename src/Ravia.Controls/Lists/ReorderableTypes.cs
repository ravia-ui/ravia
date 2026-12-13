namespace Ravia.Controls;

/// <summary>
/// Discrete reorder notification raised by <see cref="ReorderableList{TItem}.OnReorder"/>.
/// <see cref="NewIndex"/> is an <b>after-removal</b> index: apply it with <c>RemoveAt(OldIndex)</c>
/// followed by <c>Insert(NewIndex, item)</c> (see <see cref="ApplyTo{T}"/>).
/// </summary>
/// <param name="OldIndex">Zero-based index the item occupied before the move.</param>
/// <param name="NewIndex">Zero-based index the item occupies after the move (after-removal semantics).</param>
public readonly record struct ReorderEvent(int OldIndex, int NewIndex)
{
    /// <summary>True when the move changes the item order.</summary>
    public bool IsMove => OldIndex != NewIndex;

    /// <summary>
    /// Applies this move to <paramref name="list"/> with <c>RemoveAt(OldIndex)</c> + <c>Insert(NewIndex, item)</c>.
    /// Out-of-range or no-op moves are ignored. Allocation-free for <see cref="List{T}"/> within capacity.
    /// </summary>
    /// <typeparam name="T">Item type.</typeparam>
    /// <param name="list">Mutable list to reorder in place.</param>
    public void ApplyTo<T>(IList<T> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        int count = list.Count;
        if (OldIndex == NewIndex || (uint)OldIndex >= (uint)count || (uint)NewIndex >= (uint)count)
        {
            return;
        }

        T item = list[OldIndex];
        list.RemoveAt(OldIndex);
        list.Insert(NewIndex, item);
    }
}

/// <summary>How a <see cref="ReorderableList{TItem}"/> row starts a pointer/touch drag.</summary>
public enum ReorderTrigger : byte
{
    /// <summary>Shows a dot-grip handle on pointer devices and uses a whole-row long-press on touch devices.</summary>
    Auto = 0,

    /// <summary>Always drags from the built-in dot-grip handle (6 pt slop) on every input modality.</summary>
    Handle = 1,

    /// <summary>Always drags the whole row after a sustained long-press.</summary>
    LongPress = 2,

    /// <summary>Drags the whole row as soon as the pointer moves past the 6 pt slop.</summary>
    Immediate = 3,
}

/// <summary>Logical edge on which the built-in reorder handle is placed (mirrored under RTL).</summary>
public enum ReorderHandlePosition : byte
{
    /// <summary>Handle at the logical end of the row (right in LTR, left in RTL).</summary>
    Trailing = 0,

    /// <summary>Handle at the logical start of the row (left in LTR, right in RTL).</summary>
    Leading = 1,
}

/// <summary>Zero-boxing per-row context passed to <see cref="ReorderableList{TItem}.ItemTemplate"/>.</summary>
/// <typeparam name="TItem">Item model type.</typeparam>
/// <param name="Item">Row item.</param>
/// <param name="Index">Current zero-based index of the row in <see cref="ReorderableList{TItem}.Items"/>.</param>
/// <param name="IsDragging">True when this template instance renders the lifted drag proxy.</param>
/// <param name="IsGrabbed">True while the row is grabbed for keyboard reordering.</param>
public readonly record struct ReorderableItemContext<TItem>(TItem Item, int Index, bool IsDragging, bool IsGrabbed);

/// <summary>Unboxed in-app drag payload staged by <see cref="ReorderableList{TItem}"/> rows.</summary>
/// <param name="ListId">Owning list component id (rejects drags from other lists).</param>
/// <param name="Index">Source item index captured when the payload was staged.</param>
internal readonly record struct ReorderDragToken(uint ListId, int Index);
