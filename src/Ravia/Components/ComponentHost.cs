using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Flat array-backed, ABA-safe generational component registry supporting zero-GC steady-state
/// child reconciliation, dirty-subtree memoization, Blazor-style synchronous lifecycle hooks,
/// spring animations, M2a control state tables, event dispatch, and thread-safe Hot Reload invalidation.
/// </summary>
/// <remarks>
/// Slot <c>0</c> is reserved as sentinel. Active slots <c>1..N</c> use 16-bit generational
/// counters so stale <see cref="ComponentId"/> handles never alias newly mounted components.
/// Mutations must occur on the owning UI thread; cross-thread <see cref="MarkComponentDirty"/>
/// and <see cref="EnqueueHotReload"/> calls are marshaled via a lock-protected pending queue
/// with a <c>Volatile.Read</c> zero-GC fast path.
/// </remarks>
public sealed partial class ComponentHost : IComponentHost
{
    private const int InitialCapacity = 64;
    private const int InitialPostPruneCapacity = 32;
    private const int MaxSlots = ushort.MaxValue;

    private readonly AnimationPool _animations;
    private readonly RipplePool _ripples = new();
    private readonly FlipLayoutTable _flipLayouts = new();
    private readonly HeroFlightCoordinator _heroFlights = new();
    private AccessibilityPreferences _accessibilityPreferences = AccessibilityPreferences.Default;
    private RaviaCallback[] _postPruneCallbacks = new RaviaCallback[InitialPostPruneCapacity];
    private RaviaCallback[] _postPruneDrainScratch = new RaviaCallback[InitialPostPruneCapacity];
    private int _postPruneCallbackCount;
    private readonly ScrollStateTable _scrollStates = new();
    private readonly VirtualizeStateTable _virtualizeStates = new();
    private readonly TextInputStateTable _textInputStates = new();
    private readonly SelectionAreaStateTable _selectionAreas = new();
    private readonly ImageSlotTable _imageSlots = new();
    private readonly GpuViewportSlotTable _viewportSlots = new();
    private readonly VideoSlotTable _videoSlots = new();
    private readonly NativeHostSlotTable _nativeHostSlots = new();
    private readonly AccessibilityMetadataTable _accessibilityMetadata = new();
    private readonly ContextCommandTable _contextCommands = new();
    private readonly LayoutSettleWaiterTable _layoutSettleWaiters = new();
    private readonly CascadingContextStore _cascadingContext = new();
    private readonly KeyedEventTable _keyedEvents = new();
    private readonly BackHandlerStack _backHandlers = new();
    private readonly EdgePanHandlerStack _edgePanHandlers = new();
    private readonly HorizontalPanHandlerStack _horizontalPanHandlers = new();
    private readonly GestureTargetTable _gestureTargets = new();
    private readonly DragSessionManager _dragSession = new();
    private readonly ShortcutScopeTable _shortcutScopes = new();
    private readonly ModifierObserverStack _modifierObservers = new();
    private KeyModifiers _heldModifiers;
    private readonly Lock _pendingLock = new();

    private ITextMetricsProvider? _textMetrics;
    private IRaviaBridge _bridge = RaviaBridgeServices.Empty;
    private bool _hasExplicitBridge;
    private FocusRingMode _focusRingMode = FocusRingMode.Always;
    private float _osTextScale = 1.0f;
    private bool _hasPendingSelectionRedraw;
    private ImageCacheManager? _images;
    private GpuViewportManager? _viewports;
    private VideoManager? _videos;
    private NativeHostManager? _nativeHosts;
    private ISystemMaterialProvider? _systemMaterialProvider;
    private uint _systemMaterialProviderEpoch = 1u;

    private ComponentEntry[] _entries;
    private int _allocatedSlots; // Highest 1-based slot allocated so far.
    private int _freeListHead;   // 0 = empty free list; otherwise slot index.
    private int _activeCount;
    private int _dirtyCount;
    private uint _currentFrame;
    private int _currentRenderingSlot;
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

