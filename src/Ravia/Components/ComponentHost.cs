using System.Diagnostics.CodeAnalysis;

namespace Ravia;

/// <summary>
/// Flat array-backed, ABA-safe generational component registry supporting zero-GC steady-state
/// child reconciliation, dirty-subtree memoization, Blazor-style synchronous lifecycle hooks,
/// spring animations, event dispatch, and thread-safe Hot Reload invalidation.
/// </summary>
/// <remarks>
/// Slot <c>0</c> is reserved as sentinel. Active slots <c>1..N</c> use 16-bit generational
/// counters so stale <see cref="ComponentId"/> handles never alias newly mounted components.
/// Mutations must occur on the owning UI thread; cross-thread <see cref="MarkComponentDirty"/>
/// and <see cref="EnqueueHotReload"/> calls are marshaled via a lock-protected pending queue
/// with a <c>Volatile.Read</c> zero-GC fast path.
/// </remarks>
public sealed class ComponentHost : IComponentHost
{
    private const int InitialCapacity = 64;
    private const int MaxSlots = ushort.MaxValue;

    private readonly AnimationPool _animations;
    private readonly Lock _pendingLock = new();

    private ComponentEntry[] _entries;
    private int _allocatedSlots; // Highest 1-based slot allocated so far.
    private int _freeListHead;   // 0 = empty free list; otherwise slot index.
    private int _activeCount;
    private int _dirtyCount;
    private uint _currentFrame;
    private ComponentId _rootId;
    private long _memoizedSubtreeHitCount;

    private int _uiThreadId;
    private Action? _crossThreadWakeup;

    private bool _hasPendingHotReload;
    private bool _pendingFullHotReload;
    private List<Type>? _pendingHotReloadTypes;

    private bool _hasPendingCrossThreadDirty;
    private List<ComponentId>? _pendingCrossThreadDirtyIds;

    /// <summary>Creates a new <see cref="ComponentHost"/> with a pre-allocated flat table and animation pool.</summary>
    /// <param name="animationCapacity">Fixed capacity of the owned <see cref="AnimationPool"/>.</param>
    public ComponentHost(int animationCapacity = AnimationPool.DefaultCapacity)
    {
        _animations = new AnimationPool(animationCapacity);
        _entries = new ComponentEntry[InitialCapacity];
        _allocatedSlots = 0;
        _freeListHead = 0;
        _activeCount = 0;
        _dirtyCount = 0;
        _currentFrame = 0;
        _rootId = ComponentId.None;
        _uiThreadId = Environment.CurrentManagedThreadId;
    }

    /// <inheritdoc />
    public AnimationPool Animations => _animations;

    /// <summary>Number of currently mounted live components.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>Mounted root component identifier, or <see cref="ComponentId.None"/> if no root is mounted.</summary>
    public ComponentId RootId => _rootId;

    /// <summary>True when at least one mounted component is currently marked dirty or has pending external invalidations.</summary>
    public bool HasDirtyComponents => _dirtyCount > 0 || HasPendingExternalUpdates;

    /// <summary>True when a background Hot Reload notification is queued for the UI thread.</summary>
    public bool HasPendingHotReload => Volatile.Read(ref _hasPendingHotReload);

    /// <summary>True when either a Hot Reload or cross-thread <see cref="MarkComponentDirty"/> update is queued.</summary>
    public bool HasPendingExternalUpdates =>
        Volatile.Read(ref _hasPendingHotReload) || Volatile.Read(ref _hasPendingCrossThreadDirty);

    /// <summary>Current monotonic render frame counter.</summary>
    public uint CurrentFrame => _currentFrame;

    /// <summary>Cumulative count of clean child subtrees reused via ping-pong arena copy without invoking <c>Render</c>.</summary>
    public long MemoizedSubtreeHitCount => _memoizedSubtreeHitCount;

    /// <summary>Binds or clears the wakeup callback invoked strictly on cross-thread invalidations.</summary>
    public void SetCrossThreadWakeup(Action? wakeup)
    {
        lock (_pendingLock)
        {
            _crossThreadWakeup = wakeup;
        }
    }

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

