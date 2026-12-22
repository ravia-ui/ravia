// Ported from three.js r186 (src/renderers/common/Textures.js updateTexture/needsMipmaps/getMipLevels,
// src/renderers/common/Sampler.js update), MIT License, Copyright © 2010-2026 three.js authors.
// See src/Ravia.Three/THIRD-PARTY-NOTICES.md.
//
// Ravia shape (plan m10b F2b D3/D4/D9/D10): per-renderer texture slots; a full record carries the pinned DataTexture
// array or the borrowed decoded-image view, a state-only record re-sends sampler state; the process-wide
// TextureBudget decides residency; versions are committed only when the native renderer consumed the records.
using System.Numerics;
using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>The upload state of one <see cref="Texture"/> in one renderer (plan F2b D10: per texture per renderer).</summary>
internal sealed partial class TextureSlot(ResourceTracker owner, uint id, Texture texture)
    : RendererSlot(owner, id)
{
    internal long AvailableFrame = -1;
    internal TextureSource? DeferredClaim;
    internal readonly LinkedListNode<WeakReference<WebGPURenderer>>? ImportedWaiter =
        owner.NewImageWaiter();
    private readonly WeakReference<Texture> _texture = new(texture);

    /// <inheritdoc/>
    internal override uint ReleaseKind => ThreeAbi.ReleaseTexture;

    /// <inheritdoc/>
    internal override bool IsCollected => !_texture.TryGetTarget(out Texture? alive) || alive is null;

    /// <inheritdoc/>
    protected override RendererSlot? ChainHead
    {
        get => _texture.TryGetTarget(out Texture? t) ? t.RendererSlots : null;
        set
        {
            if (_texture.TryGetTarget(out Texture? t))
            {
                t.RendererSlots = value;
            }
        }
    }

    /// <summary>The texture, while it is alive.</summary>
    internal Texture? Target => _texture.TryGetTarget(out Texture? t) ? t : null;

    /// <summary>Whether the native renderer holds pixels for this slot (committed by a non-deferred submit).</summary>
    internal bool Resident { get; set; }

    /// <summary>The pixel description of the resident copy.</summary>
    internal TexturePixels Pixels { get; set; }

    /// <summary><see cref="Texture.Version"/> of the last committed record.</summary>
    internal int Version { get; set; } = -1;

    /// <summary><see cref="TextureSource.Id"/> of the resident copy.</summary>
    internal int SourceId { get; set; } = -1;

    /// <summary><see cref="TextureSource.Version"/> of the resident copy (array textures re-stage when it moves).</summary>
    internal int SourceVersion { get; set; } = -1;

    /// <summary><see cref="TextureSource.DecodeGeneration"/> of the resident copy (loader textures).</summary>
    internal int Generation { get; set; } = -1;

    /// <summary>Bytes counted in <see cref="TextureBudget"/> for this slot.</summary>
    internal long Bytes { get; set; }

    /// <summary>Whether <see cref="Bytes"/> are currently counted in the budget.</summary>
    internal bool BytesCounted { get; set; }

    /// <summary>Whether a cross-renderer eviction queued this slot's release (bytes counted until applied).</summary>
    internal bool Evicting { get; set; }

    /// <summary>Index in the budget's slot table (<c>-1</c> when not counted).</summary>
    internal int BudgetIndex { get; set; } = -1;

    /// <summary>Whether the last upload attempt was skipped by the budget (retried when bytes are freed).</summary>
    internal bool OverBudget { get; set; }

    /// <summary>The <see cref="TextureBudget.FreedEpoch"/> of the over-budget skip.</summary>
    internal long OverBudgetEpoch { get; set; }

    /// <summary>The render at which a resident texture may first become evictable (retry then, even if nothing was freed).</summary>
    internal long RetryAt { get; set; }

    /// <summary>The (version, source version, generation) of a record C# rejected; not retried until one moves.</summary>
    internal (int Version, int SourceVersion, int Generation) Rejected { get; set; } = (-1, -1, -1);
}

/// <summary>The pixel description of a texture upload (any change needs a full re-upload, plan D4).</summary>
[StructLayout(LayoutKind.Auto)]
internal readonly record struct TexturePixels(int Width, int Height, uint Format, uint ColorSpace, uint Flags);

internal sealed unsafe partial class ResourceTracker
{
    /// <summary>Largest texture edge C# sends before it learned the device limit (16384, the desktop WebGPU value).</summary>
    internal const int DefaultMaxTextureDimension = 16384;

    /// <summary>
    /// The smallest <c>max_texture_dimension_2d</c> a device can report (wgpu downlevel defaults): a full record whose
    /// edges are all within it is never rejected natively, because C# validates everything else as native does.
    /// </summary>
    internal const int GuaranteedTextureDimension = 2048;

