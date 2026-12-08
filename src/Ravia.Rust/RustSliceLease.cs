namespace Ravia.Rust;

/// <summary>
/// Zero-GC scoped lease over an unmanaged byte slice allocated by Rust and released deterministically
/// via a C-ABI release function pointer on <see cref="Dispose"/>.
/// </summary>
public unsafe ref struct RustSliceLease
{
    private byte* _ptr;
    private nuint _length;
    private delegate*<byte*, nuint, void> _managedRelease;
    private delegate* unmanaged[Cdecl]<byte*, nuint, void> _unmanagedRelease;

    /// <summary>
    /// Initializes a zero-GC lease released via a managed function pointer (such as <c>&amp;NativeMethods.free_bytes</c>).
    /// </summary>
    /// <param name="ptr">Pointer to the native byte slice, or <see langword="null"/> when <paramref name="length"/> is 0.</param>
    /// <param name="length">Length of the slice in bytes.</param>
    /// <param name="release">Release function pointer invoked once on <see cref="Dispose"/> when <paramref name="ptr"/> is non-null.</param>
    public RustSliceLease(byte* ptr, nuint length, delegate*<byte*, nuint, void> release)
    {
        if (ptr == null && length > 0)
        {
            throw new ArgumentNullException(nameof(ptr), "Non-empty native slice pointer cannot be null.");
        }

        _ptr = ptr;
        _length = length;
        _managedRelease = release;
        _unmanagedRelease = null;
    }

    private RustSliceLease(
        byte* ptr,
        nuint length,
        delegate*<byte*, nuint, void> managedRelease,
        delegate* unmanaged[Cdecl]<byte*, nuint, void> unmanagedRelease)
    {
        if (ptr == null && length > 0)
        {
            throw new ArgumentNullException(nameof(ptr), "Non-empty native slice pointer cannot be null.");
        }

        _ptr = ptr;
        _length = length;
        _managedRelease = managedRelease;
        _unmanagedRelease = unmanagedRelease;
    }

    /// <summary>
    /// Creates a zero-GC lease released via a raw <c>cdecl</c> unmanaged function pointer
    /// (for example from <c>[UnmanagedCallersOnly]</c> or <c>NativeLibrary.GetExport</c>).
    /// </summary>
    /// <param name="ptr">Pointer to the native byte slice, or <see langword="null"/> when <paramref name="length"/> is 0.</param>
    /// <param name="length">Length of the slice in bytes.</param>
    /// <param name="release">Unmanaged <c>cdecl</c> release function pointer invoked once on <see cref="Dispose"/> when <paramref name="ptr"/> is non-null.</param>
    /// <returns>A new zero-GC <see cref="RustSliceLease"/>.</returns>
    public static RustSliceLease FromUnmanaged(byte* ptr, nuint length, delegate* unmanaged[Cdecl]<byte*, nuint, void> release)
        => new(ptr, length, null, release);

    /// <summary>Gets the native length of the leased buffer in bytes.</summary>
    public readonly nuint NativeLength => _length;

    /// <summary>Gets the length as a 32-bit signed integer, throwing <see cref="OverflowException"/> if greater than <see cref="int.MaxValue"/>.</summary>
    public readonly int Length
    {
        get
        {
            if (_length > (nuint)int.MaxValue)
            {
                throw new OverflowException($"Native slice length {_length} exceeds int.MaxValue.");
            }

            return (int)_length;
        }
    }

    /// <summary>Gets a value indicating whether the leased slice has zero length.</summary>
    public readonly bool IsEmpty => _length == 0;

    /// <summary>Gets a value indicating whether this lease has already been disposed.</summary>
    public readonly bool IsDisposed => _ptr == null && _length == 0 && _managedRelease == null && _unmanagedRelease == null;

    /// <summary>Gets a read-only zero-copy span over the native bytes.</summary>
    public readonly ReadOnlySpan<byte> Span => _length == 0 ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(_ptr, Length);

    /// <summary>Gets a writable zero-copy span over the native bytes.</summary>
    public readonly Span<byte> WritableSpan => _length == 0 ? Span<byte>.Empty : new Span<byte>(_ptr, Length);

    /// <summary>
    /// Deterministically releases the underlying Rust allocation exactly once. Safe to call multiple times.
    /// </summary>
    public void Dispose()
    {
        byte* ptr = _ptr;
        nuint length = _length;
        delegate*<byte*, nuint, void> managedRelease = _managedRelease;
        delegate* unmanaged[Cdecl]<byte*, nuint, void> unmanagedRelease = _unmanagedRelease;

        _ptr = null;
        _length = 0;
        _managedRelease = null;
        _unmanagedRelease = null;

        if (ptr == null)
        {
            return;
        }

        if (managedRelease != null)
        {
            managedRelease(ptr, length);
        }
        else if (unmanagedRelease != null)
        {
            unmanagedRelease(ptr, length);
        }
    }
}