    /// <summary>Pre-allocated zero-GC SDF tap-ripple pool owned by this host.</summary>
    public RipplePool Ripples => _ripples;

    /// <summary>Lazy-allocated zero-GC FLIP layout-motion table (<c>transition-layout</c>) owned by this host.</summary>
    public FlipLayoutTable FlipLayouts => _flipLayouts;

    /// <summary>Lazy-allocated zero-GC cross-route <see cref="HeroKey"/> flight coordinator owned by this host.</summary>
    public HeroFlightCoordinator HeroFlights => _heroFlights;

    /// <inheritdoc />
    void IComponentHost.RegisterHeroTarget(ComponentId ownerId, HeroKey heroKey, uint nodeIndex, in HeroRouteContext route) =>
        _heroFlights.RegisterTarget(ownerId, heroKey, nodeIndex, in route, _currentFrame);

    /// <inheritdoc />
    public ISystemMaterialProvider? SystemMaterialProvider => _systemMaterialProvider;

    /// <summary>
    /// Attaches or clears the OS-backed <see cref="ISystemMaterialProvider"/> used by
    /// <see cref="SystemMaterial"/> components, marking the mounted root dirty on change.
    /// </summary>
    public void AttachSystemMaterialProvider(ISystemMaterialProvider? provider)
    {
        if (ReferenceEquals(_systemMaterialProvider, provider))
        {
            return;
        }

        _systemMaterialProvider = provider;
        InvalidateSystemMaterialProvider();
    }

    /// <summary>
    /// Bumps the system-material memoization epoch and marks the mounted root dirty when the
    /// attached <see cref="ISystemMaterialProvider"/> changes availability on the same instance (0 B GC).
    /// </summary>
    public void InvalidateSystemMaterialProvider()
    {
        unchecked
        {
            _systemMaterialProviderEpoch++;
            if (_systemMaterialProviderEpoch == 0u)
            {
                _systemMaterialProviderEpoch = 1u;
            }
        }

        if (_rootId.IsValid)
        {
            MarkComponentDirty(_rootId);
        }
    }

    /// <summary>Active OS accessibility and system appearance preferences cascaded at root slot key <c>2</c>.</summary>
    public AccessibilityPreferences AccessibilityPreferences => _accessibilityPreferences;

    /// <summary>
    /// True when the root component or any mounted descendant consumes
    /// <c>[CascadingParameter] AccessibilityPreferences</c> (<c>O(1)</c>, 0 B GC).
    /// </summary>
    public bool HasAccessibilityPreferencesConsumer
    {
        get
        {
            if (!_rootId.IsValid || !TryResolveSlot(_rootId, out int rootSlot))
            {
                return false;
            }

            ulong bit = _cascadingContext.TryGetUnnamedSlotBit<AccessibilityPreferences>();
            if (bit == 0UL)
            {
                return false;
            }

            return ((_entries[rootSlot].CascadingMask | _entries[rootSlot].DescendantCascadingMask) & bit) != 0UL;
        }
    }