    private readonly Stack<uint> _freeTextureIds = new();
    private TextureSlot?[] _textures = new TextureSlot?[16];
    private StagedTexture[] _staged = new StagedTexture[16];
    private MaterialSlot?[] _pendingMaps = new MaterialSlot?[16];
    private int _pendingMapCount;
    private int _stagedCount;
    private uint _nextTextureId = 1;

    private WeakReference<WebGPURenderer>? _renderer;

    /// <summary>
    /// Largest texture edge C# sends to this renderer. The ABI does not report the device's
    /// <c>max_texture_dimension_2d</c>, so it starts at <see cref="DefaultMaxTextureDimension"/> and is lowered when
    /// native rejects an oversized record (see <see cref="ReconcileRejected"/>); reset on a device change. Settable by
    /// tests to provoke a native rejection.
    /// </summary>
    internal int MaxTextureDimension { get; set; } = DefaultMaxTextureDimension;

    /// <summary>
    /// The renderer owning this tracker (texture-ready and eviction redraws); <see langword="null"/> in tests. Held
    /// weakly: the process budget references the tracker's slots, and must not keep an undisposed renderer (and its
    /// native handle) alive.
    /// </summary>
    internal WebGPURenderer? Renderer
    {
        get => _renderer is not null && _renderer.TryGetTarget(out WebGPURenderer? r) ? r : null;
        init
        {
            _renderer = value is null ? null : new WeakReference<WebGPURenderer>(value);
            ImageWaiter = NewImageWaiter();
        }
    }

    // Cold registration for requests without a texture slot. Imported textures
    // own an independent node per slot for simultaneous sources in one renderer.
    internal LinkedListNode<WeakReference<WebGPURenderer>>? ImageWaiter { get; private init; }
    internal LinkedListNode<WeakReference<WebGPURenderer>>? NewImageWaiter() =>
        _renderer is null ? null : new(_renderer);

    /// <summary>Whether the owning renderer was collected without <c>Dispose</c> (its native textures are gone).</summary>
    internal bool IsOrphaned => _renderer is not null && !_renderer.TryGetTarget(out WebGPURenderer? alive) && alive is null;

    /// <summary>Returns the budget bytes of an orphaned tracker (its renderer was collected undisposed).</summary>
    internal void ReclaimOrphan()
    {
        if (!_disposed)
        {
            DisposeTextures();
        }
    }

    /// <summary>Errors C# counted this frame (unsupported texture data or invalid texture usage).</summary>
    internal int FrameErrors { get; set; }

    /// <summary>Whether a texture drawn this frame is skipped by the budget (plan D10 <c>TexturesOverBudget</c>).</summary>
    internal bool TexturesOverBudget { get; private set; }

    /// <summary>Number of live texture slots (tests).</summary>
    internal int LiveTextureSlots { get; private set; }

    /// <summary>Bytes this tracker counts in the budget (tests: equal to the native <c>texture_bytes</c> after a submit).</summary>
    internal long TextureBytes
    {
        get
        {
            long total = 0;
            for (int i = 0; i < _textures.Length; i++)
            {
                if (_textures[i] is { BytesCounted: true } slot)
                {
                    total += slot.Bytes;
                }
            }

            for (int i = 0; i < _pendingReleaseCount; i++)
            {
                if (!_pendingReleases[i].KeepSlot && _pendingReleases[i].Texture is { BytesCounted: true } pending)
                {
                    total += pending.Bytes;
                }
            }

            return total;
        }
    }

    /// <summary>Returns this tracker's slot of <paramref name="texture"/>, allocating one on first use.</summary>
    internal TextureSlot GetTextureSlot(Texture texture)
    {
        for (RendererSlot? s = texture.RendererSlots; s is not null; s = s.Next)
        {
            if (ReferenceEquals(s.Owner, this))
            {
                return (TextureSlot)s;
            }
        }

        uint id = _freeTextureIds.Count > 0 ? _freeTextureIds.Pop() : _nextTextureId++;
        var slot = new TextureSlot(this, id, texture) { Next = texture.RendererSlots };
        texture.RendererSlots = slot;
        EnsureCapacity(ref _textures, (int)id + 1);
        _textures[id] = slot;
        LiveTextureSlots++;
        AddLive(slot);
        return slot;
    }

