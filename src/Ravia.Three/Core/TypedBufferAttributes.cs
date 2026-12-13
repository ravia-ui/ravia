// Ported from three.js r186 (src/core/BufferAttribute.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Deviation (plan A11): the (array, itemSize, normalized) constructors WRAP the caller's array without copying
// (three.js's typed-attribute subclasses copy into a new typed array). Writes through the float accessors follow
// JavaScript typed-array conversion (truncation and modulo 2^16 / 2^32 for the integer types; normalized values
// use Math.round). copy() copies a same-typed source (three.js swaps in the source's array type).

namespace Ravia.Three;

/// <summary>Conversions shared by the typed attributes (JavaScript typed-array store semantics).</summary>
internal static class TypedArrayConversions
{
    /// <summary>JavaScript <c>ToUint16</c>: NaN/±∞ → 0, truncate, modulo 2^16.</summary>
    public static ushort ToUint16(double value)
    {
        if (!double.IsFinite(value))
        {
            return 0;
        }

        double r = Math.Truncate(value) % 65536.0;
        return (ushort)(r < 0 ? r + 65536.0 : r);
    }

    /// <summary>JavaScript <c>ToUint32</c>: NaN/±∞ → 0, truncate, modulo 2^32.</summary>
    public static uint ToUint32(double value)
    {
        if (!double.IsFinite(value))
        {
            return 0;
        }

        double r = Math.Truncate(value) % 4294967296.0;
        return (uint)(r < 0 ? r + 4294967296.0 : r);
    }
}

/// <summary>A <see cref="BufferAttribute"/> over a <see cref="float"/> array (three.js <c>Float32BufferAttribute</c>).</summary>
public sealed class Float32BufferAttribute : BufferAttribute
{
    /// <summary>Wraps <paramref name="array"/> (not copied) with the given item size.</summary>
    public Float32BufferAttribute(float[] array, int itemSize, bool normalized = false)
        : base(itemSize, normalized)
    {
        ArgumentNullException.ThrowIfNull(array);
        Array = array;
    }

    /// <summary>Allocates a zeroed array of <paramref name="count"/> × <paramref name="itemSize"/> floats.</summary>
    public Float32BufferAttribute(int count, int itemSize)
        : base(itemSize, false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Array = new float[count * itemSize];
    }

    /// <summary>The array holding the attribute data (shared with the caller, never copied by the API).</summary>
    public float[] Array { get; private set; }

    /// <inheritdoc />
    public override int Count => Array.Length / ItemSize;

    /// <summary>Copies the values of <paramref name="value"/> into the array, starting at <paramref name="offset"/> (no normalization).</summary>
    public Float32BufferAttribute Set(ReadOnlySpan<float> value, int offset = 0)
    {
        value.CopyTo(Array.AsSpan(offset));
        return this;
    }

    /// <summary>Copies <paramref name="array"/> into the start of this attribute's array.</summary>
    public Float32BufferAttribute CopyArray(ReadOnlySpan<float> array) => Set(array);

    /// <summary>Copies name, a new copy of the array, item size, normalized flag and usage from <paramref name="source"/> (not the version).</summary>
    public Float32BufferAttribute Copy(Float32BufferAttribute source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Name = source.Name;
        Array = (float[])source.Array.Clone();
        ItemSize = source.ItemSize;
        Normalized = source.Normalized;
        Usage = source.Usage;
        return this;
    }

    /// <inheritdoc />
    public override Float32BufferAttribute Clone() => new Float32BufferAttribute(Array, ItemSize).Copy(this);

    internal override BufferAttribute CreateLike(int count) => new Float32BufferAttribute(new float[count * ItemSize], ItemSize, Normalized);

    private protected override double GetRaw(int arrayIndex) => Array[arrayIndex];

    private protected override void SetRaw(int arrayIndex, double value) => Array[arrayIndex] = (float)value;

    private protected override double DenormalizeRaw(double value) => value;

    private protected override double NormalizeValue(double value) => value;
}

/// <summary>
/// A <see cref="BufferAttribute"/> over a <see cref="ushort"/> array (three.js <c>Uint16BufferAttribute</c>), typically
/// an index buffer.
/// </summary>
public sealed class Uint16BufferAttribute : BufferAttribute
{
    /// <summary>Wraps <paramref name="array"/> (not copied) with the given item size.</summary>
    public Uint16BufferAttribute(ushort[] array, int itemSize, bool normalized = false)
        : base(itemSize, normalized)
    {
        ArgumentNullException.ThrowIfNull(array);
        Array = array;
    }

    /// <summary>Allocates a zeroed array of <paramref name="count"/> × <paramref name="itemSize"/> values.</summary>
    public Uint16BufferAttribute(int count, int itemSize)
        : base(itemSize, false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Array = new ushort[count * itemSize];
    }

    /// <summary>The array holding the attribute data (shared with the caller, never copied by the API).</summary>
    public ushort[] Array { get; private set; }

    /// <inheritdoc />
    public override int Count => Array.Length / ItemSize;