    /// <summary>
    /// Updates <see cref="AccessibilityPreferences"/>, syncs <see cref="OsTextScale"/> and reduced-motion
    /// policies across <see cref="Animations"/>, <see cref="FlipLayouts"/>, and <see cref="HeroFlights"/> (0 B GC).
    /// Returns <c>true</c> when any field changed.
    /// </summary>
    public bool SetAccessibilityPreferences(in AccessibilityPreferences preferences)
    {
        if (_accessibilityPreferences.Equals(preferences))
        {
            return false;
        }

        bool textScaleChanged = MathF.Abs(_osTextScale - preferences.OsTextScale) > 1e-4f;
        bool degradeGlassChanged = _accessibilityPreferences.ShouldDegradeGlass != preferences.ShouldDegradeGlass;
        bool lowPowerChanged = _accessibilityPreferences.LowPowerMode != preferences.LowPowerMode;
        bool themeAppearanceChanged =
            _accessibilityPreferences.SystemColorScheme != preferences.SystemColorScheme ||
            _accessibilityPreferences.PrefersHighContrast != preferences.PrefersHighContrast ||
            _accessibilityPreferences.InvertColors != preferences.InvertColors;
        _accessibilityPreferences = preferences;
        _osTextScale = preferences.OsTextScale;
        if (themeAppearanceChanged)
        {
            NotifyThemeChanged();
        }

        _animations.SetReducedMotion(preferences.PrefersReducedMotion, this);
        _flipLayouts.SetReducedMotion(preferences.PrefersReducedMotion, this);
        _heroFlights.SetReducedMotion(preferences.PrefersReducedMotion);

        if (_rootId.IsValid && (textScaleChanged || HasAccessibilityPreferencesConsumer || degradeGlassChanged || lowPowerChanged))
        {
            MarkComponentDirty(_rootId);
        }

        return true;
    }

    /// <summary>Zero-GC read-only <c>&lt;SelectionArea&gt;</c> state table owned by this host.</summary>
    public SelectionAreaStateTable SelectionAreas => _selectionAreas;

    /// <summary>
    /// OS accessibility text scale multiplier applied to text nodes unless opted out with
    /// <c>text-scale-none</c> (<c>NodeExtFlags.IgnoreTextScale</c>). Clamped to <c>[0.5, 4.0]</c>.
    /// </summary>
    public float OsTextScale
    {
        get => _osTextScale;
        set
        {
            float clamped = float.IsFinite(value) && value > 0f ? Math.Clamp(value, 0.5f, 4.0f) : 1.0f;
            if (_osTextScale == clamped)
            {
                return;
            }

            _osTextScale = clamped;
            _accessibilityPreferences = _accessibilityPreferences.WithOsTextScale(clamped);
            if (_rootId.IsValid)
            {
                MarkComponentDirty(_rootId);
            }
        }
    }

    /// <summary>Returns the currently selected text inside the active <c>&lt;SelectionArea&gt;</c> (or empty string).</summary>
    public string GetSelectedText(FrameArena arena) => _selectionAreas.GetSelectedText(arena);

    /// <summary>
    /// Global policy controlling when automatic default focus rings render on built-in primitives and controls.
    /// Changing this property invalidates all mounted components so the new policy takes effect on the next frame.
    /// </summary>
    public FocusRingMode FocusRingMode
    {
        get => _focusRingMode;
        set
        {
            if (_focusRingMode == value)
            {
                return;
            }

            _focusRingMode = value;
            for (int slot = 1; slot <= _allocatedSlots; slot++)
            {
                if (_entries[slot].IsActive)
                {
                    MarkSlotDirty(slot);
                }
            }
        }
    }

    /// <inheritdoc />
    public void EnqueuePostPruneCallback(RaviaCallback callback)
    {
        if (!callback.HasValue)
        {
            return;
        }

        if (_postPruneCallbackCount >= _postPruneCallbacks.Length)
        {
            if (_postPruneCallbacks.Length >= MaxSlots)
            {
                return;
            }

            int nextCapacity = Math.Min(_postPruneCallbacks.Length * 2, MaxSlots);
            Array.Resize(ref _postPruneCallbacks, nextCapacity);
        }

        _postPruneCallbacks[_postPruneCallbackCount++] = callback;
    }

    /// <summary>Number of currently mounted live components.</summary>
    public int ActiveCount => _activeCount;

    /// <summary>Mounted root component identifier, or <see cref="ComponentId.None"/> if no root is mounted.</summary>
    public ComponentId RootId => _rootId;

    /// <summary>True when at least one mounted component is currently marked dirty or has pending external or selection highlight invalidations.</summary>
    public bool HasDirtyComponents => _dirtyCount > 0 || _hasPendingSelectionRedraw || HasPendingExternalUpdates;

