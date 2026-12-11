namespace Ravia.Samples.M4b;

/// <summary>Sample immutable item used by <see cref="M7b2GenericsRtlPage"/> to exercise generic component type inference.</summary>
public sealed record M7b2ShowcaseItem(int Id, string Title, string Tag);

/// <summary>
/// Generic component base class demonstrating <c>@inherits SelectableListBase&lt;TItem&gt;</c>
/// with inherited <c>[Parameter]</c> properties, <see cref="HasSelection"/> guard for value types,
/// and zero-boxing <see cref="EqualityComparer{T}.Default"/> equality.
/// </summary>
/// <typeparam name="TItem">Equatable item type.</typeparam>
public abstract class SelectableListBase<TItem> : RaviaComponent
    where TItem : IEquatable<TItem>
{
    /// <summary>Currently selected item value.</summary>
    [Parameter]
    public TItem? Selected { get; set; }

    /// <summary>
    /// Explicit selection flag so value-type instantiations (e.g. <c>TItem="int"</c>) distinguish
    /// "unselected" from <c>default(int)</c> (<c>0</c>) without nullable boxing.
    /// </summary>
    [Parameter]
    public bool HasSelection { get; set; } = true;

    /// <summary>Standard two-way binding callback for <see cref="Selected"/>.</summary>
    [Parameter]
    public RaviaCallback<TItem> SelectedChanged { get; set; }

    /// <summary>Returns true when <paramref name="candidate"/> matches the active selection (0 B GC).</summary>
    protected bool IsItemSelected(TItem candidate) =>
        HasSelection && EqualityComparer<TItem>.Default.Equals(Selected, candidate);
}
