using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;

namespace Ravia;

/// <summary>
/// Zero-GC component lifecycle, reconciliation, and dirty-invalidation host seam shared between
/// <see cref="FrameBuilder"/>, <c>Ravia.Compiler</c> generated code, and <c>M1b</c> subtree memoization.
/// </summary>
public interface IComponentHost
{
    /// <summary>Fixed-size zero-GC spring animation pool owned by this host.</summary>
    AnimationPool Animations { get; }

    /// <summary>Fixed-size zero-GC SDF tap-ripple pool owned by this host.</summary>
    RipplePool? Ripples => null;

    /// <summary>Lazy-allocated zero-GC FLIP layout-motion table (<c>transition-layout</c>) owned by this host.</summary>
    FlipLayoutTable? FlipLayouts => null;

    /// <summary>Lazy-allocated zero-GC cross-route <see cref="HeroKey"/> flight coordinator owned by this host.</summary>
    HeroFlightCoordinator? HeroFlights => null;

    /// <summary>Registers a cross-route <see cref="HeroKey"/> shared-element target for <paramref name="nodeIndex"/>.</summary>
    internal void RegisterHeroTarget(ComponentId ownerId, HeroKey heroKey, uint nodeIndex, in HeroRouteContext route)
    {
        _ = ownerId;
        _ = heroKey;
        _ = nodeIndex;
        _ = route;
    }

    /// <summary>Active OS accessibility and system appearance preferences cascaded at root slot key <c>2</c>.</summary>
    AccessibilityPreferences AccessibilityPreferences => AccessibilityPreferences.Default;

    /// <summary>
    /// Enqueues a zero-GC <see cref="RaviaCallback"/> to be drained strictly after
    /// <see cref="ComponentHost.PruneUnvisitedChildren"/> finishes unmounting outgoing children.
    /// </summary>
    void EnqueuePostPruneCallback(RaviaCallback callback)
    {
        _ = callback;
    }

    /// <summary>Root <see cref="IServiceProvider"/> configured on this host, or <c>null</c>.</summary>
    IServiceProvider? Services => null;

    /// <summary>Active non-null <see cref="IServiceProvider"/> for the currently rendering subtree.</summary>
    IServiceProvider ActiveServices => Services ?? EmptyServiceProvider.Instance;

    /// <summary>Optional reactive <see cref="ILocalization"/> attached to this host.</summary>
    ILocalization? Localization => null;

    /// <summary>Creates a child DI scope handle for mounting a <see cref="RaviaScopedAttribute"/> component.</summary>
    RaviaServiceScopeHandle BeginComponentScope(ComponentId parentId) =>
        throw new InvalidOperationException("This IComponentHost does not support scoped DI component lifetimes.");

    /// <summary>Pushes a temporary active service provider scope for constructing a scoped child component.</summary>
    void PushActiveServiceScope(IServiceProvider services)
    {
        _ = services;
    }

    /// <summary>Pops the most recently pushed active service provider scope.</summary>
    void PopActiveServiceScope()
    {
    }

