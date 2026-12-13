// Ported from three.js r186 (src/core/InterleavedBufferAttribute.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan A11): derives from BufferAttribute (three.js duck-types it) so a geometry stores one attribute
// type; Version/NeedsUpdate/Usage/UpdateRanges forward to the shared InterleavedBuffer. clone() without data
// de-interleaves into a Float32BufferAttribute (three.js logs the same note); clone(data) is
// Clone(Dictionary<InterleavedBuffer, InterleavedBuffer>) and keeps buffers shared. Not ported:
// isInterleavedBufferAttribute, toJSON.

using System.Diagnostics;

namespace Ravia.Three;

/// <summary>An attribute view into an <see cref="InterleavedBuffer"/> (three.js <c>InterleavedBufferAttribute</c>).</summary>
public sealed class InterleavedBufferAttribute : BufferAttribute
{
    /// <summary>Constructs a view of <paramref name="interleavedBuffer"/> starting at <paramref name="offset"/> floats into each vertex.</summary>
    public InterleavedBufferAttribute(InterleavedBuffer interleavedBuffer, int itemSize, int offset, bool normalized = false)
        : base(itemSize, normalized)
    {
        ArgumentNullException.ThrowIfNull(interleavedBuffer);
        Data = interleavedBuffer;
        Offset = offset;
    }

    /// <summary>The buffer holding the interleaved data.</summary>
    public InterleavedBuffer Data { get; }

    /// <summary>The offset (in floats) of this attribute within each vertex.</summary>
    public int Offset { get; }

    /// <summary>The interleaved buffer's array.</summary>
    public float[] Array => Data.Array;

    /// <summary>The number of vertices of the interleaved buffer.</summary>
    public override int Count => Data.Count;

    /// <summary>The usage of the interleaved buffer.</summary>
    public override BufferUsage Usage
    {
        get => Data.Usage;
        set => Data.Usage = value;
    }

    /// <summary>The update ranges of the interleaved buffer.</summary>
    public override List<(int Start, int Count)> UpdateRanges => Data.UpdateRanges;

    /// <summary>The version of the interleaved buffer.</summary>
    public override int Version => Data.Version;

    /// <summary>
    /// De-interleaves the data into a new <see cref="Float32BufferAttribute"/> (setup-time, allocates), like three.js
    /// <c>clone()</c> without arguments.
    /// </summary>
    public override Float32BufferAttribute Clone()
    {
        Debug.WriteLine("THREE.InterleavedBufferAttribute.clone(): Cloning an interleaved buffer attribute will de-interleave buffer data.");
        var array = new float[Count * ItemSize];
        int k = 0;
        for (int i = 0; i < Count; i++)
        {
            int index = (i * Data.Stride) + Offset;
            for (int j = 0; j < ItemSize; j++)
            {
                array[k++] = Data.Array[index + j];
            }
        }

        return new Float32BufferAttribute(array, ItemSize, Normalized);
    }

    /// <summary>
    /// Clones this attribute, keeping it interleaved: the buffer is cloned once per <paramref name="interleavedBuffers"/>
    /// map (source → clone) so attributes that shared a buffer still share the cloned one (three.js <c>clone(data)</c>).
    /// </summary>
    public InterleavedBufferAttribute Clone(Dictionary<InterleavedBuffer, InterleavedBuffer> interleavedBuffers)
    {
        ArgumentNullException.ThrowIfNull(interleavedBuffers);
        if (!interleavedBuffers.TryGetValue(Data, out InterleavedBuffer? buffer))
        {
            buffer = Data.Clone();
            interleavedBuffers.Add(Data, buffer);
        }

        return new InterleavedBufferAttribute(buffer, ItemSize, Offset, Normalized);
    }

    internal override BufferAttribute CreateLike(int count) => new Float32BufferAttribute(new float[count * ItemSize], ItemSize, Normalized);

    private protected override int ItemOffset(int index) => (index * Data.Stride) + Offset;

    private protected override void IncrementVersion() => Data.NeedsUpdate = true;

    private protected override double GetRaw(int arrayIndex) => Data.Array[arrayIndex];

    private protected override void SetRaw(int arrayIndex, double value) => Data.Array[arrayIndex] = (float)value;

    private protected override double DenormalizeRaw(double value) => value;

    private protected override double NormalizeValue(double value) => value;
}
