using System.Diagnostics;
using System.Runtime.InteropServices;
using Ravia.Three.Interop;

namespace Ravia.Three;

/// <summary>
/// A renderer's binding of one <see cref="BufferGeometry"/> or <see cref="Material"/> (plan A19 internal renderer
/// slot). Objects keep a short chain of these (normally one entry, one per renderer that drew them).
/// </summary>
internal abstract class RendererSlot
{
    /// <summary>Creates a slot owned by <paramref name="owner"/>.</summary>
    protected RendererSlot(ResourceTracker owner, uint id)
    {
        Owner = owner;
        Id = id;
    }

    /// <summary>
    /// The head of the chain of the geometry or material holding this slot (<see langword="null"/> once that object
    /// was collected). Slots hold their object weakly: the tracker's live table must not keep dropped objects alive.
    /// </summary>
    protected abstract RendererSlot? ChainHead { get; set; }

    /// <summary>The release kind of this slot (<see cref="ThreeAbi.ReleaseGeometry"/>, <see cref="ThreeAbi.ReleaseMaterial"/> or <see cref="ThreeAbi.ReleaseTexture"/>).</summary>
    internal abstract uint ReleaseKind { get; }

    /// <summary>Whether the geometry/material holding this slot was garbage-collected without <c>Dispose()</c>.</summary>
    internal abstract bool IsCollected { get; }

    /// <summary>Index of the slot in its tracker's live-slot table (<c>-1</c> once released or unlinked).</summary>
    internal int LiveIndex { get; set; } = -1;

    /// <summary>The tracker (renderer) that allocated the slot.</summary>
    internal ResourceTracker Owner { get; }

    /// <summary>The native slot id.</summary>
    internal uint Id { get; }

    /// <summary>The next slot of the same object (another renderer).</summary>
    internal RendererSlot? Next { get; set; }

    /// <summary>The tracker frame that last processed this slot (dedupes shared geometries/materials).</summary>
    internal long FrameStamp { get; set; } = -1;

    /// <summary>
    /// Enqueues a release of every slot in the chain starting at <paramref name="head"/> (the object's
    /// <c>Dispose()</c>, plan B7) and returns <see langword="null"/> for the caller to store.
    /// </summary>
    internal static RendererSlot? ReleaseChain(RendererSlot? head, uint kind)
    {
        for (RendererSlot? s = head; s is not null; s = s.Next)
        {
            s.Owner.EnqueueRelease(kind, s);
        }

        return null;
    }

    /// <summary>Removes this slot from its holder's chain (its renderer was disposed).</summary>
    internal void Unlink()
    {
        RendererSlot? previous = null;
        for (RendererSlot? s = ChainHead; s is not null; s = s.Next)
        {
            if (ReferenceEquals(s, this))
            {
                if (previous is null)
                {
                    ChainHead = s.Next;
                }
                else
                {
                    previous.Next = s.Next;
                }

                // `Next` stays intact: a concurrent `ReleaseChain` walk standing on this node must still reach the
                // rest of the chain (the node is unreachable from the head anyway).
                return;
            }

            previous = s;
        }
    }
}

/// <summary>Uploaded attribute identities and versions of one geometry slot.</summary>
internal sealed class GeometrySlot(ResourceTracker owner, uint id, BufferGeometry geometry)
    : RendererSlot(owner, id)
{
    private readonly WeakReference<BufferGeometry> _geometry = new(geometry);

    /// <inheritdoc/>
    internal override uint ReleaseKind => ThreeAbi.ReleaseGeometry;

    /// <inheritdoc/>
    internal override bool IsCollected => !_geometry.TryGetTarget(out BufferGeometry? alive) || alive is null;

    /// <inheritdoc/>
    protected override RendererSlot? ChainHead
    {
        get => _geometry.TryGetTarget(out BufferGeometry? g) ? g.RendererSlots : null;
        set
        {
            if (_geometry.TryGetTarget(out BufferGeometry? g))
            {
                g.RendererSlots = value;
            }
        }
    }

    /// <summary>
    /// Whether an attribute-removal release of this slot still has to reach the native renderer: re-emitted every
    /// frame until a submit commits it (a failed submit must not lose it).
    /// </summary>
    internal bool ReleasePending { get; set; }

    /// <summary>Committed decoded attributes indexed by ThreeAbi.Attr*.</summary>
    internal readonly AttributeStamp[] Attributes = new AttributeStamp[6];

    /// <summary>Forgets every uploaded version so the next frame re-sends all attributes.</summary>
    internal void ResetUploads() => Attributes.AsSpan().Clear();
}

