// Ported from three.js r186 (src/core/BufferGeometry.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan A12): attributes live in a small ordered list keyed by name (case-sensitive); BoundingBox and
// BoundingSphere are nullable structs; DrawRange.Count = int.MaxValue stands for three.js Infinity. Dispose() sets
// IsDisposed (the 'dispose' event and GPU release arrive in F1b). Not ported: isBufferGeometry, toJSON, indirect
// draws, morphAttributes/morphTargetsRelative (later milestone), EventDispatcher. userData is a plain object?
// reference that Copy shares, like three.js.

namespace Ravia.Three;

/// <summary>A range of a geometry rendered with one material (three.js geometry group).</summary>
/// <param name="Start">The first vertex (or index) of the group.</param>
/// <param name="Count">The number of vertices (or indices) of the group.</param>
/// <param name="MaterialIndex">The material index to use for this group.</param>
public record struct GeometryGroup(int Start, int Count, int MaterialIndex);

/// <summary>The part of a geometry to render (three.js <c>drawRange</c>).</summary>
/// <param name="Start">The first vertex (or index) to render.</param>
/// <param name="Count">The number of vertices (or indices) to render; <see cref="int.MaxValue"/> means everything (three.js <c>Infinity</c>).</param>
public record struct GeometryDrawRange(int Start, int Count);

/// <summary>A read-only, ordered view of a geometry's named attributes; <c>foreach</c> allocates nothing.</summary>
public readonly struct BufferGeometryAttributes
{
    private readonly List<KeyValuePair<string, BufferAttribute>> _items;

    internal BufferGeometryAttributes(List<KeyValuePair<string, BufferAttribute>> items) => _items = items;

    /// <summary>The number of attributes.</summary>
    public int Count => _items.Count;

    /// <summary>Returns the name/attribute pair at <paramref name="index"/> (insertion order).</summary>
    public KeyValuePair<string, BufferAttribute> this[int index] => _items[index];

    /// <summary>Returns the attribute with the given name, or <see langword="null"/>.</summary>
    public BufferAttribute? this[string name]
    {
        get
        {
            for (int i = 0; i < _items.Count; i++)
            {
                if (string.Equals(_items[i].Key, name, StringComparison.Ordinal))
                {
                    return _items[i].Value;
                }
            }

            return null;
        }
    }

    /// <summary>Returns a struct enumerator over the attributes in insertion order.</summary>
    public List<KeyValuePair<string, BufferAttribute>>.Enumerator GetEnumerator() => _items.GetEnumerator();
}

/// <summary>
/// A representation of mesh, line, or point geometry: vertex positions, face indices, normals, colors, UVs and
/// custom attributes (three.js <c>BufferGeometry</c>).
/// </summary>
public partial class BufferGeometry
{
    private static int s_nextId = -1;

    private readonly List<KeyValuePair<string, BufferAttribute>> _attributes = [];
    private string? _uuid;
    private Box3 _boundingBox;
    private AttributeStamp _boxStamp;
    private AttributeStamp _sphereStamp;
    private bool _hasBoundingBox;
    private Sphere _boundingSphere;
    private bool _hasBoundingSphere;
    private GeometryDrawRange _drawRange = new(0, int.MaxValue);

    /// <summary>Constructs an empty geometry.</summary>
    public BufferGeometry() => Id = Interlocked.Increment(ref s_nextId);

    /// <summary>The ID of the geometry (a process-wide counter, like three.js).</summary>
    public int Id { get; }

    /// <summary>The UUID of the geometry (generated on first access; setup-time, allocates).</summary>
    public string Uuid
    {
        get => _uuid ??= MathUtils.GenerateUUID();
        set => _uuid = value;
    }

    /// <summary>The name of the geometry.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The type of the geometry (three.js <c>type</c>, e.g. <c>"BufferGeometry"</c>).</summary>
    public virtual string Type => "BufferGeometry";

    /// <summary>The index buffer (vertex reuse across triangles), or <see langword="null"/> for a non-indexed geometry.</summary>
    public BufferAttribute? Index { get; private set; }

    /// <summary>The geometry's attributes in insertion order.</summary>
    public BufferGeometryAttributes Attributes => new(_attributes);

    /// <summary>
    /// The groups that split the geometry for multi-material rendering. Use <see cref="AddGroup"/> /
    /// <see cref="ClearGroups"/>: direct list edits do not bump the internal structure version.
    /// </summary>
    public List<GeometryGroup> Groups { get; } = [];

    /// <summary>The part of the geometry to render (default start 0, count <see cref="int.MaxValue"/> = everything).</summary>
    public GeometryDrawRange DrawRange => _drawRange;