    /// <summary>Returns the raw integer value of item <paramref name="index"/>'s first component (no normalization).</summary>
    public int GetIndex(int index) => Array[index * ItemSize];

    /// <summary>Sets the raw integer value of item <paramref name="index"/>'s first component (no normalization).</summary>
    public Uint16BufferAttribute SetIndex(int index, int value)
    {
        Array[index * ItemSize] = (ushort)value;
        return this;
    }

    /// <summary>Copies the values of <paramref name="value"/> into the array, starting at <paramref name="offset"/>.</summary>
    public Uint16BufferAttribute Set(ReadOnlySpan<ushort> value, int offset = 0)
    {
        value.CopyTo(Array.AsSpan(offset));
        return this;
    }

    /// <summary>Copies <paramref name="array"/> into the start of this attribute's array.</summary>
    public Uint16BufferAttribute CopyArray(ReadOnlySpan<ushort> array) => Set(array);

    /// <summary>Copies name, a new copy of the array, item size, normalized flag and usage from <paramref name="source"/> (not the version).</summary>
    public Uint16BufferAttribute Copy(Uint16BufferAttribute source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Name = source.Name;
        Array = (ushort[])source.Array.Clone();
        ItemSize = source.ItemSize;
        Normalized = source.Normalized;
        Usage = source.Usage;
        return this;
    }

    /// <inheritdoc />
    public override Uint16BufferAttribute Clone() => new Uint16BufferAttribute(Array, ItemSize).Copy(this);

    internal override BufferAttribute CreateLike(int count) => new Uint16BufferAttribute(new ushort[count * ItemSize], ItemSize, Normalized);

    private protected override double GetRaw(int arrayIndex) => Array[arrayIndex];

    private protected override void SetRaw(int arrayIndex, double value) => Array[arrayIndex] = TypedArrayConversions.ToUint16(value);

    private protected override double DenormalizeRaw(double value) => value / 65535.0;

    private protected override double NormalizeValue(double value) => MathUtils.JsRound(value * 65535.0);
}

/// <summary>
/// A <see cref="BufferAttribute"/> over a <see cref="uint"/> array (three.js <c>Uint32BufferAttribute</c>), typically
/// an index buffer with more than 65,535 vertices.
/// </summary>
public sealed class Uint32BufferAttribute : BufferAttribute
{
    /// <summary>Wraps <paramref name="array"/> (not copied) with the given item size.</summary>
    public Uint32BufferAttribute(uint[] array, int itemSize, bool normalized = false)
        : base(itemSize, normalized)
    {
        ArgumentNullException.ThrowIfNull(array);
        Array = array;
    }

    /// <summary>Allocates a zeroed array of <paramref name="count"/> × <paramref name="itemSize"/> values.</summary>
    public Uint32BufferAttribute(int count, int itemSize)
        : base(itemSize, false)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Array = new uint[count * itemSize];
    }

    /// <summary>The array holding the attribute data (shared with the caller, never copied by the API).</summary>
    public uint[] Array { get; private set; }

    /// <inheritdoc />
    public override int Count => Array.Length / ItemSize;

    /// <summary>Returns the raw integer value of item <paramref name="index"/>'s first component (no normalization).</summary>
    public int GetIndex(int index) => (int)Array[index * ItemSize];

    /// <summary>Sets the raw integer value of item <paramref name="index"/>'s first component (no normalization).</summary>
    public Uint32BufferAttribute SetIndex(int index, int value)
    {
        Array[index * ItemSize] = (uint)value;
        return this;
    }

    /// <summary>Copies the values of <paramref name="value"/> into the array, starting at <paramref name="offset"/>.</summary>
    public Uint32BufferAttribute Set(ReadOnlySpan<uint> value, int offset = 0)
    {
        value.CopyTo(Array.AsSpan(offset));
        return this;
    }

    /// <summary>Copies <paramref name="array"/> into the start of this attribute's array.</summary>
    public Uint32BufferAttribute CopyArray(ReadOnlySpan<uint> array) => Set(array);

    /// <summary>Copies name, a new copy of the array, item size, normalized flag and usage from <paramref name="source"/> (not the version).</summary>
    public Uint32BufferAttribute Copy(Uint32BufferAttribute source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Name = source.Name;
        Array = (uint[])source.Array.Clone();
        ItemSize = source.ItemSize;
        Normalized = source.Normalized;
        Usage = source.Usage;
        return this;
    }

    /// <inheritdoc />
    public override Uint32BufferAttribute Clone() => new Uint32BufferAttribute(Array, ItemSize).Copy(this);

    internal override BufferAttribute CreateLike(int count) => new Uint32BufferAttribute(new uint[count * ItemSize], ItemSize, Normalized);

    private protected override double GetRaw(int arrayIndex) => Array[arrayIndex];

    private protected override void SetRaw(int arrayIndex, double value) => Array[arrayIndex] = TypedArrayConversions.ToUint32(value);

    private protected override double DenormalizeRaw(double value) => value / 4294967295.0;

    private protected override double NormalizeValue(double value) => MathUtils.JsRound(value * 4294967295.0);
}