    /// <summary>
    /// Marks <c>&lt;SelectionArea&gt;</c> highlights dirty so the next frame refreshes highlights
    /// through O(1) subtree memoization without re-rendering component trees (0 B GC).
    /// </summary>
    internal void MarkSelectionRedrawNeeded() => _hasPendingSelectionRedraw = true;

    /// <summary>True when a background Hot Reload notification is queued for the UI thread.</summary>
    public bool HasPendingHotReload => Volatile.Read(ref _hasPendingHotReload);

    /// <summary>True when a Hot Reload, cross-thread <see cref="MarkComponentDirty"/>, localization culture change, or async image completion is queued.</summary>
    public bool HasPendingExternalUpdates =>
        Volatile.Read(ref _hasPendingHotReload) ||
        Volatile.Read(ref _hasPendingCrossThreadDirty) ||
        Volatile.Read(ref _hasPendingLocalizationDirty) ||
        HasPendingImageCompletions;

    /// <summary>Current monotonic render frame counter.</summary>
    public uint CurrentFrame => _currentFrame;

    /// <summary>Cumulative count of clean child subtrees reused via ping-pong arena copy without invoking <c>Render</c>.</summary>
    public long MemoizedSubtreeHitCount => _memoizedSubtreeHitCount;

    /// <summary>Active platform scroll physics profile for all <c>&lt;ScrollView&gt;</c> slots hosted here.</summary>
    public ScrollPhysicsProfile ScrollPhysicsProfile
    {
        get => _scrollStates.PhysicsProfile;
        set => _scrollStates.PhysicsProfile = value;
    }

    /// <summary>Broadcasts a host <see cref="AppLifecycleState"/> transition to all live mounted components (0 B GC).</summary>
    public void NotifyLifecycleChanged(AppLifecycleState state)
    {
        if (state == AppLifecycleState.Background)
        {
            _animations.SetPaused(true);
            _ripples.SetPaused(true);
            _flipLayouts.SetPaused(true);
        }
        else if (state == AppLifecycleState.Active)
        {
            _animations.SetPaused(false);
            _ripples.SetPaused(false);
            _flipLayouts.SetPaused(false);
        }

        for (int i = 1; i <= _allocatedSlots; i++)
        {
            if (_entries[i].IsActive && _entries[i].IsInitialized)
            {
                _entries[i].Instance?.InvokeOnLifecycleChanged(state);
            }
        }
    }

    /// <summary>Broadcasts an OS <see cref="MemoryPressureLevel"/> warning to all live mounted components (0 B GC).</summary>
    public void NotifyMemoryPressure(MemoryPressureLevel level)
    {
        for (int i = 1; i <= _allocatedSlots; i++)
        {
            if (_entries[i].IsActive && _entries[i].IsInitialized)
            {
                _entries[i].Instance?.InvokeOnMemoryPressure(level);
            }
        }
    }