/// <summary>The last material record accepted for one material slot.</summary>
internal sealed class MaterialSlot(ResourceTracker owner, uint id, Material material)
    : RendererSlot(owner, id)
{
    private readonly WeakReference<Material> _material = new(material);

    /// <inheritdoc/>
    internal override uint ReleaseKind => ThreeAbi.ReleaseMaterial;

    /// <inheritdoc/>
    internal override bool IsCollected => !_material.TryGetTarget(out Material? alive) || alive is null;

    /// <inheritdoc/>
    protected override RendererSlot? ChainHead
    {
        get => _material.TryGetTarget(out Material? m) ? m.RendererSlots : null;
        set
        {
            if (_material.TryGetTarget(out Material? m))
            {
                m.RendererSlots = value;
            }
        }
    }

    /// <summary>Whether a record was ever accepted by the native renderer.</summary>
    internal bool Sent { get; set; }

    /// <summary>The last record a successful submit accepted (compared against to decide re-sends).</summary>
    internal RaviaThreeMaterialRecord Record;

    /// <summary>The record written this frame, committed to <see cref="Record"/> only by a successful submit.</summary>
    internal RaviaThreeMaterialRecord Staged;

    /// <summary>Whether a material-maps record was ever accepted for this slot (plan F2b §6.3).</summary>
    internal bool MapsSent { get; set; }

    /// <summary>The tracker frame whose material-maps record was built (once per frame per material).</summary>
    internal long MapsFrameStamp { get; set; } = -1;

    /// <summary>The last material-maps record a successful submit accepted.</summary>
    internal RaviaThreeMaterialMaps Maps;

    /// <summary>The material-maps record written this frame, committed to <see cref="Maps"/> by a successful submit.</summary>
    internal RaviaThreeMaterialMaps StagedMaps;
}

/// <summary>
/// Per-renderer geometry/material slot tables, upload dirtiness and release queue (plan F1b B7). Upload records are
/// staged (copied) into the <see cref="DrawListWriter"/> during <c>Render</c>; versions are committed only when the
/// native renderer consumed them (not <see cref="ThreeAbi.InfoUploadsDeferred"/>); a changed resync epoch resets
/// every uploaded version. Not thread-safe except <see cref="EnqueueRelease"/>.
/// </summary>
/// <remarks>
/// Textures (plan m10b F2b) live in the <c>ResourceTracker.Textures.cs</c> partial: texture slots, residency, the
/// texture budget and decoded-image claims. Leak reclaim (plan B7, F1b-2): slots hold their geometry/material weakly, and every <see cref="BeginFrame"/>
/// checks a bounded, round-robin share of the live slots (at least <see cref="SweepMinimum"/>, enough for one full
/// pass every <see cref="SweepFrames"/> renders) and releases those whose object was collected without
/// <c>Dispose()</c> — allocation-free and without finalizers, instead of the plan's finalizable token.
/// </remarks>
internal sealed unsafe partial class ResourceTracker
{
    /// <summary>Renders within which every live slot is checked once by the collected-object sweep.</summary>
    internal const int SweepFrames = 120;

    /// <summary>Minimum number of live slots checked per render.</summary>
    internal const int SweepMinimum = 32;

    private static bool s_warnedAttributeLayout;

    private readonly Lock _releaseLock = new();
    private readonly Stack<uint> _freeGeometryIds = new();
    private readonly Stack<uint> _freeMaterialIds = new();
    private QueuedRelease[] _pendingReleases = new QueuedRelease[16];
    private int _pendingReleaseCount;
    private QueuedRelease[] _sentReleases = new QueuedRelease[16];
    private int _sentReleaseCount;
    private GeometrySlot?[] _geometries = new GeometrySlot?[16];
    private PendingUpload[] _pendingUploads = new PendingUpload[16];
    private int _pendingUploadCount;
    private MaterialSlot?[] _pendingMaterials = new MaterialSlot?[16];
    private int _pendingMaterialCount;
    private GeometrySlot?[] _pendingSlotReleases = new GeometrySlot?[16];
    private int _pendingSlotReleaseCount;
    private RendererSlot?[] _live = new RendererSlot?[16];
    private int _liveCount;
    private uint _nextGeometryId = 1;
    private uint _nextMaterialId = 1;
    private int _sweepCursor;
    private bool _disposed;

