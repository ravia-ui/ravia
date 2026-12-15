namespace Ravia;

/// <summary>
/// Flat, zero-GC, frame-pruned table mapping fragment element event keys
/// (<see cref="ComponentId"/>, <c>stableKey</c>, <c>eventSlotId</c>, <see cref="UiEventKind"/>)
/// to blittable <see cref="UiCommand"/> targets (zero managed references, zero leaks on unmount).
/// </summary>
public sealed class ContextCommandTable
{
    private const int InitialCapacity = 8;

    private struct Entry
    {
        public bool Active;
        public ComponentId OwnerId;
        public uint StableKey;
        public ushort SlotId;
        public UiEventKind EventKind;
        public UiCommand Command;
        public uint LastVisitedFrame;
        public ulong LastBindSeq;
    }

    private Entry[] _entries = new Entry[InitialCapacity];
    private int _count;
    private ulong _bindSeq;

    internal ulong CurrentBindSeq => _bindSeq;

    /// <summary>Number of currently active bound context commands.</summary>
    public int ActiveCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _count; i++)
            {
                if (_entries[i].Active)
                {
                    n++;
                }
            }

            return n;
        }
    }

    /// <summary>Binds or updates a <see cref="UiCommand"/> for the active render frame (0 B steady-state GC).</summary>
    internal void Bind(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        UiCommand command,
        uint currentFrame)
    {
        if (!ownerId.IsValid || slotId == 0 || !command.IsValid)
        {
            return;
        }

        int freeSlot = -1;
        for (int i = 0; i < _count; i++)
        {
            ref Entry e = ref _entries[i];
            if (!e.Active)
            {
                if (freeSlot < 0)
                {
                    freeSlot = i;
                }

                continue;
            }

            if (e.OwnerId.Value == ownerId.Value &&
                e.StableKey == stableKey &&
                e.SlotId == slotId &&
                e.EventKind == kind)
            {
                e.Command = command;
                e.LastVisitedFrame = currentFrame;
                e.LastBindSeq = ++_bindSeq;
                return;
            }
        }

        int idx = freeSlot >= 0 ? freeSlot : AllocateSlot();
        _entries[idx] = new Entry
        {
            Active = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            SlotId = slotId,
            EventKind = kind,
            Command = command,
            LastVisitedFrame = currentFrame,
            LastBindSeq = ++_bindSeq,
        };
    }

    /// <summary>Resolves the bound <see cref="UiCommand"/> for an incoming event (0 B GC).</summary>
    internal bool TryResolve(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        out UiCommand command)
    {
        for (int i = 0; i < _count; i++)
        {
            ref readonly Entry e = ref _entries[i];
            if (e.Active &&
                e.OwnerId.Value == ownerId.Value &&
                e.StableKey == stableKey &&
                e.SlotId == slotId &&
                e.EventKind == kind)
            {
                command = e.Command;
                return true;
            }
        }

        command = default;
        return false;
    }

    /// <summary>Marks entries authored by or targeting a memoized component as visited for <paramref name="currentFrame"/>.</summary>
    internal void TouchForComponent(ComponentId componentId, uint currentFrame)
    {
        for (int i = 0; i < _count; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.Active && (e.OwnerId.Value == componentId.Value || e.Command.Target.Value == componentId.Value))
            {
                e.LastVisitedFrame = currentFrame;
            }
        }
    }

    /// <summary>Releases all bindings authored by or targeting <paramref name="componentId"/> on unmount.</summary>
    internal void ReleaseForComponent(ComponentId componentId)
    {
        for (int i = 0; i < _count; i++)
        {
            ref Entry e = ref _entries[i];
            if (e.Active && (e.OwnerId.Value == componentId.Value || e.Command.Target.Value == componentId.Value))
            {
                e = default;
            }
        }
    }

    /// <summary>Prunes bindings not visited during <paramref name="currentFrame"/>.</summary>
    internal void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].Active && _entries[i].LastVisitedFrame != currentFrame)
            {
                _entries[i] = default;
            }
        }
    }

    internal void RollbackFromBindSeq(ulong bindSeqBefore)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_entries[i].Active && _entries[i].LastBindSeq > bindSeqBefore)
            {
                _entries[i] = default;
            }
        }
    }

    /// <summary>Clears all entries.</summary>
    internal void Clear()
    {
        Array.Clear(_entries, 0, _count);
        _count = 0;
    }

    private int AllocateSlot()
    {
        if (_count == _entries.Length)
        {
            Array.Resize(ref _entries, _entries.Length * 2);
        }

        return _count++;
    }
}

