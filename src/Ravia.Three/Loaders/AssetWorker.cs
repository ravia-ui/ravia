using System.Buffers;
using System.Runtime.InteropServices;
using System.Text;
using Ravia.Three.Interop;

namespace Ravia.Three.Loaders;

/// <summary>One fixed ingress slab per active worker. No pins survive the scalar call.</summary>
internal sealed unsafe class AssetBuffer : MemoryManager<byte>
{
    private byte* _data;
    internal int Length { get; }

    internal AssetBuffer(int length)
    {
        Length = length;
        _data = (byte*)NativeMemory.Alloc((nuint)length);
    }

    public override Span<byte> GetSpan()
    {
        ObjectDisposedException.ThrowIf(_data == null, this);
        return new Span<byte>(_data, Length);
    }

    public override MemoryHandle Pin(int elementIndex = 0)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan((uint)elementIndex, (uint)Length);
        ObjectDisposedException.ThrowIf(_data == null, this);
        return new MemoryHandle(_data + elementIndex);
    }

    public override void Unpin() { }

    protected override void Dispose(bool disposing)
    {
        NativeMemory.Free(_data);
        _data = null;
    }
}

internal sealed class AssetFailure(int status, string diagnostic) : Exception(diagnostic)
{
    internal int Status { get; } = status;

    /// <summary>A Limit only because other work holds the memory now: the same request can succeed later.</summary>
    internal bool Transient { get; private init; }

    /// <summary>
    /// Not <see langword="null"/>: other work takes the room now, and the same request can succeed once
    /// <see cref="DecodeScheduler.HasRoom"/> is true for this many bytes of pixels.
    /// </summary>
    internal long? Awaits { get; init; }

    /// <summary>
    /// An admission refusal (status 5) of <paramref name="bytes"/> from a partition of <paramref name="limit"/> bytes:
    /// transient unless the request is larger than the whole partition.
    /// </summary>
    internal static AssetFailure Refused(long bytes, long limit, bool awaitRoom = false) =>
        new(5, string.Empty) { Transient = bytes <= limit, Awaits = awaitRoom && bytes <= limit && !GltfImageStorage.Current.Faulted ? 0 : null };
}

/// <summary>Owns the sole native job until cancellation registrations and synchronous calls drain.</summary>
internal sealed class AssetWorker : IDisposable
{
    internal static readonly SemaphoreSlim Worker = new(1, 1);
    internal static readonly SemaphoreSlim Requests = new(5, 5);
    internal static readonly F3Admission.Partition Transient = new(32, 128);

    internal static void ReserveTransient(long bytes)
    {
        if (!Transient.TryReserve(bytes)) throw AssetFailure.Refused(bytes, Transient.Limit, awaitRoom: true);
        if (F3Admission.Assets.TryReserve(bytes)) return;
        Transient.Release(bytes);
        if (Transient.Used == 0) DecodeScheduler.SignalRoom();
        throw AssetFailure.Refused(bytes, F3Admission.Assets.Limit);
    }

    internal static void ReleaseTransient(long bytes)
    {
        F3Admission.Assets.Release(bytes);
        Transient.Release(bytes);
        if (bytes != 0 && Transient.Used == 0) DecodeScheduler.SignalRoom();
    }

    internal static readonly F3Admission.Partition Retained = new(32, 128);
    private readonly CancellationTokenRegistration _registration;
    private readonly CancellationToken _token;
    private ulong _handle;
    private long _transient;
    internal AssetBuffer Buffer { get; }

    internal AssetWorker(CancellationToken token)
    {
        _token = token;
        // The parser requires its entire platform grant. Only the subsequent
        // image phase may use remaining headroom alongside staged handles.
        _transient = Transient.Limit;
        ReserveTransient(_transient);
        int capacity = checked((int)(_transient / 4));
        try
        {
            Buffer = new AssetBuffer(capacity);
            int status = ThreeNative.AssetStep(1, 1, 0, WebGPURenderer.IsMobilePlatform ? 0u : 1u,
                0, (ulong)(_transient - capacity * 2L), out _handle);
            if (status != 0) throw new AssetFailure(status, string.Empty);
            _registration = token.UnsafeRegister(static value => ((AssetWorker)value!).Cancel(), this);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Cancel() => ThreeNative.AssetStep(1, 8, _handle, 0, 0, 0, out _);

    internal int Call(uint operation, int index = 0, Span<byte> bytes = default) =>
        Call(operation, checked((uint)index), bytes);

    /// <summary>Runs <paramref name="operation"/> with a raw 32-bit index (op 10's capability mask uses bit 31).</summary>
    internal unsafe int Call(uint operation, uint index, Span<byte> bytes)
    {
        _token.ThrowIfCancellationRequested();
        fixed (byte* pointer = bytes)
        {
            int status = ThreeNative.AssetStep(1, operation, _handle, index,
                (ulong)pointer, (ulong)bytes.Length, out ulong value);
            if (status == 0) return checked((int)value);
            _token.ThrowIfCancellationRequested();
            string diagnostic = string.Empty;
            if (ThreeNative.AssetStep(1, 12, _handle, 0, 0, 0, out ulong size) == 0 && size is > 0 and <= 1024)
            {
                Span<byte> error = stackalloc byte[(int)size];
                fixed (byte* ptr = error)
                {
                    if (ThreeNative.AssetStep(1, 12, _handle, 0, (ulong)ptr, size, out _) == 0)
                        diagnostic = Encoding.UTF8.GetString(error);
                }
            }

            throw new AssetFailure(status, diagnostic);
        }
    }

    internal void Seal()
    {
        int committed = Call(13);
        long unused = _transient - 2L * Buffer.Length - committed;
        if (committed < 65536 || unused < 0) throw new AssetFailure(5, string.Empty);
        ReleaseTransient(unused);
        _transient -= unused;
    }

    internal string Dependency(int index)
    {
        int length = Call(3, index);
        if (length > Buffer.Length / 2) throw new AssetFailure(5, string.Empty);
        var bytes = Buffer.GetSpan()[..length];
        Call(3, index, bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    public void Dispose()
    {
        _registration.Dispose();
        if (_handle != 0) ThreeNative.AssetStep(1, 9, _handle, 0, 0, 0, out _);
        ((IDisposable?)Buffer)?.Dispose();
        ReleaseTransient(Interlocked.Exchange(ref _transient, 0));
        _handle = 0;
    }
}