    /// <summary>The current frame stamp (incremented by <see cref="BeginFrame"/>).</summary>
    internal long Frame { get; private set; }

    /// <summary>The native resync epoch the uploaded versions belong to.</summary>
    internal uint ResyncEpoch { get; private set; }

    /// <summary>Number of geometry slots currently allocated (tests).</summary>
    internal int LiveGeometrySlots { get; private set; }

    /// <summary>Starts a frame: clears pending commits and moves queued releases into <paramref name="writer"/>.</summary>
    internal void BeginFrame(DrawListWriter writer)
    {
        Frame++;
        _pendingUploadCount = 0;
        _pendingMaterialCount = 0;
        _pendingSlotReleaseCount = 0;
        _pendingMapCount = 0;
        BeginTextures();
        lock (_releaseLock)
        {
            SweepCollectedLocked();
            EnsureCapacity(ref _sentReleases, _pendingReleaseCount);
            for (int i = 0; i < _pendingReleaseCount; i++)
            {
                QueuedRelease r = _pendingReleases[i];
                writer.AddRelease(r.Kind, r.Slot);
                _sentReleases[i] = r;
                _pendingReleases[i] = default;
            }

            _sentReleaseCount = _pendingReleaseCount;
            _pendingReleaseCount = 0;
        }

        // Only now: views that leave together never take the bytes over from each other. Also for a replayed release: a
        // view may be back in its group.
        for (int i = 0; i < _sentReleaseCount; i++)
        {
            if (_sentReleases[i].Texture is { } texture) LeaveShare(texture);
        }
    }

    /// <summary>Returns this tracker's slot of <paramref name="geometry"/>, allocating one on first use (setup-time).</summary>
    internal GeometrySlot GetGeometrySlot(BufferGeometry geometry)
    {
        for (RendererSlot? s = geometry.RendererSlots; s is not null; s = s.Next)
        {
            if (ReferenceEquals(s.Owner, this))
            {
                return (GeometrySlot)s;
            }
        }

        uint id = _freeGeometryIds.Count > 0 ? _freeGeometryIds.Pop() : _nextGeometryId++;
        var slot = new GeometrySlot(this, id, geometry) { Next = geometry.RendererSlots };
        geometry.RendererSlots = slot;
        EnsureCapacity(ref _geometries, (int)id + 1);
        _geometries[id] = slot;
        LiveGeometrySlots++;
        AddLive(slot);
        return slot;
    }

    /// <summary>Returns this tracker's slot of <paramref name="material"/>, allocating one on first use (setup-time).</summary>
    internal MaterialSlot GetMaterialSlot(Material material)
    {
        for (RendererSlot? s = material.RendererSlots; s is not null; s = s.Next)
        {
            if (ReferenceEquals(s.Owner, this))
            {
                return (MaterialSlot)s;
            }
        }

        uint id = _freeMaterialIds.Count > 0 ? _freeMaterialIds.Pop() : _nextMaterialId++;
        var slot = new MaterialSlot(this, id, material) { Next = material.RendererSlots };
        material.RendererSlots = slot;
        AddLive(slot);
        return slot;
    }