        Volatile.Write(ref _uiThreadId, Environment.CurrentManagedThreadId);
        int slot = AllocateSlot(parentSlot: 0, callSiteId: 0, stableKey: 0, root);
        _rootId = _entries[slot].Id;
        return _rootId;
    }

    /// <summary>Advances the host frame counter at the start of a render pass and drains pending cross-thread updates.</summary>
    public void BeginRenderFrame()
    {
        Volatile.Write(ref _uiThreadId, Environment.CurrentManagedThreadId);
        _ = DrainPendingUpdates();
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
    /// Renders the mounted root component into <paramref name="builder"/>, invoking initial
    /// lifecycle hooks and recording its arena slice for memoization.
    /// </summary>
    public void RenderRoot(scoped ref FrameBuilder builder, ComponentId rootId)
    {
        if (!TryResolveSlot(rootId, out int slot))
        {
            throw new InvalidOperationException("Root ComponentId is not mounted on this ComponentHost.");
        }

        RaviaComponent instance = _entries[slot].Instance!;
        _entries[slot].IsRendering = true;
        _entries[slot].VisitedFrame = _currentFrame;
        _entries[slot].RenderedBodyFrame = _currentFrame;

        try
        {
            if (!_entries[slot].IsInitialized)
            {
                _entries[slot].IsInitialized = true;
                instance.InvokeOnInitialized();
                instance.InvokeOnParametersSet();
            }

            if (_entries[slot].IsDirty)
            {
                _entries[slot].IsDirty = false;
                _dirtyCount--;
            }

            _entries[slot].HasDirtyDescendant = false;

            int depthBefore = builder.Depth;
            uint nodeStart = builder.NodeCount;
            uint utf8Start = builder.Utf8ByteCount;

            instance.Render(ref builder, rootId);

            _entries[slot].HasDirtyDescendant = HasAnyDirtyChild(slot);
            if (builder.Depth == depthBefore && !builder.Truncated && builder.Arena is not null)
            {
                _entries[slot].CachedArenaGeneration = builder.Arena.ActiveGeneration;
                _entries[slot].CachedNodeStart = nodeStart;
                _entries[slot].CachedNodeCount = builder.NodeCount - nodeStart;
                _entries[slot].CachedUtf8Start = utf8Start;
                _entries[slot].CachedUtf8Length = builder.Utf8ByteCount - utf8Start;
            }
            else
            {
                _entries[slot].CachedArenaGeneration = 0;
            }
        }
        finally
        {
            if (slot <= _allocatedSlots && _entries[slot].IsActive)
            {
                _entries[slot].IsRendering = false;
            }
        }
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

        if (!ReferenceEquals(_entries[slot].Instance, child))
        {
            throw new InvalidOperationException("Child instance does not match the component mounted at childId.");
        }

        // Memoized fast path: reuse contiguous previous half-arena slice with 0 Render / lifecycle calls.
        ref ComponentEntry entry = ref _entries[slot];
        if (entry.IsInitialized &&
            !entry.IsDirty &&
            !entry.HasDirtyDescendant &&
            !paramsChanged &&
            entry.CachedArenaGeneration != 0 &&
            builder.Arena is not null &&
            entry.CachedArenaGeneration == builder.Arena.PreviousGeneration)
        {
            uint prevGen = entry.CachedArenaGeneration;
            uint prevNodeStart = entry.CachedNodeStart;
            uint prevNodeCount = entry.CachedNodeCount;
            uint prevUtf8Start = entry.CachedUtf8Start;
            uint prevUtf8Length = entry.CachedUtf8Length;

            if (builder.TryCopySubtreeFromPreviousHalf(
                prevGen,
                prevNodeStart,
                prevNodeCount,
                prevUtf8Start,
                prevUtf8Length,
                out uint dstNodeStart,
                out uint dstUtf8Start))
            {
                // Mark visited for parent pruning WITHOUT updating RenderedBodyFrame so descendants remain safe.
                entry.VisitedFrame = _currentFrame;
                uint activeGen = builder.Arena.ActiveGeneration;
                long nodeDelta = (long)dstNodeStart - prevNodeStart;
                long utf8Delta = (long)dstUtf8Start - prevUtf8Start;
                entry.CachedArenaGeneration = activeGen;
                entry.CachedNodeStart = dstNodeStart;
                entry.CachedUtf8Start = dstUtf8Start;
                RebaseDescendantCaches(slot, prevGen, activeGen, nodeDelta, utf8Delta);
                _memoizedSubtreeHitCount++;
                return;
            }
        }

        // Full render path.
        _entries[slot].IsRendering = true;
        _entries[slot].VisitedFrame = _currentFrame;
        _entries[slot].RenderedBodyFrame = _currentFrame;

        try
        {
            if (!_entries[slot].IsInitialized)
            {
                _entries[slot].IsInitialized = true;
                child.InvokeOnInitialized();
                child.InvokeOnParametersSet();
            }
            else if (paramsChanged)
            {
                child.InvokeOnParametersSet();
            }

            if (_entries[slot].IsDirty)
            {
                _entries[slot].IsDirty = false;
                _dirtyCount--;
            }

            _entries[slot].HasDirtyDescendant = false;

            int depthBefore = builder.Depth;
            uint nodeStart = builder.NodeCount;
            uint utf8Start = builder.Utf8ByteCount;

            child.Render(ref builder, childId);

            _entries[slot].HasDirtyDescendant = HasAnyDirtyChild(slot);
            if (builder.Depth == depthBefore && !builder.Truncated && builder.Arena is not null)
            {
                _entries[slot].CachedArenaGeneration = builder.Arena.ActiveGeneration;
                _entries[slot].CachedNodeStart = nodeStart;
                _entries[slot].CachedNodeCount = builder.NodeCount - nodeStart;
                _entries[slot].CachedUtf8Start = utf8Start;
                _entries[slot].CachedUtf8Length = builder.Utf8ByteCount - utf8Start;
            }
            else
            {
                _entries[slot].CachedArenaGeneration = 0;
            }
        }
        finally
        {
            if (slot <= _allocatedSlots && _entries[slot].IsActive)
            {
                _entries[slot].IsRendering = false;
            }
        }
    }

    /// <inheritdoc />
    public void MarkComponentDirty(ComponentId id)
    {
        if (!id.IsValid)
        {
            return;
        }

        if (Environment.CurrentManagedThreadId != Volatile.Read(ref _uiThreadId))
        {
            Action? wakeup;
            lock (_pendingLock)
            {
                _pendingCrossThreadDirtyIds ??= new List<ComponentId>(4);
                _pendingCrossThreadDirtyIds.Add(id);
                Volatile.Write(ref _hasPendingCrossThreadDirty, true);
                wakeup = _crossThreadWakeup;
            }

            wakeup?.Invoke();
            return;
        }

        MarkComponentDirtyOnUiThread(id);
    }

    /// <summary>
    /// Thread-safely queues a Hot Reload invalidation notification for <paramref name="updatedTypes"/>
    /// (<c>null</c> invalidates all mounted components) and wakes the host loop if registered.
    /// </summary>
    /// <returns><c>true</c> if this call invoked the host's cross-thread wakeup callback (or was an empty no-op); otherwise <c>false</c>.</returns>
    public bool EnqueueHotReload(Type[]? updatedTypes)
    {
        if (updatedTypes is not null)
        {
            bool anyNonNull = false;
            for (int i = 0; i < updatedTypes.Length; i++)
            {
                if (updatedTypes[i] is not null)
                {
                    anyNonNull = true;
                    break;
                }
            }

            if (!anyNonNull)
            {
                return true;
            }
        }

        Action? wakeup;
        lock (_pendingLock)
        {
            if (updatedTypes is null)
            {
                _pendingFullHotReload = true;
                _pendingHotReloadTypes?.Clear();
            }
            else if (!_pendingFullHotReload)
            {
                _pendingHotReloadTypes ??= new List<Type>(updatedTypes.Length);
                for (int i = 0; i < updatedTypes.Length; i++)
                {
                    Type? t = updatedTypes[i];
                    if (t is not null && !_pendingHotReloadTypes.Contains(t))
                    {
                        _pendingHotReloadTypes.Add(t);
                    }
                }
            }

            Volatile.Write(ref _hasPendingHotReload, true);
            wakeup = _crossThreadWakeup;
        }

        if (wakeup is not null)
        {
            wakeup.Invoke();
            return true;
        }

        return false;
    }

    /// <summary>
    /// Drains any pending Hot Reload invalidation on the UI thread using a zero-GC
    /// <c>Volatile.Read</c> fast path.
    /// </summary>
    /// <returns><c>true</c> if any Hot Reload notification was processed; otherwise <c>false</c>.</returns>
    public bool DrainPendingHotReload()
    {
        if (!Volatile.Read(ref _hasPendingHotReload))
        {
            return false;
        }

        bool full;
        Type[]? types = null;
        lock (_pendingLock)
        {
            if (!_hasPendingHotReload)
            {
                return false;
            }

            full = _pendingFullHotReload;
            if (!full && _pendingHotReloadTypes is { Count: > 0 })
            {
                types = _pendingHotReloadTypes.ToArray();
                _pendingHotReloadTypes.Clear();
            }

            _pendingFullHotReload = false;
            Volatile.Write(ref _hasPendingHotReload, false);
        }

        if (full || types is not null)
        {
            _ = InvalidateForHotReload(full ? null : types);
            return true;
        }

        return false;
    }

    /// <summary>
    /// Drains both pending Hot Reload notifications and cross-thread <see cref="MarkComponentDirty"/>
    /// requests on the UI thread with 0 B GC when none are pending.
    /// </summary>
    public bool DrainPendingUpdates()
    {
        bool any = DrainPendingHotReload();
        if (!Volatile.Read(ref _hasPendingCrossThreadDirty))
        {
            return any;
        }

        ComponentId[]? ids = null;
        lock (_pendingLock)
        {
            if (_hasPendingCrossThreadDirty)
            {
                if (_pendingCrossThreadDirtyIds is { Count: > 0 })
                {
                    ids = _pendingCrossThreadDirtyIds.ToArray();
                    _pendingCrossThreadDirtyIds.Clear();
                }

                Volatile.Write(ref _hasPendingCrossThreadDirty, false);
            }
        }

        if (ids is not null)
        {
            for (int i = 0; i < ids.Length; i++)
            {
                MarkComponentDirtyOnUiThread(ids[i]);
            }

            any = true;
        }

        return any;
    }

    /// <summary>
    /// Synchronously invalidates mounted components affected by <paramref name="updatedTypes"/> on the UI thread,
    /// clearing their cached memoization slices while preserving live component state.
    /// </summary>
    /// <returns>Number of mounted components marked dirty.</returns>
    public int InvalidateForHotReload(Type[]? updatedTypes)
    {
        bool invalidateAll = updatedTypes is null;
        if (!invalidateAll && updatedTypes is not null)
        {
            for (int i = 0; i < updatedTypes.Length; i++)
            {
                Type? t = updatedTypes[i];
                if (t is not null && !typeof(RaviaComponent).IsAssignableFrom(t))
                {
                    // Updated non-component helper/style class may affect any mounted component.
                    invalidateAll = true;
                    break;
                }
            }
        }

        int count = 0;
        for (int slot = 1; slot <= _allocatedSlots; slot++)
        {
            if (!_entries[slot].IsActive || _entries[slot].Instance is null)
            {
                continue;
            }

            bool match = invalidateAll;
            if (!match && updatedTypes is not null)
            {
                Type instanceType = _entries[slot].Instance!.GetType();
                for (int i = 0; i < updatedTypes.Length; i++)
                {
                    Type? updated = updatedTypes[i];
                    if (updated is not null && updated.IsAssignableFrom(instanceType))
                    {
                        match = true;
                        break;
                    }
                }
            }

            if (match)
            {
                MarkSlotDirty(slot);
                count++;
            }
        }

        return count;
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
            bool prunedAny = false;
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

                    prunedAny = true;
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

            if (prunedAny && _entries[parentSlot].IsActive && _entries[parentSlot].Generation == parentGen)
            {
                RecomputeDirtyDescendantUpward(parentSlot);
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

    /// <summary>Unmounts all active components deterministically (invoking <see cref="RaviaComponent.OnUnmount"/> and <see cref="IDisposable.Dispose"/>).</summary>
    public void Clear()
    {
        ComponentId rootId = _rootId;
        _rootId = ComponentId.None;
        if (rootId.IsValid && TryResolveSlot(rootId, out int rootSlot))
        {
            UnmountSubtree(rootSlot);
        }

        _animations.Clear();
        if (_activeCount == 0)
        {
            _dirtyCount = 0;
        }
    }

    private void MarkComponentDirtyOnUiThread(ComponentId id)
    {
        if (!TryResolveSlot(id, out int slot))
        {
            return;
        }

        MarkSlotDirty(slot);
    }

    private void MarkSlotDirty(int slot)
    {
        _entries[slot].CachedArenaGeneration = 0;
        if (!_entries[slot].IsDirty)
        {
            _entries[slot].IsDirty = true;
            _dirtyCount++;
        }

        PropagateDirtyDescendant(_entries[slot].ParentSlot);
    }

    private void PropagateDirtyDescendant(int parentSlot)
    {
        int cursor = parentSlot;
        while (cursor != 0)
        {
            ref ComponentEntry parent = ref _entries[cursor];
            if (!parent.IsActive || parent.IsRendering || parent.HasDirtyDescendant)
            {
                break;
            }

            parent.HasDirtyDescendant = true;
            cursor = parent.ParentSlot;
        }
    }

    private bool HasAnyDirtyChild(int parentSlot)
    {
        int child = _entries[parentSlot].FirstChildSlot;
        while (child != 0)
        {
            ref readonly ComponentEntry c = ref _entries[child];
            if (c.IsActive && (c.IsDirty || c.HasDirtyDescendant))
            {
                return true;
            }

            child = c.NextSiblingSlot;
        }

        return false;
    }

    private void RecomputeDirtyDescendantUpward(int startSlot)
    {
        int cursor = startSlot;
        while (cursor != 0 && _entries[cursor].IsActive && _entries[cursor].HasDirtyDescendant)
        {
            if (HasAnyDirtyChild(cursor))
            {
                break;
            }

            _entries[cursor].HasDirtyDescendant = false;
            cursor = _entries[cursor].ParentSlot;
        }
    }

    private void RebaseDescendantCaches(int parentSlot, uint prevGen, uint activeGen, long nodeDelta, long utf8Delta)
    {
        int child = _entries[parentSlot].FirstChildSlot;
        while (child != 0)
        {
            ref ComponentEntry entry = ref _entries[child];
            if (entry.IsActive && entry.CachedArenaGeneration == prevGen)
            {
                entry.CachedArenaGeneration = activeGen;
                entry.CachedNodeStart = (uint)((long)entry.CachedNodeStart + nodeDelta);
                entry.CachedUtf8Start = (uint)((long)entry.CachedUtf8Start + utf8Delta);
                RebaseDescendantCaches(child, prevGen, activeGen, nodeDelta, utf8Delta);
            }

            child = entry.NextSiblingSlot;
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
            CachedArenaGeneration = 0,
            CachedNodeStart = 0,
            CachedNodeCount = 0,
            CachedUtf8Start = 0,
            CachedUtf8Length = 0,
            Generation = generation,
            IsDirty = true,
            IsActive = true,
            IsInitialized = false,
            IsRendering = false,
            HasDirtyDescendant = false,
        };

        _activeCount++;
        _dirtyCount++;
        PropagateDirtyDescendant(parentSlot);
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
        ComponentId departingId = entry.Id;
        RaviaComponent? instance = entry.Instance;
        ushort gen = entry.Generation;
        if (entry.IsDirty)
        {
            _dirtyCount--;
        }

        _animations.ReleaseForComponent(departingId);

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
        entry.CachedArenaGeneration = 0;
        entry.CachedNodeStart = 0;
        entry.CachedNodeCount = 0;
        entry.CachedUtf8Start = 0;
        entry.CachedUtf8Length = 0;
        entry.IsDirty = false;
        entry.IsActive = false;
        entry.IsInitialized = false;
        entry.IsRendering = false;
        entry.HasDirtyDescendant = false;
        entry.Generation = gen;
        entry.NextFreeSlot = _freeListHead;
        _freeListHead = slot;
        _activeCount--;

        if (instance is not null)
        {
            instance.Detach();
            instance.OnUnmount();
            if (instance is IDisposable disposable)
            {
                disposable.Dispose();
            }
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
        public uint CachedArenaGeneration;
        public uint CachedNodeStart;
        public uint CachedNodeCount;
        public uint CachedUtf8Start;
        public uint CachedUtf8Length;
        public ushort Generation;
        public bool IsDirty;
        public bool IsActive;
        public bool IsInitialized;
        public bool IsRendering;
        public bool HasDirtyDescendant;
    }
}
