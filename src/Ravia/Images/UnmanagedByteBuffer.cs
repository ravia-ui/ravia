using System.Runtime.InteropServices;

namespace Ravia;

/// <summary>
/// Owned unmanaged byte buffer backed by <see cref="NativeMemory"/> for zero-LOH image fetching
/// and decoding. Safe against accidental double-free via atomic pointer exchange.
/// </summary>
public sealed unsafe class UnmanagedByteBuffer : IDisposable
{
    private nint _ptr;
    private int _capacity;
    private int _length;

    /// <summary>Allocates an unmanaged buffer with <paramref name="initialCapacity"/> bytes.</summary>
    public UnmanagedByteBuffer(int initialCapacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialCapacity);
        if (initialCapacity > 0)
        {
            _ptr = (nint)NativeMemory.Alloc((nuint)initialCapacity);
            _capacity = initialCapacity;
        }
    }

    /// <summary>Number of valid bytes currently written to this buffer.</summary>
    public int Length => _length;

    /// <summary>Allocated capacity in bytes.</summary>
    public int Capacity => _capacity;

    /// <summary>Raw pointer to unmanaged memory (valid until <see cref="Dispose"/>).</summary>
    public byte* Pointer => (byte*)Volatile.Read(ref _ptr);

    /// <summary>Read-only span over the populated bytes.</summary>
    public ReadOnlySpan<byte> WrittenSpan
    {
        get
        {
            nint ptr = Volatile.Read(ref _ptr);
            return ptr == 0 || _length == 0 ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>((byte*)ptr, _length);
        }
    }

    /// <summary>Writable span over the full allocated capacity for direct I/O reads.</summary>
    public Span<byte> GetWritableSpan(int requiredCapacity)
    {
        EnsureCapacity(requiredCapacity);
        return new Span<byte>((byte*)_ptr, _capacity);
    }

    /// <summary>Sets <see cref="Length"/> after writing directly into <see cref="GetWritableSpan"/>.</summary>
    public void SetLength(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(length, _capacity);
        _length = length;
    }

    /// <summary>Appends <paramref name="chunk"/> into unmanaged memory, rejecting payloads exceeding <paramref name="maxBytes"/>.</summary>
    /// <returns><c>true</c> if appended; <c>false</c> if appending would exceed <paramref name="maxBytes"/>.</returns>
    public bool TryAppend(ReadOnlySpan<byte> chunk, int maxBytes)
    {
        if (chunk.IsEmpty)
        {
            return true;
        }

        if (_length > maxBytes - chunk.Length)
        {
            return false;
        }

        int newLen = _length + chunk.Length;
        if (newLen > _capacity)
        {
            int nextCap = _capacity == 0 ? Math.Max(16 * 1024, newLen) : _capacity;
            while (nextCap < newLen)
            {
                int doubled = nextCap > (maxBytes / 2) ? maxBytes : nextCap * 2;
                nextCap = Math.Max(doubled, newLen);
            }

            nextCap = Math.Min(nextCap, maxBytes);
            EnsureCapacity(nextCap);
        }

        chunk.CopyTo(new Span<byte>((byte*)_ptr + _length, _capacity - _length));
        _length = newLen;
        return true;
    }

    private void EnsureCapacity(int requiredCapacity)
    {
        if (requiredCapacity <= _capacity)
        {
            return;
        }

        byte* current = (byte*)Volatile.Read(ref _ptr);
        byte* resized = current == null
            ? (byte*)NativeMemory.Alloc((nuint)requiredCapacity)
            : (byte*)NativeMemory.Realloc(current, (nuint)requiredCapacity);
        Volatile.Write(ref _ptr, (nint)resized);
        _capacity = requiredCapacity;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        ReleaseMemory();
        GC.SuppressFinalize(this);
    }

    /// <summary>Releases unmanaged memory if caller forgot to dispose.</summary>
    ~UnmanagedByteBuffer()
    {
        ReleaseMemory();
    }

    private void ReleaseMemory()
    {
        nint ptr = Interlocked.Exchange(ref _ptr, 0);
        if (ptr != 0)
        {
            NativeMemory.Free((void*)ptr);
            _capacity = 0;
            _length = 0;
        }
    }
}
