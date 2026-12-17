namespace Ravia;

/// <summary>
/// Flat generational table managing mounted <c>&lt;NativeHost&gt;</c> (and DRM <c>&lt;Video&gt;</c>)
/// underlay slots, computing hierarchical ancestor clip rects from <see cref="FrameArena"/>, and
/// preserving slot identity across memoized subtrees and Hot Reload (0 B steady-state GC).
/// </summary>
public sealed class NativeHostSlotTable
{
    private const int InitialCapacity = 4;

    internal struct NativeHostSlot
    {
        public bool Active;
        public uint HostId;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public uint LastVisitedFrame;
        public INativeHostSurface? Surface;
        public bool AttachedToBackend;
        public bool HasLastPlacement;
        public NativeHostPlacement LastPlacement;
    }

    private NativeHostSlot[] _slots = new NativeHostSlot[InitialCapacity];
    private int _slotCount;
    private int _activeCount;
    private uint _nextHostId = 1;
    private bool _hasVisibleSlots;
    private NativeHostManager? _manager;
    private uint _backendEpoch = 1u;

    // Reusable zero-GC parent-index scratch array for hierarchical clip-rect computation.
    private uint[] _parentIndices = Array.Empty<uint>();

    /// <summary>True when at least one <c>&lt;NativeHost&gt;</c> slot is mounted.</summary>
    public bool HasAnySlots => _activeCount > 0;

    /// <summary>True when at least one mounted <c>&lt;NativeHost&gt;</c> has a non-empty clipped visible rect.</summary>
    public bool HasVisibleSlots => _hasVisibleSlots;

    /// <summary>True when an attached <see cref="NativeHostManager"/> currently has a live <see cref="INativeHostBackend"/>.</summary>
    internal bool HasActiveBackend => _manager is { Backend: not null };

    /// <summary>Monotonic non-zero epoch bumped whenever the attached manager or its platform backend changes.</summary>
    internal uint BackendEpoch => _backendEpoch;

    internal Span<NativeHostSlot> SlotsSpan => _slots.AsSpan(0, _slotCount);

    internal void BumpBackendEpoch()
    {
        unchecked
        {
            _backendEpoch++;
            if (_backendEpoch == 0u)
            {
                _backendEpoch = 1u;
            }
        }
    }

    internal void AttachManager(NativeHostManager? manager)
    {
        if (ReferenceEquals(_manager, manager))
        {
            return;
        }

        if (_manager is not null)
        {
            DetachAllFromBackend(_manager);
        }

        _manager = manager;
        BumpBackendEpoch();
    }

    internal uint AcquireForRender(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        INativeHostSurface? surface,
        uint currentFrame)
    {
        int slotIdx = FindSlot(ownerId, stableKey);
        if (slotIdx < 0)
        {
            slotIdx = AllocateSlot();
            ref NativeHostSlot created = ref _slots[slotIdx];
            created = default;
            created.Active = true;
            created.HostId = _nextHostId++;
            if (_nextHostId == 0)
            {
                _nextHostId = 1;
            }

            created.OwnerId = ownerId;
            created.StableKey = stableKey;
            _activeCount++;
        }

        ref NativeHostSlot slot = ref _slots[slotIdx];
        slot.NodeIndex = nodeIndex;
        slot.LastVisitedFrame = currentFrame;

        if (!ReferenceEquals(slot.Surface, surface))
        {
            if (slot.AttachedToBackend && slot.Surface is not null && _manager is not null)
            {
                _manager.EnqueuePendingDetach(slot.HostId, slot.Surface);
                slot.AttachedToBackend = false;
            }

            slot.Surface = surface;
            slot.HasLastPlacement = false;
        }

        return slot.HostId;
    }

    internal void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            ref NativeHostSlot slot = ref _slots[i];
            if (!slot.Active || slot.OwnerId != ownerId)
            {
                continue;
            }

            slot.NodeIndex = (uint)((long)slot.NodeIndex + nodeDelta);
            slot.LastVisitedFrame = currentFrame;
        }
    }

    internal void ReleaseForComponent(ComponentId ownerId)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId == ownerId)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }

        if (_activeCount == 0)
        {
            _hasVisibleSlots = false;
        }
    }

    internal void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && _slots[i].LastVisitedFrame != currentFrame)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }

        if (_activeCount == 0)
        {
            _hasVisibleSlots = false;
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_activeCount == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active &&
                _slots[i].LastVisitedFrame == currentFrame &&
                _slots[i].NodeIndex != ElementNode.NoneIndex &&
                _slots[i].NodeIndex >= minNodeIndex)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }

        if (_activeCount == 0)
        {
            _hasVisibleSlots = false;
        }
    }

    internal void Clear()
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active)
            {
                DeactivateSlot(ref _slots[i]);
            }
        }

        _slotCount = 0;
        _activeCount = 0;
        _hasVisibleSlots = false;
    }

    internal void DetachAllFromBackend(NativeHostManager manager)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            ref NativeHostSlot slot = ref _slots[i];
            if (slot.Active && slot.AttachedToBackend && slot.Surface is not null)
            {
                manager.EnqueuePendingDetach(slot.HostId, slot.Surface);
                slot.AttachedToBackend = false;
                slot.HasLastPlacement = false;
            }
        }

        _hasVisibleSlots = false;
    }

    internal void SetHasVisibleSlots(bool hasVisible) => _hasVisibleSlots = hasVisible;

    /// <summary>
    /// Builds a flat parent-index table in-place (zero steady-state GC) so each <c>&lt;NativeHost&gt;</c>
    /// can intersect ancestor <see cref="OverflowMode.Clip"/> / <see cref="OverflowMode.Scroll"/> bounds.
    /// </summary>
    internal ReadOnlySpan<uint> BuildParentIndices(ReadOnlySpan<ElementNode> nodes)
    {
        int count = nodes.Length;
        if (_parentIndices.Length < count)
        {
            _parentIndices = new uint[Math.Max(count, 64)];
        }

        Span<uint> parents = _parentIndices.AsSpan(0, count);
        parents.Fill(ElementNode.NoneIndex);

        for (int i = 0; i < count; i++)
        {
            uint child = nodes[i].FirstChildIndex;
            while (child != ElementNode.NoneIndex && child < (uint)count)
            {
                parents[(int)child] = (uint)i;
                child = nodes[(int)child].NextSiblingIndex;
            }
        }

        return parents;
    }

    private void DeactivateSlot(ref NativeHostSlot slot)
    {
        if (slot.AttachedToBackend && slot.Surface is not null && _manager is not null)
        {
            _manager.EnqueuePendingDetach(slot.HostId, slot.Surface);
        }

        slot = default;
        _activeCount--;
    }

    private int FindSlot(ComponentId ownerId, uint stableKey)
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId == ownerId && _slots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private int AllocateSlot()
    {
        for (int i = 0; i < _slotCount; i++)
        {
            if (!_slots[i].Active)
            {
                return i;
            }
        }

        if (_slotCount == _slots.Length)
        {
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        return _slotCount++;
    }
}
