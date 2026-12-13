// Ported from three.js r186 (src/core/InterleavedBuffer.js), MIT License,
// Copyright © 2010-2026 three.js authors. See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan A11): float storage only (three.js accepts any typed array); the array is wrapped, not
// copied. F1b flattens interleaved data at upload (setup-time allocation). Not ported: isInterleavedBuffer,
// toJSON, onUpload/onUploadCallback. clone(data) is Clone(); attribute-level sharing lives in
// InterleavedBufferAttribute.Clone(Dictionary). The uuid is generated lazily.

namespace Ravia.Three;

/// <summary>
/// "Interleaved" means that multiple attributes, possibly of different types, are packed into a single array
/// (three.js <c>InterleavedBuffer</c>). Used through <see cref="InterleavedBufferAttribute"/>.
/// </summary>
public sealed class InterleavedBuffer
{
    private List<(int Start, int Count)>? _updateRanges;
    private string? _uuid;

    /// <summary>Wraps <paramref name="array"/> (not copied); <paramref name="stride"/> is the number of floats per vertex.</summary>
    public InterleavedBuffer(float[] array, int stride)
    {
        ArgumentNullException.ThrowIfNull(array);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, 1);
        Array = array;
        Stride = stride;
    }

    /// <summary>The array holding the interleaved data.</summary>
    public float[] Array { get; private set; }

    /// <summary>The number of array elements per vertex.</summary>
    public int Stride { get; private set; }

    /// <summary>The number of vertices: the array length divided by <see cref="Stride"/>.</summary>
    public int Count => Array.Length / Stride;

    /// <summary>The usage hint of the buffer (default <see cref="BufferUsage.StaticDraw"/>).</summary>
    public BufferUsage Usage { get; set; } = BufferUsage.StaticDraw;

    /// <summary>The ranges (in array elements) that should be uploaded on the next update. Empty means the whole buffer.</summary>
    public List<(int Start, int Count)> UpdateRanges => _updateRanges ??= [];

    /// <summary>A version number, incremented every time <see cref="NeedsUpdate"/> is set to <see langword="true"/>.</summary>
    public int Version { get; private set; }

    /// <summary>Setting this to <see langword="true"/> increments <see cref="Version"/>.</summary>
    public bool NeedsUpdate
    {
        set
        {
            if (value)
            {
                Version++;
            }
        }
    }

    /// <summary>The UUID of the buffer (generated on first access; setup-time, allocates).</summary>
    public string Uuid
    {
        get => _uuid ??= MathUtils.GenerateUUID();
        set => _uuid = value;
    }

    /// <summary>Sets <see cref="Usage"/>.</summary>
    public InterleavedBuffer SetUsage(BufferUsage value)
    {
        Usage = value;
        return this;
    }

    /// <summary>Adds a range of data (in array elements) to upload on the next update.</summary>
    public void AddUpdateRange(int start, int count) => UpdateRanges.Add((start, count));

    /// <summary>Clears the update ranges.</summary>
    public void ClearUpdateRanges() => UpdateRanges.Clear();

    /// <summary>Copies a new copy of the array, the stride and the usage from <paramref name="source"/>.</summary>
    public InterleavedBuffer Copy(InterleavedBuffer source)
    {
        ArgumentNullException.ThrowIfNull(source);
        Array = (float[])source.Array.Clone();
        Stride = source.Stride;
        Usage = source.Usage;
        return this;
    }

    /// <summary>Copies vertex <paramref name="index2"/> of <paramref name="interleavedBuffer"/> into vertex <paramref name="index1"/> of this buffer.</summary>
    public InterleavedBuffer CopyAt(int index1, InterleavedBuffer interleavedBuffer, int index2)
    {
        ArgumentNullException.ThrowIfNull(interleavedBuffer);
        index1 *= Stride;
        index2 *= interleavedBuffer.Stride;
        for (int i = 0; i < Stride; i++)
        {
            Array[index1 + i] = interleavedBuffer.Array[index2 + i];
        }

        return this;
    }

    /// <summary>Copies <paramref name="value"/> into the array, starting at <paramref name="offset"/>.</summary>
    public InterleavedBuffer Set(ReadOnlySpan<float> value, int offset = 0)
    {
        value.CopyTo(Array.AsSpan(offset));
        return this;
    }

    /// <summary>Returns a new buffer with a copy of the array, the same stride and usage (setup-time, allocates).</summary>
    public InterleavedBuffer Clone() => new InterleavedBuffer((float[])Array.Clone(), Stride).SetUsage(Usage);
}