    /// <summary>
    /// Writes upload records for every attribute of <paramref name="geometry"/> whose identity or version differs
    /// from the uploaded one (whole-attribute uploads, plan B3). Returns <see langword="false"/> when the geometry has
    /// no usable position attribute (the mesh is skipped).
    /// </summary>
    internal bool PrepareGeometry(BufferGeometry geometry, GeometrySlot slot, DrawListWriter writer)
    {
        BufferAttribute? position = geometry.GetAttribute("position");
        if (position is null || position.ItemSize != 3)
        {
            return false;
        }

        if (slot.FrameStamp == Frame)
        {
            return true;
        }

        slot.FrameStamp = Frame;
        BufferAttribute? normal = geometry.GetAttribute("normal");
        BufferAttribute? color = geometry.GetAttribute("color");
        BufferAttribute? uv = geometry.GetAttribute("uv");
        BufferAttribute? uv1 = geometry.GetAttribute("uv1");
        BufferAttribute? index = geometry.Index;
        if (uv is { ItemSize: not 2 })
        {
            uv = null;
        }

        if (uv1 is { ItemSize: not 2 })
        {
            uv1 = null;
        }

        if (Removed(slot, ThreeAbi.AttrNormal, normal) || Removed(slot, ThreeAbi.AttrColor, color) ||
            Removed(slot, ThreeAbi.AttrUv, uv) || Removed(slot, ThreeAbi.AttrUv1, uv1) ||
            Removed(slot, ThreeAbi.AttrIndex, index))
        {
            // An attribute disappeared: the ABI can't delete one, so drop the native slot and re-send everything
            // (the release precedes the uploads inside one submit). The flag keeps re-emitting the release until a
            // submit commits it.
            slot.ReleasePending = true;
            slot.ResetUploads();
        }

        if (slot.ReleasePending)
        {
            writer.AddRelease(ThreeAbi.ReleaseGeometry, slot.Id);
            EnsureCapacity(ref _pendingSlotReleases, _pendingSlotReleaseCount + 1);
            _pendingSlotReleases[_pendingSlotReleaseCount++] = slot;
        }

        Stage(slot, ThreeAbi.AttrPosition, position, writer);
        if (normal is not null && normal.ItemSize == 3)
        {
            Stage(slot, ThreeAbi.AttrNormal, normal, writer);
        }

        if (color is not null && color.ItemSize is 3 or 4)
        {
            Stage(slot, ThreeAbi.AttrColor, color, writer);
        }

        // Plan F2b D5: both UV channels are staged (TANGENT stays reserved; r186 derives the frame).
        if (uv is not null)
        {
            Stage(slot, ThreeAbi.AttrUv, uv, writer);
        }

        if (uv1 is not null)
        {
            Stage(slot, ThreeAbi.AttrUv1, uv1, writer);
        }

        if (index is not null)
        {
            Stage(slot, ThreeAbi.AttrIndex, index, writer);
        }

        return true;
    }

    /// <summary>
    /// Writes a material record when <paramref name="record"/> differs from the last one sent for
    /// <paramref name="slot"/> (first sight, <c>Version</c>, colour, opacity, flags).
    /// </summary>
    internal void PrepareMaterial(MaterialSlot slot, in RaviaThreeMaterialRecord record, DrawListWriter writer)
    {
        if (slot.FrameStamp == Frame)
        {
            return;
        }

        slot.FrameStamp = Frame;
        if (slot.Sent && Same(in slot.Record, in record))
        {
            return;
        }

        *writer.AddMaterial() = record;
        EnsureCapacity(ref _pendingMaterials, _pendingMaterialCount + 1);
        _pendingMaterials[_pendingMaterialCount++] = slot;
        slot.Staged = record;
    }

    /// <summary>Resolves the staged upload data offsets into pointers (call once all staging is done).</summary>
    internal static void ResolveUploadPointers(DrawListWriter writer)
    {
        RaviaThreeUpload* uploads = writer.Uploads;
        for (int i = 0; i < writer.UploadCount; i++)
        {
            uploads[i].Data = (ulong)writer.StagingPointer((nuint)uploads[i].Data);
        }
    }

    /// <summary>
    /// Applies the outcome of a successful submit: commits material records, commits upload versions unless they were
    /// deferred, recycles released slot ids and resets every uploaded version when the resync epoch changed.
    /// </summary>
    internal void Commit(in RaviaThreeInfo info)
    {
        for (int i = 0; i < _pendingMaterialCount; i++)
        {
            MaterialSlot slot = _pendingMaterials[i]!;
            slot.Record = slot.Staged;
            slot.Sent = true;
            _pendingMaterials[i] = null;
        }

        _pendingMaterialCount = 0;
        CommitMaps();
        CommitTextures((info.Flags & ThreeAbi.InfoUploadsDeferred) != 0, info.TexturesRejected);
        ResumeReopens();
        for (int i = 0; i < _pendingSlotReleaseCount; i++)
        {
            _pendingSlotReleases[i]!.ReleasePending = false;
            _pendingSlotReleases[i] = null;
        }

        _pendingSlotReleaseCount = 0;
        if ((info.Flags & ThreeAbi.InfoUploadsDeferred) == 0)
        {
            for (int i = 0; i < _pendingUploadCount; i++)
            {
                ref PendingUpload u = ref _pendingUploads[i];
                u.Slot!.Attributes[u.Attribute] = u.Stamp;
                u.Slot = null;
            }
        }

        _pendingUploadCount = 0;
        RecycleSentReleases();
        _ = Resync(info.ResyncEpoch);
    }

