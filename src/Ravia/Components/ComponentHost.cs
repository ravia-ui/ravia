using System.Diagnostics.CodeAnalysis;

namespace Ravia;

/// <summary>
/// Flat array-backed, ABA-safe generational component registry supporting zero-GC steady-state
/// child reconciliation, event dispatch, and memoization-safe subtree pruning.
/// </summary>
/// <remarks>
/// Slot <c>0</c> is reserved as sentinel. Active slots <c>1..N</c> use 16-bit generational
/// counters so stale <see cref="ComponentId"/> handles never alias newly mounted components.
/// Not thread-safe; use only on the owning UI thread.
/// </remarks>
public sealed class ComponentHost : IComponentHost
{
    private const int InitialCapacity = 64;
    private const int MaxSlots = ushort.MaxValue;

    private ComponentEntry[] _entries;
    private int _allocatedSlots; // Highest 1-based slot allocated so far.
    private int _freeListHead;   // 0 = empty free list; otherwise slot index.
    private int _activeCount;
    private int _dirtyCount;
    private uint _currentFrame;
    private ComponentId _rootId;

    /// <summary>Creates a new <see cref="ComponentHost"/> with a pre-allocated flat table.</summary>
    public ComponentHost()
    {
        _entries = new ComponentEntry[InitialCapacity];
        _allocatedSlots = 0;
        _freeListHead = 0;
        _activeCount = 0;
        _dirtyCount = 0;
        _currentFrame = 0;
        _rootId = ComponentId.None;
    }

    /// <summary>Number of currently mounted live components.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>Mounted root component identifier, or <see cref="ComponentId.None"/> if no root is mounted.</summary>
    public ComponentId RootId => _rootId;

    /// <summary>True when at least one mounted component is currently marked dirty.</summary>
    public bool HasDirtyComponents => _dirtyCount > 0;

    /// <summary>Current monotonic render frame counter.</summary>
    public uint CurrentFrame => _currentFrame;

    /// <summary>Mounts <paramref name="root"/> as the root component of this host.</summary>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="root"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidOperationException">Thrown when a root component is already mounted.</exception>
    public ComponentId MountRoot(RaviaComponent root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (_rootId.IsValid)
        {
            throw new InvalidOperationException("A root component is already mounted on this ComponentHost.");
        }

        int slot = AllocateSlot(parentSlot: 0, callSiteId: 0, stableKey: 0, root);
        _rootId = _entries[slot].Id;
        return _rootId;
    }

    /// <summary>Advances the host frame counter at the start of a render pass.</summary>
    public void BeginRenderFrame()
    {
        unchecked
        {
            _currentFrame++;
            if (_currentFrame == 0)
            {
                _currentFrame = 1;
            }
        }
    }

    /// <summary>
    /// Renders the mounted root component into <paramref name="builder"/>, marking its body rendered
    /// for memoization-safe child pruning.
    /// </summary>
    public void RenderRoot(scoped ref FrameBuilder builder, ComponentId rootId)
    {
        if (!TryResolveSlot(rootId, out int slot))
        {
            throw new InvalidOperationException("Root ComponentId is not mounted on this ComponentHost.");
        }

        ref ComponentEntry entry = ref _entries[slot];
        entry.VisitedFrame = _currentFrame;
        entry.RenderedBodyFrame = _currentFrame;
        if (entry.IsDirty)
        {
            entry.IsDirty = false;
            _dirtyCount--;
        }

        RaviaComponent instance = entry.Instance!;
        instance.Render(ref builder, rootId);
    }

    /// <inheritdoc />
    public bool TryGetChild<TChild>(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        [NotNullWhen(true)] out TChild? child,
        out ComponentId childId)
        where TChild : RaviaComponent
    {
        if (!TryResolveSlot(parentId, out int parentSlot))
        {
            child = null;
            childId = ComponentId.None;
            return false;
        }

        int cursor = _entries[parentSlot].FirstChildSlot;
        while (cursor != 0)
        {
            ref ComponentEntry entry = ref _entries[cursor];
            if (entry.CallSiteId == callSiteId &&
                entry.StableKey == stableKey &&
                entry.VisitedFrame != _currentFrame &&
                entry.Instance is TChild typed)
            {
                entry.VisitedFrame = _currentFrame;
                child = typed;
                childId = entry.Id;
                return true;
            }

            cursor = entry.NextSiblingSlot;
        }

        child = null;
        childId = ComponentId.None;
        return false;
    }

    /// <inheritdoc />
    public ComponentId MountChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        if (!TryResolveSlot(parentId, out int parentSlot))
        {
            throw new InvalidOperationException("Parent ComponentId is not mounted on this ComponentHost.");
        }