    /// <summary>The bounding box, or <see langword="null"/> until <see cref="ComputeBoundingBox"/> runs.</summary>
    public Box3? BoundingBox
    {
        get => _hasBoundingBox && _boxStamp.Matches(GetAttribute("position")) ? _boundingBox : null;
        set
        {
            _boxStamp = _boxStamp.Capture(GetAttribute("position"));
            _hasBoundingBox = value.HasValue;
            _boundingBox = value.GetValueOrDefault();
        }
    }

    /// <summary>The bounding sphere, or <see langword="null"/> until <see cref="ComputeBoundingSphere"/> runs.</summary>
    public Sphere? BoundingSphere
    {
        get => _hasBoundingSphere && _sphereStamp.Matches(GetAttribute("position")) ? _boundingSphere : null;
        set
        {
            _sphereStamp = _sphereStamp.Capture(GetAttribute("position"));
            _hasBoundingSphere = value.HasValue;
            _boundingSphere = value.GetValueOrDefault();
        }
    }

    /// <summary>Custom user data (setup-time; shared by reference on <see cref="Copy"/>).</summary>
    public object? UserData { get; set; }

    /// <summary>Whether <see cref="Dispose"/> has been called.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>
    /// Incremented by structural changes (<see cref="SetIndex(BufferAttribute?)"/>, <see cref="SetAttribute"/>,
    /// <see cref="DeleteAttribute"/>, <see cref="AddGroup"/>, <see cref="ClearGroups"/>, <see cref="SetDrawRange"/>)
    /// so the F1b renderer can rebuild its bindings. three.js has no equivalent.
    /// </summary>
    internal int StructureVersion { get; private set; }

    /// <summary>Returns the index buffer, or <see langword="null"/>.</summary>
    public BufferAttribute? GetIndex() => Index;

    /// <summary>Sets the index buffer (or clears it with <see langword="null"/>).</summary>
    public BufferGeometry SetIndex(BufferAttribute? index)
    {
        Index = index;
        StructureVersion++;
        return this;
    }

    /// <summary>
    /// Sets the index from 16-bit values. Like three.js, a value of 65535 or more (the primitive-restart index)
    /// switches to a 32-bit index; otherwise the array is wrapped without copying.
    /// </summary>
    public BufferGeometry SetIndex(ushort[] index)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (System.Array.IndexOf(index, ushort.MaxValue) < 0)
        {
            return SetIndex(new Uint16BufferAttribute(index, 1));
        }

        var wide = new uint[index.Length];
        for (int i = 0; i < index.Length; i++)
        {
            wide[i] = index[i];
        }

