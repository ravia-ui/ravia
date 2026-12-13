// Ported from three.js r186 (src/core/BufferAttribute.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan A11): BufferAttribute is an abstract base with float accessors; Float32BufferAttribute,
// Uint16BufferAttribute and Uint32BufferAttribute (TypedBufferAttributes.cs) wrap the caller's array without
// copying, and InterleavedBufferAttribute derives from it too so a geometry stores one attribute type.
// Not ported: isBufferAttribute, toJSON, onUpload/onUploadCallback (JS upload hook), gpuType, dispose events
// (F1b), Int8/Uint8/Uint8Clamped/Int16/Int32/Float16 attributes. copy/set/copyArray live on the typed subclasses.

namespace Ravia.Three;

/// <summary>
/// Stores data for an attribute (such as vertex positions, face indices, normals, colors, UVs) associated with a
/// <see cref="BufferGeometry"/> (three.js <c>BufferAttribute</c>). The float accessors (<see cref="GetX(int)"/> …
/// <see cref="SetXYZW(int, float, float, float, float)"/>) honour <see cref="Normalized"/> like three.js.
/// </summary>
public abstract class BufferAttribute
{
    private static int s_nextId = -1;

    private List<(int Start, int Count)>? _updateRanges;
    private int _version;

    /// <summary>Initializes the shared state; only types in this assembly derive from <see cref="BufferAttribute"/>.</summary>
    private protected BufferAttribute(int itemSize, bool normalized)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(itemSize, 1);
        Id = Interlocked.Increment(ref s_nextId);
        ItemSize = itemSize;
        Normalized = normalized;
    }

    /// <summary>The ID of the buffer attribute (a process-wide counter, like three.js).</summary>
    public int Id { get; }

    /// <summary>The name of the buffer attribute.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>The number of values of the array that are associated with a particular vertex.</summary>
    public int ItemSize { get; private protected set; }

    /// <summary>The number of items (vertices) stored in the attribute: the array length divided by <see cref="ItemSize"/>.</summary>
    public abstract int Count { get; }

    /// <summary>
    /// Whether integer data maps to the range [0, 1] (unsigned) when read through the float accessors and is scaled
    /// back when written.
    /// </summary>
    public bool Normalized { get; set; }

    /// <summary>The usage hint of the attribute (default <see cref="BufferUsage.StaticDraw"/>).</summary>
    public virtual BufferUsage Usage { get; set; } = BufferUsage.StaticDraw;

    /// <summary>
    /// The ranges (in array elements) that should be uploaded on the next update. Empty means the whole buffer.
    /// </summary>
    public virtual List<(int Start, int Count)> UpdateRanges => _updateRanges ??= [];

    /// <summary>A version number, incremented every time <see cref="NeedsUpdate"/> is set to <see langword="true"/>.</summary>
    public virtual int Version => _version;

    /// <summary>Setting this to <see langword="true"/> increments <see cref="Version"/> (three.js setter-only semantics).</summary>
    public bool NeedsUpdate
    {
        set
        {
            if (value)
            {
                IncrementVersion();
            }
        }
    }

    /// <summary>Sets <see cref="Usage"/>.</summary>
    public BufferAttribute SetUsage(BufferUsage value)
    {
        Usage = value;
        return this;
    }

    /// <summary>Adds a range of data (in array elements) to upload on the next update.</summary>
    public void AddUpdateRange(int start, int count) => UpdateRanges.Add((start, count));

    /// <summary>Clears the update ranges.</summary>
    public void ClearUpdateRanges() => UpdateRanges.Clear();

    /// <summary>
    /// Copies the raw values of item <paramref name="index2"/> of <paramref name="attribute"/> into item
    /// <paramref name="index1"/> of this attribute (no normalization, like three.js).
    /// </summary>
    public BufferAttribute CopyAt(int index1, BufferAttribute attribute, int index2)
    {
        ArgumentNullException.ThrowIfNull(attribute);
        int o1 = ItemOffset(index1);
        int o2 = attribute.ItemOffset(index2);
        for (int i = 0; i < ItemSize; i++)
        {
            SetRaw(o1 + i, attribute.GetRaw(o2 + i));
        }

        return this;
    }

    /// <summary>Applies the given 3x3 matrix to every item (item size 2 or 3; other sizes are left unchanged).</summary>
    public BufferAttribute ApplyMatrix3(in Matrix3 m)
    {
        if (ItemSize == 2)
        {
            Vector2 v = default;
            for (int i = 0, l = Count; i < l; i++)
            {
                v.FromBufferAttribute(this, i).ApplyMatrix3(m);
                SetXY(i, v.X, v.Y);
            }
        }
        else if (ItemSize == 3)
        {
            Vector3 v = default;
            for (int i = 0, l = Count; i < l; i++)
            {
                v.FromBufferAttribute(this, i).ApplyMatrix3(m);
                SetXYZ(i, v.X, v.Y, v.Z);
            }
        }

        return this;
    }

    /// <summary>Applies the given 4x4 matrix to every item, treating items as 3D points.</summary>
    public BufferAttribute ApplyMatrix4(in Matrix4 m)
    {
        Vector3 v = default;
        for (int i = 0, l = Count; i < l; i++)
        {
            v.FromBufferAttribute(this, i).ApplyMatrix4(m);
            SetXYZ(i, v.X, v.Y, v.Z);
        }

        return this;
    }

    /// <summary>Applies the given normal matrix to every item (and normalizes it), treating items as 3D vectors.</summary>
    public BufferAttribute ApplyNormalMatrix(in Matrix3 m)
    {
        Vector3 v = default;
        for (int i = 0, l = Count; i < l; i++)
        {
            v.FromBufferAttribute(this, i).ApplyNormalMatrix(m);
            SetXYZ(i, v.X, v.Y, v.Z);
        }

        return this;
    }

    /// <summary>Applies the upper 3x3 of the given matrix to every item and normalizes it (3D directions).</summary>
    public BufferAttribute TransformDirection(in Matrix4 m)
    {
        Vector3 v = default;
        for (int i = 0, l = Count; i < l; i++)
        {
            v.FromBufferAttribute(this, i).TransformDirection(m);
            SetXYZ(i, v.X, v.Y, v.Z);
        }

        return this;
    }

    /// <summary>Returns the given component of the item at <paramref name="index"/> (denormalized if <see cref="Normalized"/>).</summary>
    public float GetComponent(int index, int component) => Load(ItemOffset(index) + component);

    /// <summary>Sets the given component of the item at <paramref name="index"/> (normalized if <see cref="Normalized"/>).</summary>
    public BufferAttribute SetComponent(int index, int component, float value)
    {
        Store(ItemOffset(index) + component, value);
        return this;
    }

    /// <summary>Returns the x component of the item at <paramref name="index"/>.</summary>
    public float GetX(int index) => Load(ItemOffset(index));

    /// <summary>Sets the x component of the item at <paramref name="index"/>.</summary>
    public BufferAttribute SetX(int index, float x)
    {
        Store(ItemOffset(index), x);
        return this;
    }

    /// <summary>Returns the y component of the item at <paramref name="index"/>.</summary>
    public float GetY(int index) => Load(ItemOffset(index) + 1);

    /// <summary>Sets the y component of the item at <paramref name="index"/>.</summary>
    public BufferAttribute SetY(int index, float y)
    {
        Store(ItemOffset(index) + 1, y);
        return this;
    }

    /// <summary>Returns the z component of the item at <paramref name="index"/>.</summary>
    public float GetZ(int index) => Load(ItemOffset(index) + 2);

    /// <summary>Sets the z component of the item at <paramref name="index"/>.</summary>
    public BufferAttribute SetZ(int index, float z)
    {
        Store(ItemOffset(index) + 2, z);
        return this;
    }

    /// <summary>Returns the w component of the item at <paramref name="index"/>.</summary>
    public float GetW(int index) => Load(ItemOffset(index) + 3);

    /// <summary>Sets the w component of the item at <paramref name="index"/>.</summary>
    public BufferAttribute SetW(int index, float w)
    {
        Store(ItemOffset(index) + 3, w);
        return this;
    }

    /// <summary>Sets the x and y components of the item at <paramref name="index"/>.</summary>
    public BufferAttribute SetXY(int index, float x, float y)
    {
        int o = ItemOffset(index);
        Store(o, x);
        Store(o + 1, y);
        return this;
    }

    /// <summary>Sets the x, y and z components of the item at <paramref name="index"/>.</summary>
    public BufferAttribute SetXYZ(int index, float x, float y, float z)
    {
        int o = ItemOffset(index);
        Store(o, x);
        Store(o + 1, y);
        Store(o + 2, z);
        return this;
    }

    /// <summary>Sets the x, y, z and w components of the item at <paramref name="index"/>.</summary>
    public BufferAttribute SetXYZW(int index, float x, float y, float z, float w)
    {
        int o = ItemOffset(index);
        Store(o, x);
        Store(o + 1, y);
        Store(o + 2, z);
        Store(o + 3, w);
        return this;
    }

    /// <summary>
    /// Returns a new attribute with a copy of the data (setup-time, allocates). An
    /// <see cref="InterleavedBufferAttribute"/> clones into a de-interleaved <see cref="Float32BufferAttribute"/>, like three.js.
    /// </summary>
    public abstract BufferAttribute Clone();

    /// <summary>Reads the raw (integer) value of item <paramref name="index"/>'s first component; used for index buffers.</summary>
    internal int ReadIndex(int index) => (int)GetRaw(ItemOffset(index));

    /// <summary>The array element where item <paramref name="index"/> starts.</summary>
    private protected virtual int ItemOffset(int index) => index * ItemSize;

    /// <summary>Increments <see cref="Version"/> (interleaved attributes forward to their buffer).</summary>
    private protected virtual void IncrementVersion() => _version++;

    /// <summary>Reads a raw array element (exact for every supported element type).</summary>
    private protected abstract double GetRaw(int arrayIndex);

    /// <summary>Writes a raw array element with JavaScript typed-array conversion semantics.</summary>
    private protected abstract void SetRaw(int arrayIndex, double value);

    /// <summary>Maps a raw integer value to the normalized float range (identity for float storage).</summary>
    private protected abstract double DenormalizeRaw(double value);

    /// <summary>Maps a normalized float to the raw integer range (identity for float storage).</summary>
    private protected abstract double NormalizeValue(double value);

    /// <summary>
    /// Creates an empty attribute of the same storage type, item size and <see cref="Normalized"/> flag holding
    /// <paramref name="count"/> items (interleaved attributes create a <see cref="Float32BufferAttribute"/>).
    /// </summary>
    internal abstract BufferAttribute CreateLike(int count);

    private float Load(int arrayIndex)
    {
        double value = GetRaw(arrayIndex);
        if (Normalized)
        {
            value = DenormalizeRaw(value);
        }

        return (float)value;
    }

    private void Store(int arrayIndex, float value)
    {
        double v = value;
        if (Normalized)
        {
            v = NormalizeValue(v);
        }

        SetRaw(arrayIndex, v);
    }
}