    /// <summary>
    /// Drops the pending commits of a frame that did not reach the native renderer. Material records, upload versions
    /// and attribute-removal releases stay uncommitted, so the next frame re-sends them. With
    /// <paramref name="requeueReleases"/> (a failed submit) the queued releases go back to the front of the pending
    /// queue and their slot ids are not recycled: the native slots still hold the old buffers. Without it (no native
    /// renderer, nothing native exists) the ids are recycled.
    /// </summary>
    internal void Abandon(bool requeueReleases)
    {
        for (int i = 0; i < _pendingMaterialCount; i++)
        {
            if (requeueReleases)
            {
                // The native renderer may have applied the record before failing (materials are applied first):
                // re-send unconditionally, even if the material reverts to the last committed record.
                _pendingMaterials[i]!.Sent = false;
            }

            _pendingMaterials[i] = null;
        }

        for (int i = 0; i < _pendingUploadCount; i++)
        {
            _pendingUploads[i].Slot = null;
        }

        for (int i = 0; i < _pendingSlotReleaseCount; i++)
        {
            _pendingSlotReleases[i] = null;
        }

        _pendingMaterialCount = 0;
        _pendingUploadCount = 0;
        _pendingSlotReleaseCount = 0;
        AbandonMaps(requeueReleases);
        AbandonTextures();
        if (requeueReleases)
        {
            RequeueSentReleases();
        }
        else
        {
            RecycleSentReleases();
        }
    }

    /// <summary>
    /// Queues a release of <paramref name="slot"/> for the next submit (geometry/material <c>Dispose()</c>).
    /// Thread-safe; a disposed tracker ignores it.
    /// </summary>
    internal void EnqueueRelease(uint kind, RendererSlot slot)
    {
        bool wake;
        lock (_releaseLock)
        {
            wake = !_disposed && slot.LiveIndex >= 0 && _pendingReleaseCount == 0;
            EnqueueReleaseLocked(kind, slot);
        }

        if (wake) Renderer?.WakeFromAnyThread();
    }

    /// <summary>
    /// Forgets every uploaded version when the native resync epoch moved (device change or reset), so the next
    /// frame re-sends all geometry. Returns <see langword="true"/> when it changed.
    /// </summary>
    internal bool Resync(uint epoch)
    {
        if (epoch == ResyncEpoch)
        {
            return false;
        }

        ResyncEpoch = epoch;
        for (int i = 0; i < _geometries.Length; i++)
        {
            _geometries[i]?.ResetUploads();
        }

        ResetTextureResidency();
        MaxTextureDimension = DefaultMaxTextureDimension; // a new device: re-learn its limit
        return true;
    }

    private void EnqueueReleaseLocked(uint kind, RendererSlot slot)
    {
        // Already released (swept, disposed or unlinked): a second release would queue the id twice — two live
        // objects sharing one native slot, or a stale release blanking the slot after its id was reassigned. Weak
        // references clear before finalizers run, so a finalizer calling Dispose() can arrive after the sweep.
        if (_disposed || slot.LiveIndex < 0)
        {
            return;
        }

        if (kind == ThreeAbi.ReleaseGeometry && slot.Id < (uint)_geometries.Length &&
            ReferenceEquals(_geometries[slot.Id], slot))
        {
            _geometries[slot.Id] = null;
            LiveGeometrySlots--;
        }
        else if (slot is TextureSlot texture)
        {
            ForgetTextureSlot(texture);
        }

        RemoveLive(slot);

        EnsureCapacity(ref _pendingReleases, _pendingReleaseCount + 1);
        _pendingReleases[_pendingReleaseCount++] = new QueuedRelease(kind, slot.Id, slot as TextureSlot);
    }

