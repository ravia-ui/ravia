using System.Buffers.Binary;
using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three.Addons.Loaders;

/// <summary>Runs asset operation 10 (plan m10c F3a-3 K4) on a reserved native job and copies the repacked chain.</summary>
internal static class Ktx2Job
{
    /// <summary>Bit 31 of the mask: validate and repack without a device decision (plan K8).</summary>
    internal const uint PreReady = 1u << 31;

    /// <summary>
    /// Bit 30 of the mask: accept a precompressed file whatever bits 0–3 say (the renderer decides at submit); the bits
    /// still choose the Basis Universal transcode target (plan F3a-3 3b).
    /// </summary>
    internal const uint AnyPrecompressed = 1u << 30;

    /// <summary>Every precompressed format bit (ASTC 4×4, BC7, ETC2 RGBA8, RGBA8).</summary>
    internal const uint AllFormats = 0xF;

    /// <summary>
    /// Validates the <paramref name="length"/> KTX2 bytes at the start of the worker buffer against
    /// <paramref name="mask"/> and returns the chain, charged to the retained and asset partitions. The caller holds
    /// <see cref="AssetWorker.Worker"/> and owns the worker.
    /// </summary>
    /// <exception cref="AssetFailure">The native status (3 malformed, 4 unsupported, 5 limit, 6 cancelled).</exception>
    internal static Ktx2Result Run(AssetWorker worker, int length, uint mask)
    {
        Span<byte> file = worker.Buffer.GetSpan()[..length];
        if (length < 80) throw new AssetFailure(3, string.Empty);
        uint w = BinaryPrimitives.ReadUInt32LittleEndian(file[20..]), h = BinaryPrimitives.ReadUInt32LittleEndian(file[24..]);
        if (w > int.MaxValue || h > int.MaxValue) throw new AssetFailure(3, string.Empty);
        int width = (int)w, height = (int)h;
        long hash = Hash(file);
        uint packed = (uint)worker.Call(ThreeNative.Ktx2, mask, file);
        worker.Seal();
        if (worker.Call(6) != 1) throw new AssetFailure(3, string.Empty);
        int bytes = worker.Call(7, 0);
        if (bytes <= 0) throw new AssetFailure(3, string.Empty);
        GltfResourceSet.Acquire(bytes);
        ChainBytes? chain = null;
        bool copied = false;
        try
        {
            chain = new ChainBytes(bytes);
            copied = worker.Call(7, 0, chain.Span) == bytes;
        }
        finally
        {
            // A cancelled or short copy returns the reservation (the chain owns it only once returned).
            if (!copied)
            {
                chain?.Dispose();
                GltfResourceSet.Return(bytes);
            }
        }

        return !copied
            ? throw new AssetFailure(3, string.Empty)
            : new Ktx2Result(packed & 0xFF, (packed & 0x100) != 0, width, height, (int)((packed >> 16) & 0xFF),
                chain!, length, hash)
            { Transcoded = (packed & 0x200) != 0, PreReady = (mask & PreReady) != 0 };
    }

    /// <summary>FNV-1a 64 of the file (plan K12 recipe identity: a re-opened source must hash the same).</summary>
    internal static long Hash(ReadOnlySpan<byte> bytes)
    {
        ulong hash = 14695981039346656037;
        foreach (byte b in bytes) hash = (hash ^ b) * 1099511628211;
        return unchecked((long)hash);
    }
}

/// <summary>A validated, repacked KTX2 chain whose <see cref="Chain"/> bytes are charged (see <see cref="Ktx2Job.Run"/>).</summary>
internal sealed record Ktx2Result(uint Format, bool Srgb, int Width, int Height, int Levels, ChainBytes Chain, int FileLength, long Hash)
{
    /// <summary>The chain was transcoded from Basis Universal: its format follows the mask, not the file.</summary>
    internal bool Transcoded { get; init; }

    /// <summary>The mask had <see cref="Ktx2Job.PreReady"/> (a Basis chain is then RGBA8 until the device is known).</summary>
    internal bool PreReady { get; init; }

    /// <summary>Frees a chain nobody takes and returns its charge.</summary>
    internal void Discard()
    {
        Chain.Dispose();
        GltfResourceSet.Return(Chain.Length);
    }

    /// <summary>Wraps the result as a chain whose charge it owns.</summary>
    internal CompressedChain ToChain(CompressedOrigin? origin)
    {
        var chain = new CompressedChain(Format, Srgb, Width, Height, Levels, origin)
        {
            ContentHash = Hash,
            Transcoded = Transcoded,
            FileLevels = Format == ThreeAbi.TexRgba8 ? 1 : Levels,
            UpgradePending = Transcoded && PreReady && origin is not null,
        };
        chain.Supply(Chain, Chain.Length);
        return chain;
    }
}