    /// <summary>Binds or clears the wakeup callback invoked strictly on cross-thread invalidations.</summary>
    public void SetCrossThreadWakeup(Action? wakeup)
    {
        lock (_pendingLock)
        {
            _crossThreadWakeup = wakeup;
        }

        _images?.SetWakeup(wakeup);
        _viewports?.SetWakeup(wakeup);
        _videos?.SetWakeup(wakeup);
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
        bool drainedUpdates = DrainPendingUpdates();
        _ = DrainImageCompletions(dispatchStatusEvents: !drainedUpdates);
        unchecked
        {
            _currentFrame++;
            if (_currentFrame == 0)
            {
                _currentFrame = 1;
            }
        }

        _animations.BeginFrame(_currentFrame);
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
                if (_errorBoundaryDepth > 0)
                {
                    RecordErrorBoundaryChildTouch(entry.Id);
                }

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

        ComponentId mountedId = _entries[childSlot].Id;
        if (_errorBoundaryDepth > 0)
        {
            RecordErrorBoundaryChildTouch(mountedId);
        }

        return mountedId;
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
        Exception? failure = null;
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
                    UnmountSubtree(childSlot, ref failure);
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

        try { PruneUnvisitedControlSlots(); }
        catch (Exception ex) { failure ??= ex; }
        DrainPostPruneCallbacks();
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private void DrainPostPruneCallbacks()
    {
        int count = _postPruneCallbackCount;
        if (count == 0)
        {
            return;
        }

        if (_postPruneDrainScratch.Length < count)
        {
            _postPruneDrainScratch = new RaviaCallback[_postPruneCallbacks.Length];
        }

        _postPruneCallbacks.AsSpan(0, count).CopyTo(_postPruneDrainScratch);
        Array.Clear(_postPruneCallbacks, 0, count);
        _postPruneCallbackCount = 0;

        try
        {
            for (int i = 0; i < count; i++)
            {
                _postPruneDrainScratch[i].Invoke();
            }
        }
        finally
        {
            Array.Clear(_postPruneDrainScratch, 0, count);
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
        try
        {
            instance.DispatchEvent(slotId, in e);
        }
        catch (Exception ex) when (_diagnosticsErrorSink is not null)
        {
            _diagnosticsErrorSink(ex, "DispatchEvent");
            throw;
        }

        return true;
    }

    /// <summary>Unmounts all active components deterministically (invoking <see cref="RaviaComponent.OnUnmount"/> and <see cref="IDisposable.Dispose"/>).</summary>
    public void Clear()
    {
        Exception? failure = null;
        ComponentId rootId = _rootId;
        _rootId = ComponentId.None;
        if (rootId.IsValid && TryResolveSlot(rootId, out int rootSlot))
        {
            UnmountSubtree(rootSlot, ref failure);
        }

        _animations.Clear();
        _ripples.Clear();
        Array.Clear(_postPruneCallbacks, 0, _postPruneCallbackCount);
        _postPruneCallbackCount = 0;
        Array.Clear(_activeServiceStack, 0, _activeServiceStackDepth);
        _activeServiceStackDepth = 0;
        Volatile.Write(ref _hasPendingLocalizationDirty, false);
        _hasPendingSelectionRedraw = false;
        ResetErrorBoundaryTracking();
        ClearControlStates();
        ClearDiagnosticsTables();
        if (_activeCount == 0)
        {
            _dirtyCount = 0;
        }
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private int AllocateSlot(int parentSlot, uint callSiteId, uint stableKey, RaviaComponent instance)
    {
        if (instance.Id.IsValid)
        {
            throw new InvalidOperationException("Component instance is already mounted on a ComponentHost.");
        }

        if (instance.IsUnmounted)
        {
            throw new InvalidOperationException("Cannot remount a RaviaComponent instance after it has been unmounted.");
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
        Exception? failure = null;
        UnmountSubtree(slot, ref failure);
        if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure);
    }

    private void UnmountSubtree(int slot, ref Exception? failure)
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
            UnmountSubtree(child, ref failure);
            if (!_entries[slot].IsActive || _entries[slot].Generation != selfGen)
            {
                return;
            }

            child = next;
        }

        if (_entries[slot].Instance is IViewLifetime lifetime)
        {
            try { lifetime.BeforeDetach(); }
            catch (Exception ex) { failure ??= ex; }
            if (!_entries[slot].IsActive || _entries[slot].Generation != selfGen) return;
        }

        ref ComponentEntry entry = ref _entries[slot];
        ComponentId departingId = entry.Id;
        RaviaComponent? instance = entry.Instance;
        RaviaServiceScopeHandle ownedScope = entry.OwnedScope;
        ushort gen = entry.Generation;
        if (entry.IsDirty)
        {
            _dirtyCount--;
        }

        _animations.ReleaseForComponent(departingId);
        try { ReleaseControlSlotsForComponent(departingId); }
        catch (Exception ex) { failure ??= ex; }
        ReleaseDiagnosticsForComponent(departingId);

        entry.Instance = null;
        entry.OwnedScope = default;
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
        entry.CachedSafeAreaEpoch = 0;
        entry.CachedViewportEpoch = 0;
        entry.CachedBreakpointEpoch = 0;
        entry.CachedCultureEpoch = 0;
        entry.CachedCapabilitiesEpoch = 0;
        entry.CachedSystemMaterialProviderEpoch = 0;
        entry.CachedDegradeGlass = false;
        entry.CachedLowPowerMode = false;
        entry.CachedCascadingFingerprint = 0;
        entry.CascadingMask = 0;
        entry.DescendantCascadingMask = 0;
        entry.CachedNodeStart = 0;
        entry.CachedNodeCount = 0;
        entry.CachedUtf8Start = 0;
        entry.CachedUtf8Length = 0;
        entry.IsDirty = false;
        entry.IsActive = false;
        entry.IsInitialized = false;
        entry.IsRendering = false;
        entry.HasDirtyDescendant = false;
        entry.ReadsViewportSize = false;
        entry.DescendantReadsViewportSize = false;
        entry.ReadsBreakpoint = false;
        entry.DescendantReadsBreakpoint = false;
        entry.ReadsLocalization = false;
        entry.DescendantReadsLocalization = false;
        entry.ReadsDirection = false;
        entry.DescendantReadsDirection = false;
        entry.CachedInteractionSuppressed = false;
        entry.CachedEffectiveRtl = false;
        entry.CachedScopedDirection = TextDirection.Inherit;
        entry.Generation = gen;
        entry.NextFreeSlot = _freeListHead;
        _freeListHead = slot;
        _activeCount--;

        try
        {
            if (instance is not null)
            {
                instance.Detach();
                try { instance.OnUnmount(); }
                catch (Exception ex) { failure ??= ex; }
                if (instance is IDisposable disposable)
                {
                    disposable.Dispose();
                }
            }
        }
        finally
        {
            ownedScope.Dispose();
        }
    }

    internal bool TryGetComponent(ComponentId id, [NotNullWhen(true)] out RaviaComponent? component)
    {
        if (TryResolveSlot(id, out int slot) && _entries[slot].Instance is { } instance)
        {
            component = instance;
            return true;
        }

        component = null;
        return false;
    }

    internal bool IsComponentInteractionSuppressed(ComponentId id) =>
        TryResolveSlot(id, out int slot) && _entries[slot].CachedInteractionSuppressed;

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
        public RaviaServiceScopeHandle OwnedScope;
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
        public uint CachedSafeAreaEpoch;
        public uint CachedViewportEpoch;
        public uint CachedBreakpointEpoch;
        public uint CachedCultureEpoch;
        public uint CachedThemeEpoch;
        public uint CachedCapabilitiesEpoch;
        public uint CachedSystemMaterialProviderEpoch;
        public uint CachedSystemMaterialAvailabilityEpoch;
        public uint CachedNativeHostBackendEpoch;
        public ulong CachedCascadingFingerprint;
        public ulong CascadingMask;
        public ulong DescendantCascadingMask;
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
        public bool ReadsViewportSize;
        public bool DescendantReadsViewportSize;
        public bool ReadsBreakpoint;
        public bool DescendantReadsBreakpoint;
        public bool ReadsLocalization;
        public bool DescendantReadsLocalization;
        public bool ReadsDirection;
        public bool DescendantReadsDirection;
        public bool CachedInteractionSuppressed;
        public bool CachedEffectiveRtl;
        public bool CachedDegradeGlass;
        public bool CachedLowPowerMode;
        public bool CachedSystemMaterialSupported;
        public bool IsSyntheticAttachDirty;
        public TextDirection CachedScopedDirection;
    }
}