/// <summary>
/// Flat, zero-GC table tracking components (such as built-in <c>&lt;Video&gt;</c>) whose layout depends
/// on their measured container box, dirtying only changed owners during the bounded pre-present settle pass.
/// </summary>
internal sealed class LayoutSettleWaiterTable
{
    private const int InitialCapacity = 4;
    private const float SizeEpsilon = 0.5f;

    private struct Waiter
    {
        public bool Active;
        public bool HasActual;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint NodeIndex;
        public float ExpectedWidth;
        public float ExpectedHeight;
        public LayoutBox ActualBox;
        public uint LastVisitedFrame;
    }

    private Waiter[] _waiters = new Waiter[InitialCapacity];
    private int _count;

    public bool HasAnyWaiters
    {
        get
        {
            for (int i = 0; i < _count; i++)
            {
                if (_waiters[i].Active)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public bool HasUnsettledWaiters
    {
        get
        {
            for (int i = 0; i < _count; i++)
            {
                if (_waiters[i].Active && !_waiters[i].HasActual)
                {
                    return true;
                }
            }

            return false;
        }
    }

    public void Register(
        ComponentId ownerId,
        uint nodeIndex,
        float expectedWidth,
        float expectedHeight,
        uint currentFrame,
        uint stableKey = 0u)
    {
        if (!ownerId.IsValid || nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        int freeSlot = -1;
        for (int i = 0; i < _count; i++)
        {
            ref Waiter w = ref _waiters[i];
            if (!w.Active)
            {
                if (freeSlot < 0)
                {
                    freeSlot = i;
                }

                continue;
            }

            if (w.OwnerId.Value == ownerId.Value && w.StableKey == stableKey)
            {
                w.NodeIndex = nodeIndex;
                w.ExpectedWidth = expectedWidth;
                w.ExpectedHeight = expectedHeight;
                w.LastVisitedFrame = currentFrame;
                return;
            }
        }

        int idx = freeSlot >= 0 ? freeSlot : AllocateSlot();
        _waiters[idx] = new Waiter
        {
            Active = true,
            OwnerId = ownerId,
            StableKey = stableKey,
            NodeIndex = nodeIndex,
            ExpectedWidth = expectedWidth,
            ExpectedHeight = expectedHeight,
            LastVisitedFrame = currentFrame,
        };
    }

    public bool TryGetActualSize(ComponentId ownerId, out float width, out float height, uint stableKey = 0u)
    {
        if (TryGetActualBox(ownerId, out LayoutBox box, stableKey))
        {
            width = box.Width;
            height = box.Height;
            return true;
        }

        width = 0f;
        height = 0f;
        return false;
    }

    public bool TryGetActualBox(ComponentId ownerId, out LayoutBox box, uint stableKey = 0u)
    {
        for (int i = 0; i < _count; i++)
        {
            ref readonly Waiter w = ref _waiters[i];
            if (w.Active && w.HasActual && w.OwnerId.Value == ownerId.Value && w.StableKey == stableKey)
            {
                box = w.ActualBox;
                return true;
            }
        }

        box = default;
        return false;
    }

    public bool HasWaiterForNode(uint nodeIndex, uint currentFrame)
    {
        for (int i = 0; i < _count; i++)
        {
            ref readonly Waiter w = ref _waiters[i];
            if (w.Active && w.LastVisitedFrame == currentFrame && w.NodeIndex == nodeIndex)
            {
                return true;
            }
        }

        return false;
    }

    public bool UpdateActualBox(ComponentId ownerId, uint stableKey, in LayoutBox box, ComponentHost host)
    {
        for (int i = 0; i < _count; i++)
        {
            ref Waiter w = ref _waiters[i];
            if (!w.Active || w.OwnerId.Value != ownerId.Value || w.StableKey != stableKey)
            {
                continue;
            }

            if (box.Width <= SizeEpsilon && box.Height <= SizeEpsilon)
            {
                w.ActualBox = box;
                w.HasActual = true;
                w.ExpectedWidth = box.Width;
                w.ExpectedHeight = box.Height;
                return false;
            }

            bool posChanged = !w.HasActual ||
                MathF.Abs(box.X - w.ActualBox.X) > SizeEpsilon ||
                MathF.Abs(box.Y - w.ActualBox.Y) > SizeEpsilon;
            bool sizeChanged =
                MathF.Abs(box.Width - w.ExpectedWidth) > SizeEpsilon ||
                MathF.Abs(box.Height - w.ExpectedHeight) > SizeEpsilon;
            w.ActualBox = box;
            w.HasActual = true;
            if (posChanged || sizeChanged)
            {
                w.ExpectedWidth = box.Width;
                w.ExpectedHeight = box.Height;
                host.MarkComponentDirty(w.OwnerId);
                return true;
            }

            return false;
        }

        return false;
    }

    public bool Evaluate(FrameArena arena, ComponentHost host, uint currentFrame)
    {
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        bool dirtiedAny = false;
        for (int i = 0; i < _count; i++)
        {
            ref Waiter w = ref _waiters[i];
            if (!w.Active || w.LastVisitedFrame != currentFrame)
            {
                continue;
            }

            if (w.NodeIndex >= (uint)boxes.Length)
            {
                continue;
            }

            ref readonly LayoutBox box = ref boxes[(int)w.NodeIndex];
            if (box.Width <= SizeEpsilon && box.Height <= SizeEpsilon)
            {
                // Node is collapsed or occluded under DisplayMode.None (e.g. an inactive NavHost
                // back-stack route). Mark settled without dirtying the owner so controls that cache
                // their last visible (> 1pt) layout box never spin in an infinite dirty loop.
                w.ActualBox = box;
                w.HasActual = true;
                w.ExpectedWidth = box.Width;
                w.ExpectedHeight = box.Height;
                continue;
            }

            bool xChanged = w.HasActual && MathF.Abs(box.X - w.ActualBox.X) > SizeEpsilon;
            w.ActualBox = box;
            w.HasActual = true;
            if (xChanged ||
                MathF.Abs(box.Width - w.ExpectedWidth) > SizeEpsilon ||
                MathF.Abs(box.Height - w.ExpectedHeight) > SizeEpsilon)
            {
                w.ExpectedWidth = box.Width;
                w.ExpectedHeight = box.Height;
                host.MarkComponentDirty(w.OwnerId);
                dirtiedAny = true;
            }
        }

        return dirtiedAny;
    }

    public void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        for (int i = 0; i < _count; i++)
        {
            ref Waiter w = ref _waiters[i];
            if (w.Active && w.OwnerId.Value == ownerId.Value)
            {
                w.NodeIndex = (uint)((long)w.NodeIndex + nodeDelta);
                w.LastVisitedFrame = currentFrame;
            }
        }
    }

    public void ReleaseForComponent(ComponentId ownerId)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_waiters[i].Active && _waiters[i].OwnerId.Value == ownerId.Value)
            {
                _waiters[i] = default;
            }
        }
    }

    public void PruneUnvisited(uint currentFrame)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_waiters[i].Active && _waiters[i].LastVisitedFrame != currentFrame)
            {
                _waiters[i] = default;
            }
        }
    }

    public void RollbackNodesFrom(uint minNodeIndex, uint currentFrame)
    {
        if (_count == 0 || currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _count; i++)
        {
            if (_waiters[i].Active &&
                _waiters[i].LastVisitedFrame == currentFrame &&
                _waiters[i].NodeIndex != ElementNode.NoneIndex &&
                _waiters[i].NodeIndex >= minNodeIndex)
            {
                _waiters[i] = default;
            }
        }
    }

    public void Clear()
    {
        Array.Clear(_waiters, 0, _count);
        _count = 0;
    }

    private int AllocateSlot()
    {
        if (_count == _waiters.Length)
        {
            Array.Resize(ref _waiters, _waiters.Length * 2);
        }

        return _count++;
    }
}