        return SetIndex(new Uint32BufferAttribute(wide, 1));
    }

    /// <summary>
    /// Sets the index from 32-bit values: wrapped as a <see cref="Uint32BufferAttribute"/> when any value is 65535 or
    /// more (three.js <c>arrayNeedsUint32</c>), otherwise copied into a <see cref="Uint16BufferAttribute"/>.
    /// </summary>
    public BufferGeometry SetIndex(uint[] index)
    {
        ArgumentNullException.ThrowIfNull(index);
        for (int i = index.Length - 1; i >= 0; i--)
        {
            if (index[i] >= 65535)
            {
                return SetIndex(new Uint32BufferAttribute(index, 1));
            }
        }

        var narrow = new ushort[index.Length];
        for (int i = 0; i < index.Length; i++)
        {
            narrow[i] = (ushort)index[i];
        }

        return SetIndex(new Uint16BufferAttribute(narrow, 1));
    }

    /// <summary>
    /// Sets the index from <see cref="int"/> values (three.js <c>setIndex(array)</c>): copied into a
    /// <see cref="Uint32BufferAttribute"/> when any value is 65535 or more, otherwise into a <see cref="Uint16BufferAttribute"/>.
    /// </summary>
    public BufferGeometry SetIndex(int[] index)
    {
        ArgumentNullException.ThrowIfNull(index);
        bool needsUint32 = false;
        for (int i = index.Length - 1; i >= 0; i--)
        {
            if (index[i] >= 65535)
            {
                needsUint32 = true;
                break;
            }
        }

        if (needsUint32)
        {
            var wide = new uint[index.Length];
            for (int i = 0; i < index.Length; i++)
            {
                wide[i] = TypedArrayConversions.ToUint32(index[i]);
            }

            return SetIndex(new Uint32BufferAttribute(wide, 1));
        }

        var narrow = new ushort[index.Length];
        for (int i = 0; i < index.Length; i++)
        {
            narrow[i] = TypedArrayConversions.ToUint16(index[i]);
        }

        return SetIndex(new Uint16BufferAttribute(narrow, 1));
    }

    /// <summary>Returns the attribute with the given name (case-sensitive), or <see langword="null"/>.</summary>
    public BufferAttribute? GetAttribute(string name) => Attributes[name];

    /// <summary>Sets (adds or replaces) the attribute with the given name.</summary>
    public BufferGeometry SetAttribute(string name, BufferAttribute attribute)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(attribute);
        int i = IndexOfAttribute(name);
        if (i >= 0)
        {
            _attributes[i] = new KeyValuePair<string, BufferAttribute>(name, attribute);
        }
        else
        {
            _attributes.Add(new KeyValuePair<string, BufferAttribute>(name, attribute));
        }

        StructureVersion++;
        return this;
    }

    /// <summary>Deletes the attribute with the given name (no-op when absent).</summary>
    public BufferGeometry DeleteAttribute(string name)
    {
        int i = IndexOfAttribute(name);
        if (i >= 0)
        {
            _attributes.RemoveAt(i);
            StructureVersion++;
        }

        return this;
    }

    /// <summary>Returns <see langword="true"/> if an attribute with the given name exists.</summary>
    public bool HasAttribute(string name) => IndexOfAttribute(name) >= 0;

    /// <summary>Adds a group for multi-material rendering.</summary>
    public void AddGroup(int start, int count, int materialIndex = 0)
    {
        Groups.Add(new GeometryGroup(start, count, materialIndex));
        StructureVersion++;
    }

    /// <summary>Clears all groups.</summary>
    public void ClearGroups()
    {
        Groups.Clear();
        StructureVersion++;
    }

    /// <summary>Sets the draw range (<paramref name="count"/> = <see cref="int.MaxValue"/> renders everything).</summary>
    public void SetDrawRange(int start, int count)
    {
        _drawRange = new GeometryDrawRange(start, count);
        StructureVersion++;
    }

    /// <summary>Returns a new geometry with the same data (setup-time, allocates).</summary>
    public virtual BufferGeometry Clone() => new BufferGeometry().Copy(this);

    /// <summary>
    /// Copies the given geometry into this one: index and attributes are cloned (interleaved attributes that share a
    /// buffer keep sharing one cloned buffer), groups, bounds, draw range and user data are copied.
    /// </summary>
    public virtual BufferGeometry Copy(BufferGeometry source)
    {
        ArgumentNullException.ThrowIfNull(source);

        Index = null;
        _attributes.Clear();
        Groups.Clear();
        _hasBoundingBox = false;
        _hasBoundingSphere = false;

        Dictionary<InterleavedBuffer, InterleavedBuffer>? interleaved = null;

        Name = source.Name;

        if (source.Index is { } index)
        {
            SetIndex(index.Clone());
        }

        foreach (KeyValuePair<string, BufferAttribute> pair in source._attributes)
        {
            BufferAttribute clone = pair.Value is InterleavedBufferAttribute ia
                ? ia.Clone(interleaved ??= [])
                : pair.Value.Clone();
            SetAttribute(pair.Key, clone);
        }

        foreach (GeometryGroup group in source.Groups)
        {
            AddGroup(group.Start, group.Count, group.MaterialIndex);
        }

        _boundingBox = source._boundingBox;
        _boxStamp = _boxStamp.Capture(GetAttribute("position"));
        _hasBoundingBox = source.BoundingBox.HasValue;
        _boundingSphere = source._boundingSphere;
        _sphereStamp = _sphereStamp.Capture(GetAttribute("position"));
        _hasBoundingSphere = source.BoundingSphere.HasValue;

        SetDrawRange(source._drawRange.Start, source._drawRange.Count);

        UserData = source.UserData;
        return this;
    }

    /// <summary>
    /// Renderer bindings of this geometry (plan A19): one slot per <see cref="WebGPURenderer"/> that drew it.
    /// </summary>
    internal RendererSlot? RendererSlots { get; set; }

    /// <summary>
    /// Frees the geometry: sets <see cref="IsDisposed"/> and queues the release of its GPU buffers in every renderer
    /// that uploaded it (applied at that renderer's next <c>Render</c>). Rendering it again re-uploads it, like three.js.
    /// </summary>
    public virtual void Dispose()
    {
        IsDisposed = true;
        RendererSlots = RendererSlot.ReleaseChain(RendererSlots, Interop.ThreeAbi.ReleaseGeometry);
    }

    private int IndexOfAttribute(string name)
    {
        for (int i = 0; i < _attributes.Count; i++)
        {
            if (string.Equals(_attributes[i].Key, name, StringComparison.Ordinal))
            {
                return i;
            }
        }

        return -1;
    }
}
