// Ravia shape (plan m10c F3a-3 K8/K12/Q7): how a KTX2 chain whose CPU bytes were freed after upload comes back. A
// re-open reads the same source again and must return the same file (length and hash) in the chain's current
// format; a retarget (Basis Universal only) transcodes the same file for another device mask. Both run on the asset
// worker and deliver on the loader's owner thread; a closed chain returns the charge on delivery.
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Re-open and retarget over a source that can be read again (a file recipe or a glTF image).</summary>
internal abstract class Ktx2Origin(KTX2Loader loader) : CompressedOrigin
{
    private int _length;
    private long _hash;

    private protected KTX2Loader Loader { get; } = loader;

    /// <summary>Records the identity of the first read (a later read must match it).</summary>
    internal void Bind(Ktx2Result result)
    {
        _length = result.FileLength;
        _hash = result.Hash;
    }

    /// <summary>Ends re-reads of a source that holds a lease (a document); a recipe holds none.</summary>
    internal virtual void Close()
    {
    }

    /// <summary>Reads and converts the source on the asset worker for <paramref name="mask"/>.</summary>
    private protected abstract Task<Ktx2Result> ReadAsync(uint mask, CancellationToken token);

    internal override void Reopen(CompressedChain chain) => _ = ReopenAsync(chain);

    internal override void Retarget(CompressedChain chain, uint mask) => _ = RetargetAsync(chain, mask);

    private async Task ReopenAsync(CompressedChain chain)
    {
        Ktx2Result? result = null;
        bool retry = false;
        // The format asked for (owner thread): a retarget may change the chain's format before this read returns, and
        // the owner-thread delivery then finds the bytes stale rather than wrong.
        uint format = chain.Format;
        try
        {
            CancellationToken token = Loader.Manager.Lifetime;
            // A Basis chain re-transcodes to its own current format, so the result compares equal.
            uint mask = chain.Transcoded
                ? Ktx2Job.AnyPrecompressed | ResourceTracker.CapabilityBit(format)
                : Ktx2Job.PreReady | Ktx2Job.AllFormats;
            result = await Task.Run(() => ReadAsync(mask, token), token).ConfigureAwait(false);
        }
        catch (AssetFailure error) when (error.Transient && !Loader.Manager.Lifetime.IsCancellationRequested)
        {
            // Other work holds the memory right now: the chain retries later. A Limit of the file itself (larger than a
            // whole partition, or than the job's fixed grant) would repeat for ever, so it fails below.
            retry = true;
        }
        catch (Exception)
        {
            // Missing, changed or cancelled: the texture keeps the default (FallbackReason ReopenFailed).
        }

        bool same = result is not null && result.FileLength == _length && result.Hash == _hash &&
            result.Format == format && result.Width == chain.Width && result.Height == chain.Height;
        if (!same) result?.Discard();
        new Delivery(chain, same ? result : null, format, retry, retarget: false).Post(Loader.Manager);
    }

    private async Task RetargetAsync(CompressedChain chain, uint mask)
    {
        Ktx2Result? result = null;
        bool retry = false;
        try
        {
            CancellationToken token = Loader.Manager.Lifetime;
            result = await Task.Run(() => ReadAsync(Ktx2Job.AnyPrecompressed | (mask & Ktx2Job.AllFormats), token), token)
                .ConfigureAwait(false);
        }
        catch (AssetFailure error) when (error.Transient && !Loader.Manager.Lifetime.IsCancellationRequested)
        {
            // As for a re-open: other work holds the memory right now.
            retry = true;
        }
        catch (Exception)
        {
            // Missing, changed or cancelled: the chain keeps its current format.
        }

        bool same = result is not null && result.Transcoded && result.FileLength == _length && result.Hash == _hash &&
            result.Width == chain.Width && result.Height == chain.Height;
        if (!same) result?.Discard();
        new Delivery(chain, same ? result : null, 0, retry, retarget: true).Post(Loader.Manager);
    }

    /// <summary>
    /// One result on its way to the owner thread. A dispatcher may accept the action and never run it (it stops with
    /// actions still queued), so the end of the manager's lifetime also settles the delivery: whichever comes first takes
    /// the result, and an undelivered one frees its bytes and returns its charge.
    /// </summary>
    private sealed class Delivery(CompressedChain chain, Ktx2Result? result, uint format, bool retry, bool retarget)
    {
        private int _taken;
        private CancellationTokenRegistration _shutdown;

        internal void Post(LoadingManager manager)
        {
            _shutdown = manager.Lifetime.UnsafeRegister(static state => ((Delivery)state!).Abandon(), this);
            if (!manager.Post(Run)) Abandon();
        }

        private bool Take() => Interlocked.Exchange(ref _taken, 1) == 0;

        private void Run()
        {
            if (!Take()) return;
            _ = _shutdown.Unregister();
            if (retry && retarget) chain.RetargetDeferred();
            else if (retry) chain.Deferred();
            else if (retarget) DeliverRetarget(chain, result);
            else Deliver(chain, result, format);
        }

        private void Abandon()
        {
            if (!Take()) return;
            result?.Discard();
            if (retarget) chain.RetargetFailed(ownerThread: false);
            else chain.Failed(ownerThread: false, format);
        }
    }

    private static void DeliverRetarget(CompressedChain chain, Ktx2Result? result)
    {
        if (result is null) chain.RetargetFailed();
        else chain.Retarget(result.Format, result.Levels, result.Chain, result.Chain.Length);
    }

