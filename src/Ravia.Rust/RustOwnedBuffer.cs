using System.Buffers;
using System.Runtime.InteropServices;

namespace Ravia.Rust;

/// <summary>
/// Thread-safe, atomic reference-counted owner of an unmanaged Rust byte buffer implementing
/// <see cref="MemoryManager{T}"/> for zero-LOH-copy <see cref="ReadOnlyMemory{T}"/> exposure across async boundaries.
/// </summary>
public sealed unsafe class RustOwnedBuffer : MemoryManager<byte>
{
    private const int DisposedBit = unchecked((int)0x8000_0000);
    private const int PinCountMask = 0x7FFF_FFFF;

    private readonly NativeAllocationHandle _handle;
    private readonly int _length;
    // Bit 31: owner disposed flag; bits 0..30: active Pin() count.
    private int _state;
#if DEBUG
    internal Action? OnBeforeCompareExchange { get; set; }
#endif

    /// <summary>
    /// Initializes an owned native buffer released via a managed function pointer (such as <c>&amp;NativeMethods.free_bytes</c>).
    /// </summary>
    public RustOwnedBuffer(byte* ptr, nuint length, delegate*<byte*, nuint, void> release)
    {
        ValidateArgs(ptr, length);
        _length = (int)length;
        _handle = new NativeAllocationHandle(ptr, length, release, null);
    }

    private RustOwnedBuffer(
        byte* ptr,
        nuint length,
        delegate*<byte*, nuint, void> managedRelease,
        delegate* unmanaged[Cdecl]<byte*, nuint, void> unmanagedRelease)
    {
        ValidateArgs(ptr, length);
        _length = (int)length;
        _handle = new NativeAllocationHandle(ptr, length, managedRelease, unmanagedRelease);
    }

    /// <summary>
    /// Creates an owned native buffer released via a raw <c>cdecl</c> unmanaged function pointer
    /// (for example from <c>[UnmanagedCallersOnly]</c> or <c>NativeLibrary.GetExport</c>).
    /// </summary>
    /// <param name="ptr">Pointer to the native byte buffer, or <see langword="null"/> when <paramref name="length"/> is 0.</param>
    /// <param name="length">Length of the buffer in bytes.</param>
    /// <param name="release">Unmanaged <c>cdecl</c> release function pointer invoked when the last pin and owner release.</param>
    /// <returns>A new <see cref="RustOwnedBuffer"/> owner.</returns>
    public static RustOwnedBuffer FromUnmanaged(byte* ptr, nuint length, delegate* unmanaged[Cdecl]<byte*, nuint, void> release)
        => new(ptr, length, null, release);

    /// <summary>Gets the buffer length in bytes.</summary>
    public int Length => _length;

    /// <summary>Gets a value indicating whether owner disposal has been initiated.</summary>
    public bool IsDisposed => (Volatile.Read(ref _state) & DisposedBit) != 0;

    /// <summary>Gets a zero-copy read-only span over the native bytes.</summary>
    public ReadOnlySpan<byte> AsSpan()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return _length == 0 ? ReadOnlySpan<byte>.Empty : new ReadOnlySpan<byte>(_handle.Pointer, _length);
    }

    /// <summary>Gets a zero-copy read-only memory view over the native bytes.</summary>
    public ReadOnlyMemory<byte> AsMemory()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return Memory;
    }

    /// <summary>Gets an explicit zero-copy writable span over the native bytes.</summary>
    public Span<byte> AsWritableSpan() => GetSpan();

    /// <summary>Gets an explicit zero-copy writable memory view over the native bytes.</summary>
    public Memory<byte> AsWritableMemory()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return Memory;
    }

    /// <inheritdoc />
    public override Span<byte> GetSpan()
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        return _length == 0 ? Span<byte>.Empty : new Span<byte>(_handle.Pointer, _length);
    }

    /// <inheritdoc />
    public override MemoryHandle Pin(int elementIndex = 0)
    {
        if ((uint)elementIndex > (uint)_length)
        {
            throw new ArgumentOutOfRangeException(nameof(elementIndex), elementIndex, "Pin index is outside buffer bounds.");
        }

        while (true)
        {
            int current = Volatile.Read(ref _state);
            if ((current & DisposedBit) != 0)
            {
                throw new ObjectDisposedException(nameof(RustOwnedBuffer));
            }

            int pins = current & PinCountMask;
            if (pins == PinCountMask)
            {
                throw new InvalidOperationException("RustOwnedBuffer active pin count overflow.");
            }

#if DEBUG
            OnBeforeCompareExchange?.Invoke();
#endif
            if (Interlocked.CompareExchange(ref _state, current + 1, current) == current)
            {
                byte* ptr = _handle.Pointer;
                void* pointer = ptr == null ? null : ptr + elementIndex;
                return new MemoryHandle(pointer, default, this);
            }
        }
    }

    /// <inheritdoc />
    public override void Unpin()
    {
        while (true)
        {
            int current = Volatile.Read(ref _state);
            int pins = current & PinCountMask;
            if (pins == 0)
            {
                throw new InvalidOperationException("Unpin called without a matching active Pin.");
            }

            int next = (current & DisposedBit) | (pins - 1);
#if DEBUG
            OnBeforeCompareExchange?.Invoke();
#endif
            if (Interlocked.CompareExchange(ref _state, next, current) == current)
            {
                if (next == DisposedBit)
                {
                    _handle.Dispose();
                }

                return;
            }
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        while (true)
        {
            int current = Volatile.Read(ref _state);
            if ((current & DisposedBit) != 0)
            {
                return;
            }

            int next = current | DisposedBit;
#if DEBUG
            OnBeforeCompareExchange?.Invoke();
#endif
            if (Interlocked.CompareExchange(ref _state, next, current) == current)
            {
                if ((current & PinCountMask) == 0)
                {
                    _handle.Dispose();
                }

                return;
            }
        }
    }

    private static void ValidateArgs(byte* ptr, nuint length)
    {
        if (ptr == null && length > 0)
        {
            throw new ArgumentNullException(nameof(ptr), "Non-empty native buffer pointer cannot be null.");
        }

        if (length > (nuint)int.MaxValue)
        {
            throw new ArgumentOutOfRangeException(nameof(length), length, "RustOwnedBuffer length exceeds int.MaxValue.");
        }
    }

    private sealed unsafe class NativeAllocationHandle : SafeHandle
    {
        private readonly nuint _nativeLength;
        private readonly delegate*<byte*, nuint, void> _managedRelease;
        private readonly delegate* unmanaged[Cdecl]<byte*, nuint, void> _unmanagedRelease;

        public NativeAllocationHandle(
            byte* ptr,
            nuint nativeLength,
            delegate*<byte*, nuint, void> managedRelease,
            delegate* unmanaged[Cdecl]<byte*, nuint, void> unmanagedRelease)
            : base(nint.Zero, ownsHandle: true)
        {
            SetHandle((nint)ptr);
            _nativeLength = nativeLength;
            _managedRelease = managedRelease;
            _unmanagedRelease = unmanagedRelease;
        }

        public byte* Pointer => (byte*)handle;

        public override bool IsInvalid => handle == nint.Zero;

        protected override bool ReleaseHandle()
        {
            byte* ptr = (byte*)handle;
            SetHandle(nint.Zero);
            if (ptr == null)
            {
                return true;
            }

            if (_managedRelease != null)
            {
                _managedRelease(ptr, _nativeLength);
            }
            else if (_unmanagedRelease != null)
            {
                _unmanagedRelease(ptr, _nativeLength);
            }

            return true;
        }
    }
}
