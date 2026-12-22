// Ravia shape (plan m10c F3a-3 K7/K8/K11/K12/K14/K15): texture records of precompressed chains. The chain is borrowed
// for the submit like a decoded image; a colour-space or sampler change is a state-only record (native re-views the
// resident texture); a chain the device cannot sample falls back to the default; a re-openable chain frees its CPU
// bytes once a renderer committed the upload and is re-opened when this renderer needs it again. A renderer re-opens
// one chain at a time (iPhone memory delta, F3), so a purge never holds the payload of every image together.
using Ravia.Three.Interop;
using Ravia.Three.Loaders;

namespace Ravia.Three;

internal sealed unsafe partial class ResourceTracker
{
    /// <summary>
    /// The capability mask used when the tracker has no renderer (tests): bits 0 ASTC 4×4, 1 BC7, 2 ETC2 RGBA8,
    /// 3 RGBA8.
    /// </summary>
    internal uint TestAssetMask { get; set; } = WebGPURenderer.AssetCapsRgba8;

    /// <summary>Re-open requests made by this tracker (tests).</summary>
    internal int CompressedReopens { get; private set; }

    // The chain this renderer re-opened last and has not uploaded yet, and whether another chain waits for it.
    private CompressedChain? _reopening;
    private bool _reopenHeld;

    // Whether the last committed frame left other chains waiting behind the re-open in flight, and when the first
    // deferred chain of this frame may ask again (0: none).
    private bool _reopenBehind;
    private long _reopenRetryAt;

    /// <summary>Whether <paramref name="chain"/> must wait: the bytes of another re-opened chain are on their way or not uploaded yet.</summary>
    private bool HoldReopen(CompressedChain chain)
    {
        if (_reopening is not { } current || ReferenceEquals(current, chain)) return false;
        if (!current.Reopening && current.Data is null) return false;
        _reopenHeld = true;
        return true;
    }

    /// <summary>
    /// After a commit: once the current re-open is over (uploaded, or delivered to a texture this scene no longer
    /// draws), asks for one more frame if another chain waited. While it is in flight its delivery asks for that frame.
    /// With nothing in flight, chains deferred by admission get one wake-up at the first retry time.
    /// </summary>
    private void ResumeReopens()
    {
        bool held = _reopenHeld;
        long retryAt = _reopenRetryAt;
        _reopenHeld = false;
        _reopenRetryAt = 0;
        Renderer?.ResumeReopenWake();
        _reopenBehind = held || retryAt != 0;
        if (_reopening is { Reopening: true }) return;
        _reopening = null;
        if (held) RequestRedraw();
        else if (retryAt != 0) Renderer?.ScheduleReopenWake(retryAt);
    }

    /// <summary>
    /// When to draw again after admission deferred the re-open in flight until <paramref name="retryAt"/>: a chain
    /// waiting behind it gets its turn after the shortest delay, however long this one backs off.
    /// </summary>
    internal long DeferredWakeAt(long retryAt) =>
        _reopenBehind ? Math.Min(retryAt, Environment.TickCount64 + CompressedChain.RetryDelayMs) : retryAt;

    private uint AssetMask => Renderer is { } r ? (r.DeviceReady ? r.AssetMask : uint.MaxValue) : TestAssetMask;