        int childSlot = AllocateSlot(parentSlot, callSiteId, stableKey, instance);
        ref ComponentEntry parent = ref _entries[parentSlot];
        if (parent.FirstChildSlot == 0)
        {
            parent.FirstChildSlot = childSlot;
            parent.LastChildSlot = childSlot;
        }
        else
        {
            _entries[parent.LastChildSlot].NextSiblingSlot = childSlot;
            parent.LastChildSlot = childSlot;
        }

        return _entries[childSlot].Id;
    }

    /// <inheritdoc />
    public void RenderChild(
        scoped ref FrameBuilder builder,
        RaviaComponent child,
        ComponentId childId,
        bool paramsChanged)
    {
        ArgumentNullException.ThrowIfNull(child);
        if (!TryResolveSlot(childId, out int slot))
        {
            throw new InvalidOperationException("Child ComponentId is not mounted on this ComponentHost.");
        }

        _ = paramsChanged;
        ref ComponentEntry entry = ref _entries[slot];
        if (!ReferenceEquals(entry.Instance, child))
        {
            throw new InvalidOperationException("Child instance does not match the component mounted at childId.");
        }

        entry.VisitedFrame = _currentFrame;
        entry.RenderedBodyFrame = _currentFrame;
        if (entry.IsDirty)
        {
            entry.IsDirty = false;
            _dirtyCount--;
        }

        child.Render(ref builder, childId);
    }

    /// <inheritdoc />
    public void MarkComponentDirty(ComponentId id)
    {
        if (!TryResolveSlot(id, out int slot))
        {
            return;
        }

        if (!_entries[slot].IsDirty)
        {
            _entries[slot].IsDirty = true;
            _dirtyCount++;
        }
    }

    /// <summary>Returns <c>true</c> if <paramref name="id"/> is mounted and currently marked dirty.</summary>
    public bool IsComponentDirty(ComponentId id) =>
        TryResolveSlot(id, out int slot) && _entries[slot].IsDirty;

    /// <summary>Returns <c>true</c> if <paramref name="id"/> refers to a live mounted component.</summary>
    public bool IsMounted(ComponentId id) => TryResolveSlot(id, out _);

    /// <summary>
    /// Prunes unvisited direct children of components whose <c>Render</c> body ran during the
    /// current frame, cascade-unmounting their descendants while preserving descendants of clean
    /// memoized subtrees (<c>RenderedBodyFrame &lt; CurrentFrame</c>).
    /// </summary>
    public void PruneUnvisitedChildren()
    {
        for (int parentSlot = 1; parentSlot <= _allocatedSlots; parentSlot++)
        {
            if (!_entries[parentSlot].IsActive || _entries[parentSlot].RenderedBodyFrame != _currentFrame)
            {
                continue;
            }

            ushort parentGen = _entries[parentSlot].Generation;
            int prevSlot = 0;
            int childSlot = _entries[parentSlot].FirstChildSlot;
            while (childSlot != 0)
            {
                if (!_entries[parentSlot].IsActive ||
                    _entries[parentSlot].Generation != parentGen ||
                    !_entries[childSlot].IsActive ||
                    _entries[childSlot].ParentSlot != parentSlot)
                {
                    break;
                }

                int nextSlot = _entries[childSlot].NextSiblingSlot;
                if (_entries[childSlot].VisitedFrame != _currentFrame)
                {
                    if (prevSlot == 0)
                    {
                        _entries[parentSlot].FirstChildSlot = nextSlot;
                    }
                    else
                    {
                        _entries[prevSlot].NextSiblingSlot = nextSlot;
                    }

                    if (_entries[parentSlot].LastChildSlot == childSlot)
                    {
                        _entries[parentSlot].LastChildSlot = prevSlot;
                    }

                    UnmountSubtree(childSlot);
                    if (!_entries[parentSlot].IsActive || _entries[parentSlot].Generation != parentGen)
                    {
                        break;
                    }
                }
                else
                {
                    prevSlot = childSlot;
                }

                childSlot = nextSlot;
            }
        }
    }

    /// <summary>
    /// Dispatches <paramref name="e"/> to <paramref name="slotId"/> on the live component identified
    /// by <paramref name="id"/> (safely ignoring stale/unmounted handles).
    /// </summary>
    /// <returns><c>true</c> if the target component was mounted and invoked; otherwise <c>false</c>.</returns>
    public bool DispatchEvent(ComponentId id, int slotId, in UiEvent e)
    {
        if (slotId <= 0 || !TryResolveSlot(id, out int slot))
        {
            return false;
        }

        RaviaComponent instance = _entries[slot].Instance!;
        instance.DispatchEvent(slotId, in e);
        return true;
    }

    /// <summary>Unmounts all active components deterministically (invoking <see cref="RaviaComponent.OnUnmount"/>).</summary>
    public void Clear()
    {
        ComponentId rootId = _rootId;
        _rootId = ComponentId.None;
        if (rootId.IsValid && TryResolveSlot(rootId, out int rootSlot))
        {
            UnmountSubtree(rootSlot);
        }

        if (_activeCount == 0)
        {
            _dirtyCount = 0;
        }
    }

    private int AllocateSlot(int parentSlot, uint callSiteId, uint stableKey, RaviaComponent instance)
    {
        if (instance.Id.IsValid)
        {
            throw new InvalidOperationException("Component instance is already mounted on a ComponentHost.");
        }
        int slot;
        ushort generation;
        if (_freeListHead != 0)
        {
            slot = _freeListHead;
            _freeListHead = _entries[slot].NextFreeSlot;
            generation = NextGeneration(_entries[slot].Generation);
        }
        else
        {
            if (_allocatedSlots >= MaxSlots)
            {
                throw new InvalidOperationException("ComponentHost exceeded maximum capacity of 65,535 mounted components.");
            }

            slot = ++_allocatedSlots;
            if (slot >= _entries.Length)
            {
                int newLen = Math.Min(MaxSlots + 1, _entries.Length * 2);
                Array.Resize(ref _entries, newLen);
            }

            generation = 1;
        }

        var id = new ComponentId((ushort)slot, generation);
        _entries[slot] = new ComponentEntry
        {
            Id = id,
            Instance = instance,
            ParentSlot = parentSlot,
            FirstChildSlot = 0,
            LastChildSlot = 0,
            NextSiblingSlot = 0,
            NextFreeSlot = 0,
            CallSiteId = callSiteId,
            StableKey = stableKey,
            VisitedFrame = _currentFrame,
            RenderedBodyFrame = 0,
            Generation = generation,
            IsDirty = true,
            IsActive = true,
        };

        _activeCount++;
        _dirtyCount++;
        instance.Attach(id, this);
        return slot;
    }

    private void UnmountSubtree(int slot)
    {
        if (!_entries[slot].IsActive)
        {
            return;
        }

        ushort selfGen = _entries[slot].Generation;
        int child = _entries[slot].FirstChildSlot;
        while (child != 0)
        {
            int next = _entries[child].NextSiblingSlot;
            UnmountSubtree(child);
            if (!_entries[slot].IsActive || _entries[slot].Generation != selfGen)
            {
                return;
            }

            child = next;
        }

        ref ComponentEntry entry = ref _entries[slot];
        RaviaComponent? instance = entry.Instance;
        ushort gen = entry.Generation;
        if (entry.IsDirty)
        {
            _dirtyCount--;
        }

        entry.Instance = null;
        entry.Id = ComponentId.None;
        entry.ParentSlot = 0;
        entry.FirstChildSlot = 0;
        entry.LastChildSlot = 0;
        entry.NextSiblingSlot = 0;
        entry.CallSiteId = 0;
        entry.StableKey = 0;
        entry.VisitedFrame = 0;
        entry.RenderedBodyFrame = 0;
        entry.IsDirty = false;
        entry.IsActive = false;
        entry.Generation = gen;
        entry.NextFreeSlot = _freeListHead;
        _freeListHead = slot;
        _activeCount--;

        if (instance is not null)
        {
            instance.Detach();
            instance.OnUnmount();
        }
    }

    private bool TryResolveSlot(ComponentId id, out int slot)
    {
        slot = id.SlotIndex;
        if (slot <= 0 || slot > _allocatedSlots)
        {
            return false;
        }

        ref ComponentEntry entry = ref _entries[slot];
        return entry.IsActive && entry.Id.Value == id.Value;
    }

    private static ushort NextGeneration(ushort current) =>
        current == ushort.MaxValue ? (ushort)1 : (ushort)(current + 1);

    private struct ComponentEntry
    {
        public ComponentId Id;
        public RaviaComponent? Instance;
        public int ParentSlot;
        public int FirstChildSlot;
        public int LastChildSlot;
        public int NextSiblingSlot;
        public int NextFreeSlot;
        public uint CallSiteId;
        public uint StableKey;
        public uint VisitedFrame;
        public uint RenderedBodyFrame;
        public ushort Generation;
        public bool IsDirty;
        public bool IsActive;
    }
}