    /// <summary>
    /// Releases a bounded, round-robin share of live slots whose geometry/material was collected (caller holds the
    /// release lock). A released slot is swap-removed, so the cursor re-checks the slot moved into its place.
    /// </summary>
    private void SweepCollectedLocked()
    {
        int count = _liveCount;
        if (count == 0 || _disposed)
        {
            return;
        }

        int budget = Math.Min(count, Math.Max(SweepMinimum, (count + SweepFrames - 1) / SweepFrames));
        for (int n = 0; n < budget && _liveCount > 0; n++)
        {
            if (_sweepCursor >= _liveCount)
            {
                _sweepCursor = 0;
            }

            RendererSlot slot = _live[_sweepCursor]!;
            if (slot.IsCollected)
            {
                EnqueueReleaseLocked(slot.ReleaseKind, slot);
            }
            else
            {
                _sweepCursor++;
            }
        }
    }

    /// <summary>Number of live slots (allocated, not released or unlinked) this tracker holds (tests).</summary>
    internal int LiveSlots => _liveCount;

    /// <summary>
    /// Stops accepting releases (the renderer was disposed) and unlinks every live slot from its geometry/material
    /// chain, so shared objects stop referencing (and growing chains with) disposed renderers. Like the rest of the
    /// chain bookkeeping it must not race a geometry/material <c>Dispose()</c> on another thread.
    /// </summary>
    internal void Dispose()
    {
        DisposeTextures();
        lock (_releaseLock)
        {
            _disposed = true;
            Array.Clear(_pendingReleases, 0, _pendingReleaseCount);
            _pendingReleaseCount = 0;
            for (int i = 0; i < _liveCount; i++)
            {
                RendererSlot slot = _live[i]!;
                slot.Unlink();
                slot.LiveIndex = -1;
                _live[i] = null;
            }

            _liveCount = 0;
            Array.Clear(_geometries);
            LiveGeometrySlots = 0;
        }
    }

    private static bool Removed(GeometrySlot slot, uint attr, BufferAttribute? current) =>
        current is null && slot.Attributes[attr].Present;

    private static bool Same(in RaviaThreeMaterialRecord a, in RaviaThreeMaterialRecord b)
    {
        fixed (RaviaThreeMaterialRecord* pa = &a)
        fixed (RaviaThreeMaterialRecord* pb = &b)
        {
            return new ReadOnlySpan<byte>(pa, sizeof(RaviaThreeMaterialRecord))
                .SequenceEqual(new ReadOnlySpan<byte>(pb, sizeof(RaviaThreeMaterialRecord)));
        }
    }

    private static void EnsureCapacity<T>(ref T[] array, int needed)
    {
        if (needed > array.Length)
        {
            int next = array.Length * 2;
            while (next < needed)
            {
                next *= 2;
            }

            Array.Resize(ref array, next);
        }
    }

    private void AddLive(RendererSlot slot)
    {
        lock (_releaseLock)
        {
            int needed = _liveCount + _pendingReleaseCount + _sentReleaseCount + 1;
            EnsureCapacity(ref _pendingReleases, needed);
            EnsureCapacity(ref _sentReleases, needed);
            EnsureCapacity(ref _live, _liveCount + 1);
            slot.LiveIndex = _liveCount;
            _live[_liveCount++] = slot;
        }
    }

    /// <summary>Swap-removes <paramref name="slot"/> from the live table (caller holds the release lock).</summary>
    private void RemoveLive(RendererSlot slot)
    {
        int index = slot.LiveIndex;
        if (index < 0 || index >= _liveCount || !ReferenceEquals(_live[index], slot))
        {
            return;
        }

        RendererSlot last = _live[--_liveCount]!;
        _live[index] = last;
        last.LiveIndex = index;
        _live[_liveCount] = null;
        slot.LiveIndex = -1;
    }

    /// <summary>Puts the releases of a failed submit back at the front of the pending queue (ids not recycled).</summary>
    private void RequeueSentReleases()
    {
        if (_sentReleaseCount == 0)
        {
            return;
        }

        for (int i = 0; i < _sentReleaseCount; i++)
        {
            if (_sentReleases[i].Texture is { } texture)
            {
                RequeuedTexture(texture);
            }
        }

        lock (_releaseLock)
        {
            if (!_disposed)
            {
                EnsureCapacity(ref _pendingReleases, _pendingReleaseCount + _sentReleaseCount);
                Array.Copy(_pendingReleases, 0, _pendingReleases, _sentReleaseCount, _pendingReleaseCount);
                Array.Copy(_sentReleases, 0, _pendingReleases, 0, _sentReleaseCount);
                _pendingReleaseCount += _sentReleaseCount;
            }
        }

        Array.Clear(_sentReleases, 0, _sentReleaseCount);
        _sentReleaseCount = 0;
    }