    /// <summary>Brings a texture of a compressed source up to date (see the file header). Allocation-free when resident.</summary>
    private void PrepareCompressed(TextureSlot slot, Texture texture, CompressedChain chain, DrawListWriter writer)
    {
        TextureSource source = texture.Source;
        if (!IsWrap(texture.WrapS) || !IsWrap(texture.WrapT) || !IsFilter(texture.MagFilter) || !IsFilter(texture.MinFilter) ||
            chain.Width > MaxTextureDimension || chain.Height > MaxTextureDimension)
        {
            if (slot.Resident) InvalidatePixels(slot, writer);
            RejectOnce(slot, texture, chain);
            return;
        }

        // A Basis chain transcoded before the device was ready is RGBA8: once the device is known, transcode it once
        // for the device's best format (plan K8). The RGBA8 chain keeps drawing meanwhile.
        if (Renderer is { DeviceReady: true, AssetCapsMismatch: false } ready)
        {
            // A device change (or another renderer) left a transcoded chain in a format this device cannot sample:
            // transcode it again, once per device mask (a failed retarget is not retried every frame).
            if (chain.Transcoded && !chain.Retargeting && chain.RetargetedFor != ready.AssetMask && chain.MayRetarget(ready.AssetMask) &&
                (ready.AssetMask & CapabilityBit(chain.Format)) == 0)
            {
                chain.UpgradePending = true;
            }

            if (chain.UpgradeWaitsUntil is not 0 and long upgradeAt)
            {
                _reopenRetryAt = _reopenRetryAt == 0 ? upgradeAt : Math.Min(_reopenRetryAt, upgradeAt);
            }
            else if (chain.UpgradePending)
            {
                uint shared = chain.RetargetMask(ready.AssetMask);
                chain.RequestUpgrade(ready, ready.AssetMask, BasisTarget(shared, chain), shared);
            }
        }

        // Before the device is ready the mask is unknown: the record is sent and native defers it (plan K8).
        uint bit = CapabilityBit(chain.Format);
        if ((AssetMask & bit) == 0)
        {
            if (slot.Resident) InvalidatePixels(slot, writer);
            // A failed source stays failed: a renderer that can sample the format would clear this and read it again.
            if (chain.Fallback != CompressedTextureFallback.ReopenFailed)
            {
                chain.Fallback = Renderer?.AssetCapsMismatch == true
                    ? CompressedTextureFallback.NativeMismatch : CompressedTextureFallback.UnsupportedFormat;
            }

            chain.AwaitRetarget(Renderer);
            // Never uploaded here: a re-openable chain frees its bytes (a device that can sample it re-opens them).
            if (chain.Origin is not null) chain.DropUnwanted(Renderer);
            return;
        }

        if (chain.Fallback is CompressedTextureFallback.UnsupportedFormat or CompressedTextureFallback.NativeMismatch)
        {
            chain.Fallback = CompressedTextureFallback.None;
        }

        bool generate = chain.Format == ThreeAbi.TexRgba8;
        uint colorSpace = texture.ColorSpace == ColorSpace.SRGB ? ThreeAbi.TexColorSpaceSrgb : ThreeAbi.TexColorSpaceLinear;
        var pixels = new TexturePixels(chain.Width, chain.Height, chain.Format, colorSpace, generate ? ThreeAbi.TexfGenerateMipmaps : 0);
        bool sameChain = slot.Resident && slot.SourceId == source.Id && slot.Generation == chain.Generation &&
            (generate ? slot.Pixels == pixels : slot.Pixels with { ColorSpace = colorSpace } == pixels);
        if (sameChain)
        {
            slot.AvailableFrame = Frame;
            if (texture.Version != slot.Version || slot.Pixels.ColorSpace != colorSpace)
            {
                WriteRecord(writer, slot, texture, pixels, 0, 0);
                AddStaged(new StagedTexture(slot, false, pixels, texture.Version, source, 0, false, null));
            }

            return;
        }

        if (TryShare(slot, texture, source, chain, pixels, writer)) return;
        ChainBytes? data = chain.Data;
        if (data is null)
        {
            if (slot.Resident && slot.SourceId != source.Id) InvalidatePixels(slot, writer);
            if (chain.WaitsUntil is not 0 and long retryAt)
            {
                _reopenRetryAt = _reopenRetryAt == 0 ? retryAt : Math.Min(_reopenRetryAt, retryAt);
                return;
            }

            if (HoldReopen(chain) || !chain.RequestReopen(Renderer)) return;
            CompressedReopens++;
            _reopening = chain;
            return;
        }

        long bytes = generate ? TextureBudget.BytesOf(chain.Width, chain.Height, 4, true) : data.Length;
        if (slot.OverBudget && slot.OverBudgetEpoch == TextureBudget.FreedEpoch && TextureBudget.RenderCounter < slot.RetryAt)
        {
            TexturesOverBudget = true;
            return;
        }

        HandOver(slot); // The textures sharing the old chain keep it until they are drawn.
        long previousBytes = slot.Bytes;
        bool previousCounted = slot.BytesCounted;
        if (!TextureBudget.TryReserve(this, slot, bytes, writer))
        {
            if (slot.Resident) InvalidatePixels(slot, writer);
            slot.OverBudget = true;
            slot.OverBudgetEpoch = TextureBudget.FreedEpoch;
            slot.RetryAt = TextureBudget.EarliestIdleRender();
            TexturesOverBudget = true;
            TextureBudget.Wait(this);
            return;
        }

        slot.AvailableFrame = Frame;
        bool borrowed = false;
        data.DangerousAddRef(ref borrowed);
        writer.AddDecodedRef(data);
        WriteRecord(writer, slot, texture, pixels, (ulong)data.DangerousGetHandle(), (ulong)data.Length);
        AddStaged(new StagedTexture(slot, true, pixels, texture.Version, source, previousBytes, previousCounted, null)
        {
            Generation = chain.Generation,
        });
    }

    /// <summary>Counts one C# error per (version, generation) of an invalid compressed texture.</summary>
    private void RejectOnce(TextureSlot slot, Texture texture, CompressedChain chain)
    {
        (int, int, int) stamp = (texture.Version, -2, chain.Generation);
        if (slot.Rejected == stamp) return;
        slot.Rejected = stamp;
        FrameErrors++;
    }

    /// <summary>
    /// The format native transcodes a Basis chain to for <paramref name="mask"/>: a mirror of
    /// <c>basis::Target::choose</c> and its chain format (pinned by <c>Ktx2BasisTests</c>). Bit 31 is pre-ready.
    /// </summary>
    internal static uint BasisTarget(uint mask, CompressedChain chain)
    {
        if ((mask & (1u << 31)) == 0 && chain.Width % 4 == 0 && chain.Height % 4 == 0)
        {
            if ((mask & 1) != 0) return ThreeAbi.TexAstc4x4;
            if ((mask & 2) != 0) return ThreeAbi.TexBc7;
            if ((mask & 4) != 0) return ThreeAbi.TexEtc2Rgba8;
        }

        return chain.FileLevels == 1 ? ThreeAbi.TexRgba8 : ThreeAbi.TexRgba8Chain;
    }

    /// <summary>The capability bit a chain format needs (RGBA8 for the uncompressed chain and the generated file).</summary>
    internal static uint CapabilityBit(uint format) => format switch
    {
        ThreeAbi.TexAstc4x4 => 1u << 0,
        ThreeAbi.TexBc7 => 1u << 1,
        ThreeAbi.TexEtc2Rgba8 => 1u << 2,
        _ => WebGPURenderer.AssetCapsRgba8,
    };

    /// <summary>
    /// A full compressed record was committed: a re-openable chain frees its CPU bytes (plan K12/Q7). A texture skipped
    /// by the budget in this frame may share the new upload, so it gets one more frame.
    /// </summary>
    private void CommittedCompressed(TextureSource source, int generation)
    {
        if (source.Compressed is not { } chain) return;
        chain.Uploaded(generation);
        if (TexturesOverBudget) RequestRedraw();
    }
}
