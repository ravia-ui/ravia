using System.Runtime.InteropServices;

namespace Ravia.Three.Loaders;

/// <summary>
/// The CPU bytes of one compressed level chain in unmanaged memory (plan iPhone memory delta, F3). A chain is needed only
/// until its upload, so <see cref="SafeHandle.Dispose()"/> returns the memory at once; a managed array of this size would
/// stay on the large object heap until the next full collection. A submit borrows it with
/// <see cref="SafeHandle.DangerousAddRef"/>. The admission charge is the chain's, not this handle's.
/// </summary>
internal sealed unsafe class ChainBytes : SafeHandle
{
    private static long s_live;
    private static long s_peak;

    internal ChainBytes(int length)
        : base(0, ownsHandle: true)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(length);
        SetHandle((nint)NativeMemory.Alloc((nuint)length));
        Length = length;
        long live = Interlocked.Add(ref s_live, length);
        long peak = Volatile.Read(ref s_peak);
        while (live > peak && Interlocked.CompareExchange(ref s_peak, live, peak) is var seen && seen != peak) peak = seen;
    }

    /// <summary>Size in bytes.</summary>
    internal int Length { get; }

    /// <summary>Bytes allocated by every live chain of the process.</summary>
    internal static long Live => Volatile.Read(ref s_live);

    /// <summary>The largest <see cref="Live"/> since <see cref="ResetPeak"/>.</summary>
    internal static long Peak => Volatile.Read(ref s_peak);

    /// <inheritdoc/>
    public override bool IsInvalid => handle == 0;

    /// <summary>
    /// The bytes. Only for the owner of an undisposed handle: this throws once the handle is disposed, even while a
    /// <see cref="SafeHandle.DangerousAddRef"/> borrow still keeps the memory (a borrower uses
    /// <see cref="SafeHandle.DangerousGetHandle"/>), and the span itself does not keep the memory alive.
    /// </summary>
    internal Span<byte> Span
    {
        get
        {
            ObjectDisposedException.ThrowIf(IsClosed, this);
            return new Span<byte>((void*)handle, Length);
        }
    }

    /// <summary>Copies the bytes (tests).</summary>
    internal byte[] ToArray() => Span.ToArray();

    /// <summary>Starts a new <see cref="Peak"/> measurement.</summary>
    internal static void ResetPeak() => Volatile.Write(ref s_peak, Live);

    /// <inheritdoc/>
    protected override bool ReleaseHandle()
    {
        NativeMemory.Free((void*)handle);
        Interlocked.Add(ref s_live, -Length);
        return true;
    }
}
