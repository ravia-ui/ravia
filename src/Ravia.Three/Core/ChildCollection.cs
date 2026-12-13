// Ravia API shape for three.js r186 Object3D.children (src/core/Object3D.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Plan A6: three.js exposes a plain mutable array; Ravia exposes a read-only view whose mutation goes through
// Object3D.Add/Remove/Attach/Clear/RemoveFromParent so Parent links stay consistent. Mutating the hierarchy while
// enumerating it with foreach throws (List<T> semantics); three.js would silently skip or repeat children.

namespace Ravia.Three;

/// <summary>
/// The read-only children of an <see cref="Object3D"/> (three.js <c>children</c>). <c>foreach</c> uses a struct
/// enumerator and allocates nothing; mutate through <see cref="Object3D.Add(Object3D)"/>,
/// <see cref="Object3D.Remove(Object3D)"/>, <see cref="Object3D.Attach"/>, <see cref="Object3D.Clear"/> and
/// <see cref="Object3D.RemoveFromParent"/>.
/// </summary>
public sealed class ChildCollection
{
    private readonly List<Object3D> _items = [];

    internal ChildCollection()
    {
    }

    /// <summary>The number of children (three.js <c>children.length</c>).</summary>
    public int Count => _items.Count;

    /// <summary>The child at the given index.</summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="index"/> is out of range.</exception>
    public Object3D this[int index] => _items[index];

    internal List<Object3D> Items => _items;

    /// <summary>Returns the index of the given child, or -1 when it is not a child (three.js <c>children.indexOf</c>).</summary>
    public int IndexOf(Object3D item) => _items.IndexOf(item);

    /// <summary>Returns <see langword="true"/> if the given object is a child (three.js <c>children.includes</c>).</summary>
    public bool Contains(Object3D item) => _items.Contains(item);

    /// <summary>Returns a struct enumerator over the children (allocation-free <c>foreach</c>).</summary>
    public List<Object3D>.Enumerator GetEnumerator() => _items.GetEnumerator();

    /// <summary>Copies the children into a new array (setup-time convenience; allocates).</summary>
    public Object3D[] ToArray() => [.. _items];
}