    /// <summary>
    /// Brings <paramref name="texture"/> up to date for this frame (once per frame) and returns its slot id for the
    /// material-maps record: a full record when the pixels changed or are not resident (budget permitting), a
    /// state-only record when only <see cref="Texture.Version"/> moved, nothing otherwise. A texture without pixels
    /// yet starts (or waits for) its load and samples the native default meanwhile. Allocation-free in steady state.
    /// </summary>
    internal uint PrepareTexture(Texture texture, DrawListWriter writer)
    {
        if (texture is CubeTexture)
        {
            FrameErrors++;
            return ThreeAbi.MapNoTexture;
        }

        TextureSlot slot = GetTextureSlot(texture);
        if (Capturing) _dependencies.Add(slot);
        if (slot.FrameStamp == Frame)
        {
            return slot.Id;
        }

        slot.FrameStamp = Frame;
        slot.LastUsed = TextureBudget.RenderCounter;
        if (texture is CanvasTexture or VideoTexture)
        {
            PrepareDynamic(slot, texture, writer);
            return slot.Id;
        }

        if (texture is EnvironmentSource generated)
        {
            PrepareGenerated(slot, generated, writer);
            return slot.Id;
        }

        if (texture.Source.Compressed is { } chain)
        {
            PrepareCompressed(slot, texture, chain, writer);
            return slot.Id;
        }

        TextureSource source = texture.Source;
        // A replacement may have nothing to stage. Retire the old imported view
        // before any early return, without affecting deferred siblings.
        if (slot.DeferredClaim is { Imported: not null } previous && previous != source)
            ReleaseClaim(slot);
        TextureImage? image = source.Imported?.RestoreMetadata() ?? source.Data;
        Array? data = image?.Data;
        bool fromLoader = data is null && (source.Origin is not null || source.Imported is not null);
        if (slot.Resident && (image is null || (data is null && !fromLoader)))
        {
            InvalidatePixels(slot, writer);
        }

        if (image is null)
        {
            if (fromLoader)
            {
                DecodeScheduler.Request(source, Renderer, slot.ImportedWaiter);
            }

            return slot.Id;
        }

        if (data is null && !fromLoader)
        {
            // An image without pixels (user TextureImage without data): the default is sampled.
            return slot.Id;
        }

        (int, int, int) stamp = (texture.Version, source.Version, source.DecodeGeneration);
        if (!TryDescribe(texture, image, data, MaxTextureDimension, out TexturePixels pixels, out int gpuBpp))
        {
            if (slot.Resident) InvalidatePixels(slot, writer);
            if (slot.Rejected != stamp)
            {
                slot.Rejected = stamp;
                FrameErrors++;
            }

            return slot.Id;
        }

        bool needFull = !slot.Resident || slot.SourceId != source.Id || slot.Pixels != pixels ||
            (fromLoader ? slot.Generation != source.DecodeGeneration : slot.SourceVersion != source.Version);
        if (!needFull)
        {
            slot.AvailableFrame = Frame;
            if (texture.Version != slot.Version)
            {
                WriteRecord(writer, slot, texture, pixels, 0, 0);
                AddStaged(new StagedTexture(slot, false, pixels, texture.Version, source, 0, false, null));
            }

            return slot.Id;
        }

        if (slot.OverBudget && slot.OverBudgetEpoch == TextureBudget.FreedEpoch && TextureBudget.RenderCounter < slot.RetryAt)
        {
            TexturesOverBudget = true;
            return slot.Id;
        }

        long bytes = TextureBudget.BytesOf(pixels.Width, pixels.Height, gpuBpp, (pixels.Flags & ThreeAbi.TexfGenerateMipmaps) != 0);
        if (slot.OverBudget && !TextureBudget.CouldFit(slot, bytes))
        {
            // Some bytes were freed, but not enough for this texture: stay gated instead of re-fetching and re-decoding
            // a loader image (or re-pinning a data array) only to be skipped again.
            slot.OverBudgetEpoch = TextureBudget.FreedEpoch;
            slot.RetryAt = TextureBudget.EarliestIdleRender();
            TexturesOverBudget = true;
            TextureBudget.Wait(this);
            return slot.Id;
        }

        DecodedSourceImage? decoded = null;
        if (fromLoader)
        {
            decoded = source.GetDecodedImage();
            if (decoded is not { } view || view.Handle.IsClosed || view.Width != image.Width || view.Height != image.Height)
            {
                if (slot.Resident && slot.SourceId != source.Id) InvalidatePixels(slot, writer);
                // Freed after the other renderers uploaded it, over budget, purged or a pixel property changed: re-fetch.
                DecodeScheduler.Request(source, Renderer, slot.ImportedWaiter);
                return slot.Id;
            }
        }

        HandOver(slot); // It may leave a compressed texture that others share.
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
            if (decoded is not null)
            {
                // Plan D9: an over-budget skip frees the decoded image; the retry re-fetches and re-decodes.
                DecodeScheduler.FreeDecoded(source, unload: true);
            }

            return slot.Id;
        }