    private void RecycleSentReleases()
    {
        for (int i = 0; i < _sentReleaseCount; i++)
        {
            QueuedRelease r = _sentReleases[i];
            switch (r.Kind)
            {
                case ThreeAbi.ReleaseGeometry:
                    _freeGeometryIds.Push(r.Slot);
                    break;
                case ThreeAbi.ReleaseMaterial:
                    _freeMaterialIds.Push(r.Slot);
                    break;
                default:
                    if (!r.KeepSlot) ReleasedTexture(r);
                    else if (r.Texture is { Resident: false } released) DropBytes(released);
                    break;
            }

            _sentReleases[i] = default;
        }

        _sentReleaseCount = 0;
    }

    private void Stage(GeometrySlot slot, uint attr, BufferAttribute attribute, DrawListWriter writer)
    {
        if (slot.Attributes[attr].Matches(attribute))
        {
            return;
        }

        int count = attribute.Count;
        int itemSize = attribute.ItemSize;
        RaviaThreeUpload record = new()
        {
            Geometry = slot.Id,
            Attribute = attr,
            ItemSize = (uint)itemSize,
            Count = (uint)count,
            Version = (uint)attribute.Version,
        };
        if (attr == ThreeAbi.AttrIndex)
        {
            if (itemSize != 1)
            {
                WarnLayout();
                return;
            }

            if (attribute is Uint16BufferAttribute u16)
            {
                record.Component = ThreeAbi.ComponentU16;
                record.ByteLen = (ulong)count * 2;
                nuint offset = writer.Stage((nuint)record.ByteLen);
                u16.Array.AsSpan(0, count).CopyTo(new Span<ushort>(writer.StagingPointer(offset), count));
                record.Data = offset;
            }
            else
            {
                record.Component = ThreeAbi.ComponentU32;
                record.ByteLen = (ulong)count * 4;
                nuint offset = writer.Stage((nuint)record.ByteLen);
                var dst = new Span<uint>(writer.StagingPointer(offset), count);
                if (attribute is Uint32BufferAttribute u32)
                {
                    u32.Array.AsSpan(0, count).CopyTo(dst);
                }
                else
                {
                    for (int i = 0; i < count; i++)
                    {
                        dst[i] = (uint)attribute.ReadIndex(i);
                    }
                }

                record.Data = offset;
            }
        }
        else
        {
            int floats = count * itemSize;
            record.Component = ThreeAbi.ComponentF32;
            record.ByteLen = (ulong)floats * 4;
            nuint offset = writer.Stage((nuint)record.ByteLen);
            var dst = new Span<float>(writer.StagingPointer(offset), floats);
            if (attribute is Float32BufferAttribute f32)
            {
                f32.Array.AsSpan(0, floats).CopyTo(dst);
            }
            else
            {
                // Interleaved / integer attributes: de-interleave and convert (normalized values honoured).
                for (int i = 0; i < count; i++)
                {
                    for (int c = 0; c < itemSize; c++)
                    {
                        dst[(i * itemSize) + c] = attribute.GetComponent(i, c);
                    }
                }
            }

            record.Data = offset;
        }

        *writer.AddUpload() = record;
        EnsureCapacity(ref _pendingUploads, _pendingUploadCount + 1);
        _pendingUploads[_pendingUploadCount++] = new PendingUpload
        {
            Slot = slot,
            Attribute = (int)attr,
            Stamp = slot.Attributes[attr].Capture(attribute),
        };
    }

    private static void WarnLayout()
    {
        if (!s_warnedAttributeLayout)
        {
            s_warnedAttributeLayout = true;
            Debug.WriteLine("THREE.WebGPURenderer: an index attribute with itemSize != 1 is not supported; the mesh is drawn non-indexed.");
        }
    }

    /// <summary>A queued slot release; texture releases carry their slot so the budget bytes are returned when applied.</summary>
    [StructLayout(LayoutKind.Auto)]
    private readonly record struct QueuedRelease(uint Kind, uint Slot, TextureSlot? Texture, bool KeepSlot = false);

    /// <summary>An upload whose version is committed after the submit consumed it.</summary>
    [StructLayout(LayoutKind.Auto)]
    private struct PendingUpload
    {
        public GeometrySlot? Slot;
        public int Attribute;
        public AttributeStamp Stamp;
    }
}
