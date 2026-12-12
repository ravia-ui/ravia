using System.Runtime.ExceptionServices;

namespace Ravia;

/// <summary>
/// Flat, zero-GC per-node <c>&lt;GpuViewport&gt;</c> state table owned by <see cref="ComponentHost"/>.
/// Tracks mounted <see cref="IGpuViewport"/> bindings, native offscreen handles, last rendered
/// physical dimensions, per-slot dirty/redraw bits, and safe reparenting across frames.
/// </summary>
public sealed class GpuViewportSlotTable
{
    private const int InitialCapacity = 16;

    internal struct ViewportSlot
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public uint LastVisitedFrame;
        public IGpuViewport? Viewport;
        public GpuViewportOptions Options;
        public GpuViewportHandle Handle;
        public uint AllocatedWidthPx;
        public uint AllocatedHeightPx;
        public uint DesiredWidthPx;
        public uint DesiredHeightPx;
        public float LastLogicalWidth;
        public float LastLogicalHeight;
        public float LastDpiScale;
        public bool NeedsRender;
        public bool TexturePurged;
        public bool IsZeroSized;
        public bool BudgetExceeded;
        public bool DirtyInLastCachedRedraw;
        public bool HasExternalBacking;

        // Native producer attachment: valid only while both match the live handle and device epoch,
        // so handle recreation (options change, device loss, rebind) implicitly requires a re-attach.
        public GpuViewportHandle AttachedProducerHandle;
        public uint AttachedProducerEpoch;
    }

    private ViewportSlot[] _slots = new ViewportSlot[InitialCapacity];
    private int _count;
    private GpuViewportManager? _manager;

    /// <summary>True when at least one active <c>&lt;GpuViewport&gt;</c> slot is mounted.</summary>
    public bool HasAnySlots => Volatile.Read(ref _count) > 0;

    /// <summary>Number of currently active <c>&lt;GpuViewport&gt;</c> slots.</summary>
    public int ActiveCount => _count;

    /// <summary>True when any mounted viewport has <see cref="IGpuViewport.WantsAnimationTick"/> enabled.</summary>
    public bool HasActiveAnimations
    {
        get
        {
            if (_count == 0)
            {
                return false;
            }

            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active && _slots[i].Viewport is { WantsAnimationTick: true })
                {
                    return true;
                }
            }

            return false;
        }
    }

    internal bool HasSlotAwaitingCapacity()
    {
        if (_count == 0)
        {
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref readonly ViewportSlot slot = ref _slots[i];
            if (slot.Active &&
                !slot.IsZeroSized &&
                (slot.BudgetExceeded || !slot.Handle.IsValid || slot.AllocatedWidthPx == 0 || slot.AllocatedHeightPx == 0 || slot.TexturePurged))
            {
                return true;
            }
        }

        return false;
    }

    internal void AttachManager(GpuViewportManager? manager)
    {
        GpuViewportManager? previous = _manager;
        if (ReferenceEquals(previous, manager))
        {
            return;
        }

        if (previous is not null)
        {
            Exception? firstError = null;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (!_slots[i].Active || !_slots[i].Handle.IsValid)
                {
                    continue;
                }

                GpuViewportHandle oldHandle = _slots[i].Handle;
                _slots[i].Handle = GpuViewportHandle.None;
                _slots[i].AllocatedWidthPx = 0;
                _slots[i].AllocatedHeightPx = 0;
                _slots[i].NeedsRender = true;
                try
                {
                    previous.DestroyViewportHandle(oldHandle);
                }
                catch (Exception ex)
                {
                    firstError ??= ex;
                }
            }

            if (firstError is not null)
            {
                // Keep `_manager == previous` so the host and slot table stay consistent and the caller
                // can retry AttachManager once `previous` finishes draining failed handle destructions.
                ExceptionDispatchInfo.Capture(firstError).Throw();
            }

            // Ensure any handles previously deferred on `previous` are confirmed destroyed before detaching.
            previous.DrainPendingDestroysForDetach();

            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active)
                {
                    _slots[i].Viewport?.AttachInvalidationHost(null);
                }
            }

            previous.BindSlotTable(null);
        }

        _manager = manager;
        if (manager is not null)
        {
            manager.BindSlotTable(this);
            bool anyActive = false;
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].Active && _slots[i].Viewport is not null)
                {
                    _slots[i].Viewport!.AttachInvalidationHost(manager);
                    _slots[i].NeedsRender = true;
                    anyActive = true;
                }
            }

            if (anyActive)
            {
                manager.RequestRedraw();
            }
        }
    }

    internal int AcquireForRender(
        ComponentId ownerId,
        uint stableKey,
        uint nodeIndex,
        IGpuViewport? viewport,
        uint currentFrame,
        out GpuViewportHandle existingHandle)
    {
        if (viewport is null)
        {
            // If a previously non-null slot became null, release it immediately.
            int staleIdx = FindSlotIndex(ownerId.Value, stableKey);
            if (staleIdx >= 0)
            {
                ReleaseSlotAt(staleIdx);
            }

            existingHandle = GpuViewportHandle.None;
            return -1;
        }

        GpuViewportOptions options = viewport.Options;
        int existingIdx = FindSlotIndex(ownerId.Value, stableKey);
        if (existingIdx >= 0)
        {
            ref ViewportSlot existing = ref _slots[existingIdx];
            bool instanceChanged = !ReferenceEquals(existing.Viewport, viewport);
            bool optionsChanged = existing.Options != options;

            if (instanceChanged || optionsChanged)
            {
                IGpuViewport? oldViewport = existing.Viewport;
                GpuViewportHandle oldHandle = existing.Handle;
                existing.Handle = GpuViewportHandle.None;
                existing.Viewport = viewport;
                existing.Options = options;
                existing.AllocatedWidthPx = 0;
                existing.AllocatedHeightPx = 0;
                existing.NeedsRender = true;
                existing.TexturePurged = false;
                existing.BudgetExceeded = false;

                if (instanceChanged && oldViewport is not null && !IsViewportBoundElsewhere(oldViewport, existingIdx))
                {
                    oldViewport.AttachInvalidationHost(null);
                }

                if (instanceChanged && _manager is not null)
                {
                    viewport.AttachInvalidationHost(_manager);
                }

                if (oldHandle.IsValid)
                {
                    _manager?.DestroyViewportHandle(oldHandle);
                }
            }

            existing.NodeIndex = nodeIndex;
            existing.LastVisitedFrame = currentFrame;
            existingHandle = existing.Handle;
            return existingIdx;
        }

        int freeIdx = -1;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                freeIdx = i;
                break;
            }
        }

        if (freeIdx < 0)
        {
            freeIdx = _slots.Length;
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        _slots[freeIdx] = new ViewportSlot
        {
            Active = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            NodeIndex = nodeIndex,
            LastVisitedFrame = currentFrame,
            Viewport = viewport,
            Options = options,
            Handle = GpuViewportHandle.None,
            NeedsRender = true,
        };
        _count++;

        if (_manager is not null)
        {
            viewport.AttachInvalidationHost(_manager);
        }

        existingHandle = GpuViewportHandle.None;
        return freeIdx;
    }

    internal Span<ViewportSlot> SlotsSpan => _slots.AsSpan();

    internal void MarkAllActiveDirty()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active)
            {
                _slots[i].NeedsRender = true;
            }
        }
    }

    internal void MarkAllTexturesPurged()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active)
            {
                _slots[i].AllocatedWidthPx = 0;
                _slots[i].AllocatedHeightPx = 0;
                _slots[i].TexturePurged = true;
                _slots[i].BudgetExceeded = false;
                _slots[i].HasExternalBacking = false;
                _slots[i].NeedsRender = true;
            }
        }
    }

    internal void NotifyDeviceLost()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                continue;
            }

            _slots[i].Handle = GpuViewportHandle.None;
            _slots[i].AllocatedWidthPx = 0;
            _slots[i].AllocatedHeightPx = 0;
            _slots[i].TexturePurged = false;
            _slots[i].BudgetExceeded = false;
            _slots[i].HasExternalBacking = false;
            _slots[i].NeedsRender = true;
            _slots[i].Viewport?.OnGpuDeviceLost();
        }
    }

    internal void MoveAllHandlesToPendingDestroy(GpuViewportManager manager)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                continue;
            }

            GpuViewportHandle handle = _slots[i].Handle;
            _slots[i].Handle = GpuViewportHandle.None;
            _slots[i].AllocatedWidthPx = 0;
            _slots[i].AllocatedHeightPx = 0;
            _slots[i].NeedsRender = true;
            if (handle.IsValid)
            {
                manager.QueueHandleForDestroy(handle);
            }
        }
    }

    internal bool TickAll(float deltaTimeSeconds)
    {
        if (_count == 0)
        {
            return false;
        }

        bool ticked = false;
        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].Active)
            {
                continue;
            }

            IGpuViewport? vp = _slots[i].Viewport;
            if (vp is { WantsAnimationTick: true })
            {
                vp.Tick(deltaTimeSeconds);
                ticked = true;
            }
        }

        return ticked;
    }

    internal void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ViewportSlot slot = ref _slots[i];
            if (!slot.Active || slot.OwnerId.Value != ownerId.Value)
            {
                continue;
            }

            if (slot.NodeIndex != ElementNode.NoneIndex)
            {
                long rebased = slot.NodeIndex + nodeDelta;
                slot.NodeIndex = rebased >= 0 ? (uint)rebased : ElementNode.NoneIndex;
            }

            slot.LastVisitedFrame = currentFrame;
        }
    }

    internal void PruneUnvisited(uint currentFrame)
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].LastVisitedFrame != currentFrame)
            {
                ReleaseSlotAt(i);
            }
        }
    }

    internal void ReleaseForComponent(ComponentId ownerId)
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active && _slots[i].OwnerId.Value == ownerId.Value)
            {
                ReleaseSlotAt(i);
            }
        }
    }

    internal void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_count == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active &&
                _slots[i].LastVisitedFrame == currentFrame &&
                _slots[i].NodeIndex != ElementNode.NoneIndex &&
                _slots[i].NodeIndex >= minNodeIndex)
            {
                ReleaseSlotAt(i);
            }
        }
    }

    /// <summary>Releases all mounted viewport slots and destroys their native offscreen handles.</summary>
    public void Clear()
    {
        if (_count == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].Active)
            {
                ReleaseSlotAt(i);
            }
        }
    }

    private void ReleaseSlotAt(int index)
    {
        ref ViewportSlot slot = ref _slots[index];
        IGpuViewport? vp = slot.Viewport;
        GpuViewportHandle handle = slot.Handle;

        slot = default;
        _count--;

        if (vp is not null && !IsViewportBoundElsewhere(vp, index))
        {
            vp.AttachInvalidationHost(null);
        }

        if (handle.IsValid)
        {
            _manager?.DestroyViewportHandle(handle);
        }
    }

    private bool IsViewportBoundElsewhere(IGpuViewport viewport, int excludeIndex)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (i != excludeIndex && _slots[i].Active && ReferenceEquals(_slots[i].Viewport, viewport))
            {
                return true;
            }
        }

        return false;
    }

    private int FindSlotIndex(uint componentId, uint stableKey)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            ref ViewportSlot slot = ref _slots[i];
            if (slot.Active && slot.OwnerId.Value == componentId && slot.StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }
}