        ulong pointer;
        ulong length;
        if (decoded is { } borrowed)
        {
            bool added = false;
            borrowed.Handle.DangerousAddRef(ref added);
            writer.AddDecodedRef(borrowed.Handle);
            if (!borrowed.TryGetPixels(out pointer, out length))
            {
                RestoreBytes(slot, previousBytes, previousCounted);
                if (slot.Resident) InvalidatePixels(slot, writer);
                FrameErrors++;
                return slot.Id;
            }

            if (source.Imported is null || slot.DeferredClaim != source) DecodeScheduler.Claim(source, this);
        }
        else
        {
            pointer = (ulong)writer.AddPin(data!);
            length = (ulong)InputBytes(pixels.Format, pixels.Width, pixels.Height);
        }

        slot.AvailableFrame = Frame;
        WriteRecord(writer, slot, texture, pixels, pointer, length);
        AddStaged(new StagedTexture(slot, true, pixels, texture.Version, source, previousBytes, previousCounted, decoded is null ? null : source));
        return slot.Id;
    }

    // Keep references, map ordinals and slot ID stable. The queued release is replayed before
    // uploads on a failed submit and must never recycle this still-live slot.
    private void InvalidatePixels(TextureSlot slot, DrawListWriter writer)
    {
        LeaveShare(slot);
        writer.AddRelease(ThreeAbi.ReleaseTexture, slot.Id);
        EnsureCapacity(ref _sentReleases, _sentReleaseCount + 1);
        _sentReleases[_sentReleaseCount++] = new QueuedRelease(ThreeAbi.ReleaseTexture, slot.Id, slot, KeepSlot: true);
        // A failed frame leaves native pixels alive. Keep the charge until release is acknowledged.
        slot.Resident = false;
    }

    /// <summary>
    /// Releases <paramref name="victim"/> for the budget (plan D10 LRU / Warning). Inside a frame of this tracker
    /// (<paramref name="requester"/> is this tracker) the release joins this very submit and its bytes return at once;
    /// otherwise it is queued for this tracker's next submit (bytes counted until then) and its renderer redrawn. That is
    /// also the way when it, or a view that shares it, was disposed: that release is queued already.
    /// </summary>
    internal void EvictTexture(TextureSlot victim, ResourceTracker? requester, DrawListWriter? writer)
    {
        if (!ReferenceEquals(requester, this)) writer = null;
        lock (_releaseLock)
        {
            if (victim.LiveIndex < 0 || PendingSharer(victim) is not null) writer = null;
            if (writer is not null) RemoveLive(victim);
        }

        EvictSharers(victim, requester, writer);
        victim.Unlink();
        if (writer is not null)
        {
            ForgetTextureSlot(victim);
            writer.AddRelease(ThreeAbi.ReleaseTexture, victim.Id);
            EnsureCapacity(ref _sentReleases, _sentReleaseCount + 1);
            _sentReleases[_sentReleaseCount++] = new QueuedRelease(ThreeAbi.ReleaseTexture, victim.Id, victim);
            TextureBudget.Uncount(victim);
            victim.Resident = false;
            return;
        }

        TextureBudget.MarkEvicting(victim);
        EnqueueRelease(ThreeAbi.ReleaseTexture, victim);
        RequestRedraw();
    }

    /// <summary>
    /// The native renderer dropped every texture of this renderer (purge export, plan D10): every slot becomes
    /// non-resident and returns its bytes; the next draw re-uploads lazily (re-stage / re-decode).
    /// </summary>
    internal void PurgeTextures()
    {
        ResetTextureResidency();

        // Textures queued for release (disposed or evicted) are gone natively too: return their bytes now, so the
        // budget mirrors the native 0 bytes at once; their releases still apply (harmlessly) at the next submit.
        // Their bytes are zeroed: a failed submit that requeues the release must not re-count what native dropped.
        lock (_releaseLock)
        {
            for (int i = 0; i < _pendingReleaseCount; i++)
            {
                if (_pendingReleases[i].Texture is { } pending)
                {
                    DropBytes(pending);
                }
            }
        }

        for (int i = 0; i < _sentReleaseCount; i++)
        {
            if (_sentReleases[i].Texture is { } sent)
            {
                DropBytes(sent);
            }
        }
    }

    /// <summary>Asks the owning renderer to render again (cross-renderer eviction, bytes freed for a skipped upload).</summary>
    internal void RequestRedraw() => Renderer?.RequestRedraw();

    /// <summary>
    /// Writes <paramref name="maps"/> when it differs from the last record accepted for <paramref name="slot"/> (plan F2b
    /// §6.3: built every frame for drawn materials, sent only when changed; a material that never had maps sends none).
    /// </summary>
    internal void PrepareMaps(MaterialSlot slot, in RaviaThreeMaterialMaps maps, DrawListWriter writer)
    {
        if (slot.MapsSent ? SameMaps(in slot.Maps, in maps) : maps.Mask == 0)
        {
            return;
        }

        *writer.AddMaterialMaps() = maps;
        EnsureCapacity(ref _pendingMaps, _pendingMapCount + 1);
        _pendingMaps[_pendingMapCount++] = slot;
        slot.StagedMaps = maps;
    }

    private static bool SameMaps(in RaviaThreeMaterialMaps a, in RaviaThreeMaterialMaps b)
    {
        fixed (RaviaThreeMaterialMaps* pa = &a)
        fixed (RaviaThreeMaterialMaps* pb = &b)
        {
            return new ReadOnlySpan<byte>(pa, sizeof(RaviaThreeMaterialMaps))
                .SequenceEqual(new ReadOnlySpan<byte>(pb, sizeof(RaviaThreeMaterialMaps)));
        }
    }

    private void CommitMaps()
    {
        for (int i = 0; i < _pendingMapCount; i++)
        {
            MaterialSlot slot = _pendingMaps[i]!;
            slot.Maps = slot.StagedMaps;
            slot.MapsSent = true;
            _pendingMaps[i] = null;
        }

        _pendingMapCount = 0;
    }

    private void AbandonMaps(bool failed)
    {
        for (int i = 0; i < _pendingMapCount; i++)
        {
            if (failed && _pendingMaps[i]!.MapsSent)
            {
                // The native renderer may have applied the record before failing: force a re-send.
                _pendingMaps[i]!.Maps.Mask = uint.MaxValue;
            }

            _pendingMaps[i] = null;
        }

        _pendingMapCount = 0;
    }

    /// <summary>Clears the per-frame texture flags (start of a frame).</summary>
    private void BeginTextures()
    {
        FrameErrors = 0;
        TexturesOverBudget = false;
        _stagedCount = 0;
    }

    /// <summary>
    /// Commits (or, when deferred, rolls back) the texture records of a successful submit. <paramref name="rejected"/>
    /// is the native <c>textures_rejected</c> of that submit: when non-zero, residency is re-derived by
    /// <see cref="ReconcileRejected"/> so C# never counts a texture native dropped.
    /// </summary>
    private void CommitTextures(bool deferred, uint rejected)
    {
        EndCubes(deferred, abandoned: false);
        if (!deferred && rejected > 0)
        {
            ReconcileRejected(rejected);
        }

        for (int i = 0; i < _stagedCount; i++)
        {
            ref StagedTexture s = ref _staged[i];
            TextureSlot slot = s.Slot;
            if (slot.DeferredClaim is not null && slot.DeferredClaim != s.Claimed) ReleaseClaim(slot);
            slot.DeferredClaim = deferred && !s.Dropped ? s.Claimed : null;
            if (s.Dropped)
            {
                // Rejected or evicted by ReconcileRejected: native holds nothing for this record, so the claim ends
                // without marking the image uploaded (nobody uploaded it: the last claimant unloads it).
                if (s.Claimed is { } dropped)
                {
                    DecodeScheduler.Unclaim(dropped, this);
                }
            }
            else if (deferred)
            {
                if (s.Full)
                {
                    // The decoded image stays claimed: the next submit re-reads its view (plan D9 deferral).
                    RestoreBytes(slot, s.PreviousBytes, s.PreviousCounted);
                }
            }
            else
            {
                slot.Version = s.Version;
                if (s.Full)
                {
                    slot.Resident = true;
                    slot.OverBudget = false;
                    slot.Pixels = s.Pixels;
                    slot.SourceId = s.Source.Id;
                    slot.SourceVersion = s.Source.Version;
                    slot.Generation = s.Source.Compressed is null ? s.Source.DecodeGeneration : s.Generation;
                    slot.ForgetShare(); // It holds its own upload now.
                    CommittedCompressed(s.Source, s.Generation);
                }
                else if (s.SharedWith is { } from) CommitShared(slot, from, in s);
                else if (s.Source.Compressed is not null)
                {
                    slot.Pixels = s.Pixels; // A colour-space change re-views the resident chain (plan K14).
                }

                if (s.Claimed is { } claimed)
                {
                    DecodeScheduler.Uploaded(claimed, this);
                }
            }

            s = default;
        }

        _stagedCount = 0;
    }

    /// <summary>
    /// Native rejected <paramref name="rejected"/> texture records of this submit without saying which (the ABI has no
    /// per-record status nor the device limit; changing it would reopen ABI v3). C# validates every record as native
    /// does, so only these can be rejected: a full record with an edge above <see cref="GuaranteedTextureDimension"/>, a
    /// state-only record (a resident-slot mismatch) and a share record (its source slot was rejected). Those are the
    /// suspects; native drops the slot of each rejected one, and a slot can be evicted with the one it shares.
    /// <list type="bullet">
    /// <item>Every suspect rejected: each is exactly non-resident (bytes returned at once, C# bytes == native bytes).</item>
    /// <item>Otherwise: every suspect is evicted (the next submit's <c>RELEASE_TEXTURE</c> drops whichever copy native
    /// kept); its bytes stay counted until then, which over-counts and is budget-safe, and the renderer redraws to
    /// re-upload the good ones under new slots.</item>
    /// </list>
    /// When a full suspect must have been rejected (more rejections than state-only suspects),
    /// <see cref="MaxTextureDimension"/> is lowered to the largest power of two (device limits are powers of two)
    /// below the edge that must have exceeded the limit, so the oversized texture is rejected by C# from then on (one
    /// C# error per version, the default sampled) and no rejection loop follows.
    /// </summary>
    private void ReconcileRejected(uint rejected)
    {
        int stateSuspects = 0;
        int fullSuspects = 0;
        int largestFull = 0;
        int smallestFull = int.MaxValue;
        for (int i = 0; i < _stagedCount; i++)
        {
            ref StagedTexture s = ref _staged[i];
            int edge = Math.Max(s.Pixels.Width, s.Pixels.Height);
            if (!s.Full)
            {
                stateSuspects++;
            }
            else if (edge > GuaranteedTextureDimension)
            {
                fullSuspects++;
                largestFull = Math.Max(largestFull, edge);
                smallestFull = Math.Min(smallestFull, edge);
            }
        }

        bool exact = rejected >= stateSuspects + fullSuspects;
        if (largestFull > 0 && rejected > stateSuspects)
        {
            // At least one full suspect was rejected (more rejections than state-only suspects); otherwise every
            // rejection may be state-only, and an accepted full record says nothing about the device limit.
            // All full suspects rejected: the limit is below the smallest of them; otherwise below the largest.
            int over = exact ? smallestFull : largestFull;
            MaxTextureDimension = Math.Min(MaxTextureDimension, Math.Max(GuaranteedTextureDimension, (int)BitOperations.RoundUpToPowerOf2((uint)over) / 2));
        }

        for (int i = 0; i < _stagedCount; i++)
        {
            ref StagedTexture s = ref _staged[i];
            if (s.Full && Math.Max(s.Pixels.Width, s.Pixels.Height) <= GuaranteedTextureDimension)
            {
                continue;
            }

            TextureSlot slot = s.Slot;
            if (exact)
            {
                LeaveShare(slot);
                TextureBudget.Uncount(slot);
                slot.Bytes = 0;
                slot.Resident = false;
                slot.Version = -1;
                slot.Pixels = default;
            }
            else if (slot.LiveIndex >= 0) // (else evicted with the slot it shares)
            {
                slot.Resident = false;
                EvictTexture(slot, requester: null, writer: null);
            }

            s = s with { Dropped = true };
        }
    }

    /// <summary>Rolls back the staged texture records of a frame that did not reach the native renderer.</summary>
    private void AbandonTextures()
    {
        EndCubes(deferred: true, abandoned: true);
        for (int i = 0; i < _stagedCount; i++)
        {
            ref StagedTexture s = ref _staged[i];
            if (s.Full)
            {
                RestoreBytes(s.Slot, s.PreviousBytes, s.PreviousCounted);
                if (s.Slot.DeferredClaim is not null && s.Slot.DeferredClaim != s.Claimed) ReleaseClaim(s.Slot);
                // No native consumption occurred. An imported view keeps its
                // one claim across any number of abandoned or deferred restages.
                if (s.Claimed is { Imported: not null } imported) s.Slot.DeferredClaim = imported;
                else
                {
                    if (s.Claimed is { } claimed) DecodeScheduler.Unclaim(claimed, this);
                    s.Slot.DeferredClaim = null;
                }
            }

            s = default;
        }

        _stagedCount = 0;
    }

    /// <summary>Device change / reset / purge: every texture slot becomes non-resident and returns its bytes.</summary>
    private void ResetTextureResidency()
    {
        for (int i = 0; i < _textures.Length; i++)
        {
            if (_textures[i] is { } slot)
            {
                DropBytes(slot);
                slot.OverBudget = false;
                slot.Version = -1;
                slot.Pixels = default;
            }
        }
    }

    /// <summary>
    /// Native holds nothing for <paramref name="slot"/> any more (purge, device change): returns its bytes and forgets
    /// them, so a release requeued by a later failed submit (<see cref="RequeuedTexture"/>) never re-counts them.
    /// </summary>
    private void DropBytes(TextureSlot slot)
    {
        ReleaseClaim(slot);
        TextureBudget.Uncount(slot);
        slot.ForgetShare();
        (slot.Bytes, slot.Shares, slot.Resident) = (0, false, false);
    }

    private void ReleaseClaim(TextureSlot slot)
    {
        if (slot.DeferredClaim is not { } source) return;
        slot.DeferredClaim = null;
        DecodeScheduler.Unclaim(source, this);
    }

    /// <summary>A texture release reached the native renderer: return its bytes and recycle the id.</summary>
    private void ReleasedTexture(QueuedRelease release)
    {
        if (release.Texture is { } slot)
        {
            ReleaseClaim(slot);
            TextureBudget.Uncount(slot);
            slot.Resident = false;
        }

        _freeTextureIds.Push(release.Slot);
    }

    /// <summary>A failed submit requeues a texture release whose bytes an in-frame eviction had already returned.</summary>
    private static void RequeuedTexture(TextureSlot slot)
    {
        if (!slot.BytesCounted && slot.Bytes > 0)
        {
            TextureBudget.Count(slot, slot.Bytes);
        }
    }

    /// <summary>The renderer was disposed: its native textures are gone, so every counted byte is returned.</summary>
    private void DisposeTextures()
    {
        Loaders.GltfImageOrigin.Detach(ImageWaiter);
        PurgeDynamic();
        PurgeGenerated();
        AbandonTextures();
        for (int i = 0; i < _textures.Length; i++)
        {
            if (_textures[i] is { } slot)
            {
                Loaders.GltfImageOrigin.Detach(slot.ImportedWaiter);
                ReleaseClaim(slot);
                TextureBudget.Uncount(slot);
                if (slot.Target is { } texture && texture.Source.Imported is null)
                {
                    DecodeScheduler.Unclaim(texture.Source, this);
                }

                _textures[i] = null;
            }
        }

        lock (_releaseLock)
        {
            for (int i = 0; i < _pendingReleaseCount; i++)
            {
                if (_pendingReleases[i].Texture is { } pending)
                {
                    ReleaseClaim(pending);
                    TextureBudget.Uncount(pending);
                }
            }
        }

        for (int i = 0; i < _sentReleaseCount; i++)
        {
            if (_sentReleases[i].Texture is { } sent)
            {
                ReleaseClaim(sent);
                TextureBudget.Uncount(sent);
            }
        }

        LiveTextureSlots = 0;
        TextureBudget.Forget(this);
    }

    /// <summary>Drops <paramref name="slot"/> from the id table (released through the queue or evicted in-frame).</summary>
    private void ForgetTextureSlot(TextureSlot slot)
    {
        Loaders.GltfImageOrigin.Detach(slot.ImportedWaiter);
        if (slot.Id < (uint)_textures.Length && ReferenceEquals(_textures[slot.Id], slot))
        {
            _textures[slot.Id] = null;
            LiveTextureSlots--;
        }
    }

    private void AddStaged(in StagedTexture staged)
    {
        EnsureCapacity(ref _staged, _stagedCount + 1);
        _staged[_stagedCount++] = staged;
    }

    private static void WriteRecord(DrawListWriter writer, TextureSlot slot, Texture texture, TexturePixels pixels, ulong data, ulong length)
    {
        RaviaThreeTexture* r = writer.AddTexture();
        r->Slot = slot.Id;
        r->Version = (uint)texture.Version;
        r->Width = (uint)pixels.Width;
        r->Height = (uint)pixels.Height;
        r->Format = pixels.Format;
        r->ColorSpace = pixels.ColorSpace;
        r->Flags = pixels.Flags;
        r->WrapS = (uint)texture.WrapS;
        r->WrapT = (uint)texture.WrapT;
        r->MagFilter = (uint)texture.MagFilter;
        r->MinFilter = (uint)texture.MinFilter;
        r->Anisotropy = (uint)Math.Clamp(texture.Anisotropy, 1, ThreeAbi.MaxAnisotropy);
        r->Data = data;
        r->ByteLen = length;
    }

    /// <summary>
    /// Describes the upload of <paramref name="texture"/> (plan D3) and validates it as the native renderer does
    /// (format/type/array, sRGB on RGBA8 only, wrap/filter constants, size, array length), so a C#-sent record is
    /// never rejected natively and the budget stays equal to the native bytes.
    /// </summary>
    private static bool TryDescribe(Texture texture, TextureImage image, Array? data, int maxDimension, out TexturePixels pixels, out int gpuBpp)
    {
        pixels = default;
        gpuBpp = 0;
        uint format;
        if (data is null)
        {
            format = texture.Source.DecodedType switch
            {
                ThreeConstants.HalfFloatType => ThreeAbi.TexRgba16F,
                ThreeConstants.FloatType => ThreeAbi.TexRgba32F,
                _ => ThreeAbi.TexRgba8,
            };
            if (texture.Source.EnvironmentDecode is not null &&
                (texture.Type != texture.Source.DecodedType || texture.Format != ThreeConstants.RGBAFormat))
            {
                return false;
            }
        }
        else if (!TryDataFormat(texture, data, out format))
        {
            return false;
        }

        int width = image.Width;
        int height = image.Height;
        if (width < 1 || height < 1 || width > maxDimension || height > maxDimension ||
            !IsWrap(texture.WrapS) || !IsWrap(texture.WrapT) || !IsFilter(texture.MagFilter) || !IsFilter(texture.MinFilter))
        {
            return false;
        }

        if (data is not null && data.Length != InputBytes(format, width, height) / ElementSize(data))
        {
            return false;
        }

        uint colorSpace = texture.ColorSpace == ColorSpace.SRGB ? ThreeAbi.TexColorSpaceSrgb : ThreeAbi.TexColorSpaceLinear;
        if (colorSpace == ThreeAbi.TexColorSpaceSrgb && format != ThreeAbi.TexRgba8)
        {
            return false;
        }

        uint flags = (texture.FlipY ? ThreeAbi.TexfFlipY : 0) |
            (texture.GenerateMipmaps ? ThreeAbi.TexfGenerateMipmaps : 0) |
            (texture.PremultiplyAlpha ? ThreeAbi.TexfPremultiplyAlpha : 0);
        pixels = new TexturePixels(width, height, format, colorSpace, flags);
        gpuBpp = GpuBpp(format);
        return true;
    }

    /// <summary>The D3 format of a data texture: (<see cref="Texture.Format"/>, <see cref="Texture.Type"/>, array type).</summary>
    private static bool TryDataFormat(Texture texture, Array data, out uint format)
    {
        format = 0;
        switch (data)
        {
            case byte[] when texture.Type == ThreeConstants.UnsignedByteType:
                format = texture.Format switch
                {
                    ThreeConstants.RGBAFormat => ThreeAbi.TexRgba8,
                    ThreeConstants.RedFormat => ThreeAbi.TexR8,
                    ThreeConstants.RGFormat => ThreeAbi.TexRg8,
                    _ => uint.MaxValue,
                };
                break;
            case Half[] when texture.Type == ThreeConstants.HalfFloatType:
                format = texture.Format switch
                {
                    ThreeConstants.RGBAFormat => ThreeAbi.TexRgba16F,
                    ThreeConstants.RedFormat => ThreeAbi.TexR16F,
                    _ => uint.MaxValue,
                };
                break;
            case float[] when texture.Type == ThreeConstants.FloatType:
                format = texture.Format switch
                {
                    ThreeConstants.RGBAFormat => ThreeAbi.TexRgba32F,
                    ThreeConstants.RedFormat => ThreeAbi.TexR32F,
                    _ => uint.MaxValue,
                };
                break;
            default:
                return false;
        }

        return format != uint.MaxValue;
    }

    private static int ElementSize(Array data) => data switch
    {
        byte[] => 1,
        Half[] => 2,
        _ => 4,
    };

    /// <summary>Input bytes of a record: <c>width × height × input bpp</c> (RGBA32F 16, RGBA16F 8, …).</summary>
    internal static long InputBytes(uint format, int width, int height) => (long)width * height * format switch
    {
        ThreeAbi.TexRgba8 => 4,
        ThreeAbi.TexR8 => 1,
        ThreeAbi.TexRg8 => 2,
        ThreeAbi.TexRgba16F => 8,
        ThreeAbi.TexRgba32F => 16,
        ThreeAbi.TexR32F => 4,
        _ => 2,
    };

    /// <summary>GPU bytes per texel (D10 formula): RGBA8 4, R8 1, RG8 2, RGBA16F/32F 8, R16F/R32F 2.</summary>
    internal static int GpuBpp(uint format) => format switch
    {
        ThreeAbi.TexRgba8 => 4,
        ThreeAbi.TexR8 => 1,
        ThreeAbi.TexRg8 => 2,
        ThreeAbi.TexRgba16F or ThreeAbi.TexRgba32F => 8,
        _ => 2,
    };

    private static bool IsWrap(int value) => value is >= ThreeConstants.RepeatWrapping and <= ThreeConstants.MirroredRepeatWrapping;

    private static bool IsFilter(int value) => value is >= ThreeConstants.NearestFilter and <= ThreeConstants.LinearMipmapLinearFilter;

    /// <summary>A texture record of this frame, committed or rolled back after the submit.</summary>
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct StagedTexture(
        TextureSlot Slot,
        bool Full,
        TexturePixels Pixels,
        int Version,
        TextureSource Source,
        long PreviousBytes,
        bool PreviousCounted,
        TextureSource? Claimed)
    {
        /// <summary>Whether <see cref="ReconcileRejected"/> found native dropped (or will drop) this record's slot.</summary>
        internal bool Dropped { get; init; }

        /// <summary>The slot whose GPU texture this record shares (<see cref="TryShare"/>).</summary>
        internal TextureSlot? SharedWith { get; init; }

        /// <summary>The compressed chain generation whose bytes this full record pinned.</summary>
        internal int Generation { get; init; }
    }
}
