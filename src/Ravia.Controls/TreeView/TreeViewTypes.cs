namespace Ravia.Controls;

/// <summary>Selection mode for <see cref="TreeView{TItem}"/>.</summary>
public enum TreeSelectionMode : byte
{
    /// <summary>Rows cannot be selected.</summary>
    None = 0,

    /// <summary>At most one node may be selected at a time (<see cref="TreeView{TItem}.SelectedItem"/>).</summary>
    Single = 1,

    /// <summary>Multiple nodes may be selected simultaneously via stable string keys (<see cref="TreeView{TItem}.SelectedKeys"/>).</summary>
    Multi = 2,
}

/// <summary>
/// Zero-boxing value-type context passed to <see cref="TreeView{TItem}.ItemTemplate"/> for each visible row.
/// </summary>
/// <typeparam name="TItem">Tree node model type.</typeparam>
public readonly struct TreeNodeContext<TItem>
{
    /// <summary>Creates a <see cref="TreeNodeContext{TItem}"/> snapshot.</summary>
    public TreeNodeContext(
        TItem item,
        string key,
        int depth,
        bool hasChildren,
        bool isExpanded,
        bool isSelected,
        bool isLoading)
    {
        Item = item;
        Key = key;
        Depth = depth;
        HasChildren = hasChildren;
        IsExpanded = isExpanded;
        IsSelected = isSelected;
        IsLoading = isLoading;
    }

    /// <summary>Underlying node data item.</summary>
    public TItem Item { get; }

    /// <summary>Stable unique string key identifying this node.</summary>
    public string Key { get; }

    /// <summary>Zero-based nesting depth (<c>0</c> = root level).</summary>
    public int Depth { get; }

    /// <summary>True when this node has children or can lazily load children.</summary>
    public bool HasChildren { get; }

    /// <summary>True when this node is currently expanded.</summary>
    public bool IsExpanded { get; }

    /// <summary>True when this node is currently selected.</summary>
    public bool IsSelected { get; }

    /// <summary>True while <see cref="TreeView{TItem}.LoadChildrenAsync"/> is loading children for this node.</summary>
    public bool IsLoading { get; }
}

/// <summary>Flat flattened-row descriptor stored in <see cref="TreeView{TItem}"/>'s reusable array buffer.</summary>
internal struct FlatTreeRow<TItem>
{
    public TItem Item;
    public string Key;
    public int Depth;
    public int ParentFlatIndex;
    public bool HasChildren;
    public bool IsExpanded;
    public bool IsLoading;
}