    /// <summary>Delivers a re-open that was asked for in <paramref name="format"/>.</summary>
    private static void Deliver(CompressedChain chain, Ktx2Result? result, uint format)
    {
        if (format != chain.Format)
        {
            // A retarget delivered first: these bytes (or this failure) are about the old format, so the chain is
            // re-opened again when a frame needs it.
            result?.Discard();
            chain.Stale();
        }
        else if (result is null) chain.Failed(ownerThread: true, format);
        else chain.Supply(result.Chain, result.Chain.Length);
    }
}

/// <summary>
/// A KHR_texture_basisu image of a glTF asset with a re-openable source (plan F3a-3 K12): the image's byte range of
/// the sidecar file, the sidecar buffer or the GLB's BIN chunk is read again through the model's transport. Only that
/// range is read (a ranged request over HTTP), so a purge never reads the whole model once per image. The bytes must
/// match the first read (length and hash) or the re-open fails closed; a sidecar KTX2 file must also keep its length.
/// </summary>
internal sealed class GltfKtx2Recipe(
    KTX2Loader loader, GltfTransport transport, ModelAddress address, Ktx2RecipeKind kind, int offset, int length) : Ktx2Origin(loader)
{
    // Start of the GLB's BIN chunk data in the file, found by the first re-open (the slice hash still guards it).
    private long _binStart = -1;

    private protected override async Task<Ktx2Result> ReadAsync(uint mask, CancellationToken token)
    {
        await AssetWorker.Worker.WaitAsync(token).ConfigureAwait(false);
        try
        {
            using var worker = new AssetWorker(token);
            if (offset < 0 || length <= 0) throw new AssetFailure(3, string.Empty);
            long start = offset;
            if (kind == Ktx2RecipeKind.Glb)
            {
                if (_binStart < 0) _binStart = await BinStartAsync(worker.Buffer, token).ConfigureAwait(false);
                start += _binStart;
            }

            await transport.ReadRangeAsync(address, worker.Buffer, start, length, kind == Ktx2RecipeKind.File, token)
                .ConfigureAwait(false);
            return Ktx2Job.Run(worker, length, mask);
        }
        finally
        {
            AssetWorker.Worker.Release();
        }
    }

    /// <summary>Reads the GLB header and the BIN chunk header; returns where the BIN data starts.</summary>
    private async Task<long> BinStartAsync(AssetBuffer buffer, CancellationToken token)
    {
        await transport.ReadRangeAsync(address, buffer, 0, 20, false, token).ConfigureAwait(false);
        long chunk = Header(buffer.GetSpan()[..20]);
        if (chunk < 0) throw new AssetFailure(3, string.Empty);
        await transport.ReadRangeAsync(address, buffer, chunk, 8, false, token).ConfigureAwait(false);
        var span = buffer.GetSpan();
        if (Word(span, 4) != Binary || (long)offset + length > Word(span, 0)) throw new AssetFailure(3, string.Empty);
        return chunk + 8;
    }

    private const uint Magic = 0x46546C67, Json = 0x4E4F534A, Binary = 0x004E4942;

    /// <summary>Offset of the BIN chunk header after a GLB's 20-byte header and JSON chunk header, or -1.</summary>
    internal static long Header(ReadOnlySpan<byte> header) =>
        header.Length < 20 || Word(header, 0) != Magic || Word(header, 4) != 2 || Word(header, 16) != Json
            ? -1
            : 20L + Word(header, 12);

    private static uint Word(ReadOnlySpan<byte> file, int at) =>
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32LittleEndian(file[at..]);
}

/// <summary>Where a <see cref="GltfKtx2Recipe"/> finds its image.</summary>
internal enum Ktx2RecipeKind
{
    /// <summary>A sidecar KTX2 file: the whole file is the image.</summary>
    File,

    /// <summary>A byte range of a sidecar buffer file.</summary>
    Buffer,

    /// <summary>A byte range of the GLB's BIN chunk.</summary>
    Glb,
}

/// <summary>
/// A KHR_texture_basisu image of a glTF asset whose bytes only the document holds (a data URI or a meshopt view): re-read from the asset's document, which the resource set keeps alive
/// for its own life (no second copy of the file). <see cref="Close"/> runs before the document is released.
/// </summary>
internal sealed class GltfKtx2Origin(KTX2Loader loader, GltfDocument document, ReadOnlyMemory<byte> file) : Ktx2Origin(loader)
{
    private readonly Lock _gate = new();
    private GltfDocument? _document = document.Share();

    /// <summary>Ends re-reads: the document lease is released once no read holds it.</summary>
    internal override void Close()
    {
        GltfDocument? document;
        lock (_gate)
        {
            document = _document;
            _document = null;
        }

        document?.Dispose();
    }

    private protected override async Task<Ktx2Result> ReadAsync(uint mask, CancellationToken token)
    {
        GltfDocument lease;
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_document is null, this);
            lease = _document.Share();
        }

        using (lease)
        {
            await AssetWorker.Worker.WaitAsync(token).ConfigureAwait(false);
            try
            {
                using var worker = new AssetWorker(token);
                if (file.Length > worker.Buffer.Length) throw new AssetFailure(5, string.Empty);
                file.Span.CopyTo(worker.Buffer.GetSpan());
                return Ktx2Job.Run(worker, file.Length, mask);
            }
            finally
            {
                AssetWorker.Worker.Release();
            }
        }
    }
}