    /// <summary>Mounts a newly constructed <see cref="RaviaScopedAttribute"/> child component and transfers ownership of <paramref name="scope"/> to this host.</summary>
    ComponentId MountScopedChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance,
        RaviaServiceScopeHandle scope) =>
        throw new InvalidOperationException("This IComponentHost does not support scoped DI component lifetimes.");

    /// <summary>Records that the currently rendering component read localization state for selective culture-epoch invalidation.</summary>
    void NotifyLocalizationRead()
    {
    }

    /// <summary>Zero-GC scroll state table owned by this host.</summary>
    ScrollStateTable ScrollStates { get; }

    /// <summary>Zero-GC variable-height virtualization prefix table owned by this host.</summary>
    VirtualizeStateTable VirtualizeStates { get; }

    /// <summary>Zero-GC single-line text input buffer table owned by this host.</summary>
    TextInputStateTable TextInputStates { get; }

    /// <summary>Zero-GC read-only <c>&lt;SelectionArea&gt;</c> state table owned by this host.</summary>
    SelectionAreaStateTable? SelectionAreas => null;

    /// <summary>OS accessibility text scale factor (clamped to <c>[0.5, 4.0]</c>, defaults to <c>1.0</c>).</summary>
    float OsTextScale => 1.0f;

    /// <summary>Zero-GC per-node <c>&lt;Image&gt;</c> slot table for post-layout bucket sizing.</summary>
    ImageSlotTable ImageSlots { get; }

    /// <summary>Zero-GC per-node <c>&lt;GpuViewport&gt;</c> slot table for offscreen GPU viewports.</summary>
    GpuViewportSlotTable ViewportSlots { get; }

    /// <summary>Zero-GC per-node <c>&lt;Video&gt;</c> slot table for single-pass YUV video playback.</summary>
    VideoSlotTable VideoSlots { get; }

    /// <summary>Zero-GC per-node <c>&lt;NativeHost&gt;</c> slot table for OS underlay surfaces.</summary>
    NativeHostSlotTable NativeHostSlots { get; }

    /// <summary>Optional OS-backed system material surface provider for <see cref="SystemMaterial"/> (default <c>null</c>).</summary>
    ISystemMaterialProvider? SystemMaterialProvider => null;

    /// <summary>Zero-GC per-node accessibility metadata table (<c>AriaLabel</c>, <c>&lt;Image Alt&gt;</c>, placeholders).</summary>
    AccessibilityMetadataTable AccessibilityMetadata { get; }

    /// <summary>Optional bounded zero-LOH image cache manager attached by the active host.</summary>
    ImageCacheManager? Images { get; }

    /// <summary>Optional proportional-font caret measurement and hit-testing provider (attached by host).</summary>
    ITextMetricsProvider? TextMetrics { get; }

    /// <summary>Optional platform clipboard provider (delegates to <see cref="Bridge"/>).</summary>
    IClipboard? Clipboard { get; }

    /// <summary>Zero-reflection platform capability bridge attached by the active host.</summary>
    IRaviaBridge Bridge { get; }

    /// <summary>Requests GPU image cache trimming (<paramref name="aggressive"/> drops all resident textures and resets the shelf atlas).</summary>
    void TrimImageCache(bool aggressive = false);

    /// <summary>Current monotonic render frame counter.</summary>
    uint CurrentFrame { get; }

    /// <summary>Active design-system <see cref="IStyleProvider"/> on this host, or <c>null</c> when unstyled (0 B GC).</summary>
    IStyleProvider? ActiveStyleProvider => null;

    /// <summary>Current monotonic design-system style version on this host (<c>0</c> when unstyled; 0 B GC).</summary>
    uint StyleVersion => 0u;

    /// <summary>
    /// Records that the currently rendering component read design-system styles (via <c>GetComponentStyle</c>,
    /// <c>ActiveStyleProvider</c>, or a styled primitive) for selective invalidation and memoization (0 B GC).
    /// </summary>
    void NotifyStyleRead(bool dependencyIncomplete = false)
    {
        _ = dependencyIncomplete;
    }

    /// <summary>
    /// Records that the currently rendering component captured the active visual placement <see cref="StyleScopeChain"/>
    /// for scope-aware memoization (0 B GC).
    /// </summary>
    void NotifyStyleScopeRead(bool dependencyIncomplete = false)
    {
        _ = dependencyIncomplete;
    }

    /// <summary>True when a <c>Ravia.Diagnostics</c> inspector session or overlay is currently attached (0 B GC fast path).</summary>
    bool IsDiagnosticsAttached => false;

    /// <summary>True when at least one transient live <see cref="StyleOverride"/> is active (0 B GC fast path).</summary>
    bool HasDiagnosticsOverrides => false;

    /// <summary>Resolves the host's effective root RTL state for <see cref="FrameArena"/> frame seeding (0 B GC).</summary>
    bool ResolveEffectiveRootRtl(bool arenaDefaultRtl) => arenaDefaultRtl;

    /// <summary>Marks the currently rendering component as dependent on <see cref="FrameBuilder.IsRtl"/> for fine-grained RTL memoization (0 B GC).</summary>
    void NotifyDirectionRead()
    {
    }

    /// <summary>Records the compile-time <paramref name="baseKey"/> corresponding to a loop-mixed <paramref name="stableKey"/> when attached.</summary>
    void RecordDiagnosticsBaseKey(ComponentId ownerId, uint stableKey, uint baseKey)
    {
        _ = ownerId;
        _ = stableKey;
        _ = baseKey;
    }

    /// <summary>Looks up a transient live <see cref="StyleOverride"/> for (<paramref name="componentId"/>, <paramref name="stableKey"/>).</summary>
    bool TryGetDiagnosticsStyleOverride(uint componentId, uint stableKey, out StyleOverride patch)
    {
        _ = componentId;
        _ = stableKey;
        patch = default;
        return false;
    }

    /// <summary>
    /// Looks up an already mounted child component matching
    /// (<paramref name="parentId"/>, <paramref name="callSiteId"/>, <paramref name="stableKey"/>)
    /// that has not yet been visited in the current render frame.
    /// </summary>
    /// <typeparam name="TChild">Expected concrete child component type.</typeparam>
    /// <param name="parentId">Parent component identifier.</param>
    /// <param name="callSiteId">Compile-time call-site identifier within the parent's <c>Render</c> method.</param>
    /// <param name="stableKey">Reconciliation key (or <c>0</c> for unkeyed static call sites).</param>
    /// <param name="child">Existing mounted child instance when found.</param>
    /// <param name="childId">Mounted generational identifier when found.</param>
    /// <returns><c>true</c> if a matching live child was reused with zero allocation; otherwise <c>false</c>.</returns>
    bool TryGetChild<TChild>(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        [NotNullWhen(true)] out TChild? child,
        out ComponentId childId)
        where TChild : RaviaComponent;

    /// <summary>
    /// Mounts a newly constructed child component under <paramref name="parentId"/>, assigns a fresh
    /// generational <see cref="ComponentId"/>, and marks it dirty for initial rendering.
    /// </summary>
    ComponentId MountChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance);

    /// <summary>
    /// Renders <paramref name="child"/> into <paramref name="builder"/> (or reuses a cached
    /// subtree slice when clean in <c>M1b</c>).
    /// </summary>
    void RenderChild(
        scoped ref FrameBuilder builder,
        RaviaComponent child,
        ComponentId childId,
        bool paramsChanged,
        bool forceRender = false);

    /// <summary>Binds a blittable <see cref="UiCommand"/> for an element rendered inside a typed fragment (0 B GC).</summary>
    void BindContextCommand(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        UiCommand command)
    {
        _ = ownerId;
        _ = stableKey;
        _ = slotId;
        _ = kind;
        _ = command;
    }

    /// <summary>Dispatches a previously bound <see cref="UiCommand"/> matching <paramref name="e"/> (0 B GC).</summary>
    bool TryInvokeContextCommand(ComponentId ownerId, ushort slotId, in UiEvent e)
    {
        _ = ownerId;
        _ = slotId;
        _ = e;
        return false;
    }

    /// <summary>
    /// Registers a post-layout size waiter for (<paramref name="ownerId"/>, <paramref name="stableKey"/>) so the
    /// bounded pre-present settle loop re-renders the component if <paramref name="nodeIndex"/>'s laid-out size differs from
    /// (<paramref name="expectedWidth"/>, <paramref name="expectedHeight"/>).
    /// </summary>
    void RegisterLayoutSettleWaiter(
        ComponentId ownerId,
        uint nodeIndex,
        float expectedWidth,
        float expectedHeight,
        uint stableKey = 0u)
    {
        _ = ownerId;
        _ = nodeIndex;
        _ = expectedWidth;
        _ = expectedHeight;
        _ = stableKey;
    }

    /// <summary>
    /// Reads the latest post-layout size measured for (<paramref name="ownerId"/>, <paramref name="stableKey"/>)'s
    /// registered layout-settle waiter (rebase-safe across memoized subtree replays, 0 B GC).
    /// </summary>
    bool TryGetSettledLayoutSize(ComponentId ownerId, out float width, out float height, uint stableKey = 0u)
    {
        _ = ownerId;
        _ = stableKey;
        width = 0f;
        height = 0f;
        return false;
    }

    /// <summary>
    /// Reads the latest post-layout <see cref="LayoutBox"/> measured for (<paramref name="ownerId"/>, <paramref name="stableKey"/>)'s
    /// registered layout-settle waiter (rebase-safe across memoized subtree replays, 0 B GC).
    /// </summary>
    bool TryGetSettledLayoutBox(ComponentId ownerId, out LayoutBox box, uint stableKey = 0u)
    {
        _ = ownerId;
        _ = stableKey;
        box = default;
        return false;
    }

    /// <summary>
    /// Global policy controlling when automatic default focus rings render on built-in primitives and controls
    /// (defaults to <see cref="FocusRingMode.Always"/>).
    /// </summary>
    FocusRingMode FocusRingMode => FocusRingMode.Always;

    /// <summary>Marks <paramref name="id"/> dirty for invalidation on the next demand-driven frame.</summary>
    void MarkComponentDirty(ComponentId id);

    /// <summary>Dispatches <paramref name="e"/> to <paramref name="slotId"/> on the live component <paramref name="id"/> (0 B GC).</summary>
    bool DispatchEvent(ComponentId id, int slotId, in UiEvent e)
    {
        _ = id;
        _ = slotId;
        _ = e;
        return false;
    }

    /// <summary>Registers a zero-GC LIFO <see cref="IBackHandler"/> owned by <paramref name="ownerId"/>.</summary>
    void RegisterBackHandler(ComponentId ownerId, IBackHandler handler)
    {
        _ = ownerId;
        _ = handler;
    }

    /// <summary>Unregisters a previously registered <see cref="IBackHandler"/> owned by <paramref name="ownerId"/>.</summary>
    void UnregisterBackHandler(ComponentId ownerId, IBackHandler handler)
    {
        _ = ownerId;
        _ = handler;
    }

    /// <summary>Registers a zero-GC directional <see cref="IEdgePanHandler"/> owned by <paramref name="ownerId"/>.</summary>
    void RegisterEdgePanHandler(ComponentId ownerId, IEdgePanHandler handler)
    {
        _ = ownerId;
        _ = handler;
    }

    /// <summary>Unregisters a previously registered <see cref="IEdgePanHandler"/> owned by <paramref name="ownerId"/>.</summary>
    void UnregisterEdgePanHandler(ComponentId ownerId, IEdgePanHandler handler)
    {
        _ = ownerId;
        _ = handler;
    }

    /// <summary>Registers a zero-GC bidirectional <see cref="IHorizontalPanHandler"/> owned by <paramref name="ownerId"/>.</summary>
    void RegisterHorizontalPanHandler(ComponentId ownerId, IHorizontalPanHandler handler)
    {
        _ = ownerId;
        _ = handler;
    }

    /// <summary>Unregisters a previously registered <see cref="IHorizontalPanHandler"/> owned by <paramref name="ownerId"/>.</summary>
    void UnregisterHorizontalPanHandler(ComponentId ownerId, IHorizontalPanHandler handler)
    {
        _ = ownerId;
        _ = handler;
    }

    /// <summary>Returns <c>true</c> if any mounted <see cref="IBackHandler"/> can currently handle Back or Escape.</summary>
    bool CanHandleBack(bool isEscape = false)
    {
        _ = isEscape;
        return false;
    }

    /// <summary>Records that the currently rendering component read raw <see cref="FrameBuilder.ViewportWidth"/> or <see cref="FrameBuilder.ViewportHeight"/>.</summary>
    void NotifyViewportSizeRead()
    {
    }

    /// <summary>Records that the currently rendering component evaluated a responsive Tailwind breakpoint via <see cref="FrameBuilder.IsBreakpointActive"/>.</summary>
    void NotifyBreakpointRead()
    {
    }

    /// <summary>Pushes a typed ambient cascading value onto the host's zero-boxing cascading stack (0 B steady-state GC).</summary>
    CascadingValueScope<T> PushCascadingValue<T>(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        string? name = null,
        bool isFixed = false)
    {
        _ = ownerId;
        _ = callSiteId;
        _ = stableKey;
        _ = value;
        _ = name;
        _ = isFixed;
        return default;
    }

    /// <summary>Reads the active ambient cascading value of type <typeparamref name="T"/> (optionally scoped by <paramref name="name"/>) and records the slot dependency on the currently rendering component.</summary>
    bool TryReadCascadingValue<T>(string? name, out T value)
    {
        _ = name;
        value = default!;
        return false;
    }

    /// <summary>Binds a typed captured-key event argument and named static thunk for the active render frame (0 B steady-state GC, zero boxing).</summary>
    void BindKeyedEvent<TArg>(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        TArg arg,
        KeyedEventThunk<TArg> thunk)
    {
        _ = ownerId;
        _ = stableKey;
        _ = slotId;
        _ = kind;
        _ = arg;
        _ = thunk;
    }

    /// <summary>Invokes a previously bound keyed event thunk matching <paramref name="e"/> (0 B GC, zero boxing).</summary>
    bool TryInvokeKeyedEvent(ComponentId ownerId, object ownerInstance, ushort slotId, in UiEvent e)
    {
        _ = ownerId;
        _ = ownerInstance;
        _ = slotId;
        _ = e;
        return false;
    }

    /// <summary>Zero-GC per-frame registry of gesture, draggable, and drop-target nodes owned by this host.</summary>
    GestureTargetTable? GestureTargets => null;

    /// <summary>Per-host zero-GC, zero-boxing in-app drag-and-drop session coordinator.</summary>
    DragSessionManager? DragSession => null;

    /// <summary>Zero-GC per-frame registry of window/route-scoped <c>&lt;ShortcutScope&gt;</c> containers.</summary>
    ShortcutScopeTable? ShortcutScopes => null;

    /// <summary>Live keyboard modifier bitmask currently held on the host window.</summary>
    KeyModifiers HeldModifiers => KeyModifiers.None;

    /// <summary>Registers a zero-GC <see cref="IModifierObserver"/> scoped to <paramref name="ownerId"/>'s mount lifetime.</summary>
    void RegisterModifierObserver(ComponentId ownerId, IModifierObserver observer)
    {
        _ = ownerId;
        _ = observer;
    }

    /// <summary>Unregisters a previously registered <see cref="IModifierObserver"/> owned by <paramref name="ownerId"/>.</summary>
    void UnregisterModifierObserver(ComponentId ownerId, IModifierObserver observer)
    {
        _ = ownerId;
        _ = observer;
    }

    /// <summary>Records the active-arena node index that received <paramref name="ownerId"/>'s resolved root style (0 B GC).</summary>
    void RecordStyledRootNode(ComponentId ownerId, uint nodeIndex)
    {
        _ = ownerId;
        _ = nodeIndex;
    }

    /// <summary>Records the <see cref="StyleConditionFlags"/> used when resolving <paramref name="ownerId"/>'s root style (0 B GC).</summary>
    void RecordStyledRootConditions(ComponentId ownerId, StyleConditionFlags conditions)
    {
        _ = ownerId;
        _ = conditions;
    }

    /// <summary>
    /// Reads the most recently laid-out viewport-space <see cref="LayoutBox"/> for
    /// (<paramref name="ownerId"/>, <paramref name="stableKey"/>) using an optional <paramref name="nodeIndexHint"/>
    /// for <c>O(1)</c> zero-GC lookup (falling back to tree scan if memoization rebased node indices).
    /// </summary>
    bool TryGetActiveLayoutBox(ComponentId ownerId, uint stableKey, ref uint nodeIndexHint, out LayoutBox box)
    {
        _ = ownerId;
        _ = stableKey;
        box = default;
        return false;
    }
}
