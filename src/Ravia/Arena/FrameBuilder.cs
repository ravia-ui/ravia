using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Stack-only zero-GC scene tree builder writing flat <see cref="ElementNode"/> and UTF-8 records
/// directly into a <see cref="FrameArena"/> with O(1) sibling linking and memoized subtree copying.
/// </summary>
public unsafe ref partial struct FrameBuilder
{
    /// <summary>Maximum supported container nesting depth.</summary>
    public const int MaxDepth = 64;

    internal FrameBuilderState _state;

    /// <summary>
    /// Canonical base style for <c>&lt;Button&gt;</c> primitives: horizontal centered row container
    /// (overridable by <c>Class</c> tokens).
    /// </summary>
    public static Style ButtonDefaultStyle => Style.Default with
    {
        Direction = FlexDirection.Row,
        AlignItems = AlignItems.Center,
        JustifyContent = JustifyContent.Center,
    };

    /// <summary>Creates a frame builder bound to <paramref name="arena"/>'s active half.</summary>
    internal FrameBuilder(
        FrameArena arena,
        uint generation,
        scoped in InteractionSnapshot interaction = default,
        IComponentHost? componentHost = null)
    {
        _state = new FrameBuilderState(arena, generation, in interaction, componentHost);
    }

    /// <summary>Number of nodes emitted so far in this frame.</summary>
    public readonly uint NodeCount => _state.NodeCount;

    /// <summary>Number of UTF-8 bytes emitted so far in this frame.</summary>
    public readonly uint Utf8ByteCount => _state.Utf8ByteCount;

    /// <summary>Number of <see cref="VisualEffect"/> side-table entries emitted so far in this frame.</summary>
    public readonly uint VisualEffectCount => _state.VisualEffectCount;

    /// <summary>Number of <see cref="RippleEffect"/> side-table entries emitted so far in this frame.</summary>
    public readonly uint RippleCount => _state.RippleCount;

    /// <summary>True while inside a <see cref="PushSuppressInteraction"/> scope (e.g., exiting <see cref="AnimatedPresence"/>).</summary>
    public readonly bool IsInteractionSuppressed => _state.IsInteractionSuppressed;

    /// <summary>Active <see cref="IComponentHost"/> bound to this builder, if any.</summary>
    internal readonly IComponentHost? ComponentHost => _state.ComponentHost;

    /// <summary>
    /// Enqueues a zero-GC callback to run after the current frame render and unmount prune pass
    /// complete (when <c>IsRendering</c> is <c>false</c> and <c>StateHasChanged()</c> is safe).
    /// </summary>
    public readonly void EnqueuePostPruneCallback(RaviaCallback callback)
    {
        _state.EnsureActive();
        _state.ComponentHost?.EnqueuePostPruneCallback(callback);
    }

    /// <summary>
    /// Pushes a stack-only scope that strips all <see cref="InteractionFlags"/> from emitted nodes
    /// (used by <see cref="AnimatedPresence"/> during <see cref="PresencePhase.Exiting"/>).
    /// </summary>
    [UnscopedRef]
    public InteractionSuppressionScope PushSuppressInteraction() => new(ref _state);

    /// <summary>Current container nesting depth.</summary>
    public readonly int Depth => _state.Depth;

    /// <summary>Returns <c>true</c> if any node, depth, secondary root, or UTF-8 slab append exceeded capacity and was safely skipped.</summary>
    public readonly bool Truncated => _state.Truncated;

    /// <summary>Active interaction snapshot queried by <see cref="IsHovered"/>, <see cref="IsPressed"/>, and <see cref="IsFocused"/>.</summary>
    public readonly InteractionSnapshot Interaction => _state.Interaction;

    /// <summary>Active per-frame logical safe-area and software keyboard insets (0 B GC).</summary>
    public readonly ref readonly SafeAreaInsets SafeAreaInsets => ref _state.SafeAreaInsets;

    /// <summary>Logical viewport width of the active frame in points (<c>0</c> if unbound).</summary>
    public readonly float ViewportWidth => _state.ReadViewportWidth();

    /// <summary>Logical viewport height of the active frame in points (<c>0</c> if unbound).</summary>
    public readonly float ViewportHeight => _state.ReadViewportHeight();

    /// <summary>Returns <c>true</c> when <paramref name="breakpoint"/> is active on the current viewport and marks the rendering component as breakpoint-dependent (0 B GC).</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsBreakpointActive(ResponsiveBreakpoints breakpoint) =>
        _state.IsBreakpointActive(breakpoint);

    /// <summary>Pushes a typed ambient cascading value onto the host's zero-boxing cascading stack (0 B steady-state GC).</summary>
    public readonly CascadingValueScope<T> PushCascadingValue<T>(
        ComponentId ownerId,
        uint callSiteId,
        uint stableKey,
        in T value,
        string? name = null,
        bool isFixed = false) =>
        _state.PushCascadingValue(ownerId, callSiteId, stableKey, in value, name, isFixed);

    /// <summary>Reads the active ambient cascading value of type <typeparamref name="T"/> (optionally scoped by <paramref name="name"/>) with 0 B GC and zero boxing.</summary>
    public readonly bool TryReadCascadingValue<T>(string? name, out T value) =>
        _state.TryReadCascadingValue(name, out value);

    /// <summary>
    /// Reads the settled <see cref="LayoutBox"/> for a <c>&lt;LayoutBox&gt;</c> container and registers
    /// its post-layout settle waiter keyed by (<paramref name="ownerId"/>, <paramref name="stableKey"/>) (0 B GC).
    /// </summary>
    public readonly LayoutBox BeginLayoutBox(ComponentId ownerId, uint stableKey, uint nodeIndex) =>
        _state.BeginLayoutBox(ownerId, stableKey, nodeIndex);

    /// <summary>Binds a typed captured-key event argument and named static thunk for the active render frame (0 B steady-state GC, zero boxing).</summary>
    public readonly void BindKeyedEvent<TArg>(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        TArg arg,
        KeyedEventThunk<TArg> thunk) =>
        _state.BindKeyedEvent(ownerId, stableKey, slotId, kind, arg, thunk);

    /// <summary>Raw unmanaged base pointer of the active UTF-8 slab (<c>null</c> if disposed or stale).</summary>
    internal readonly byte* Utf8BasePointer => _state.Utf8BasePointer;

    /// <summary>Owning arena instance for <see cref="ArenaInterpolatedStringHandler"/> generation checks.</summary>
    internal readonly FrameArena? Arena => _state.Arena;

    /// <summary>Captured frame generation counter.</summary>
    internal readonly uint Generation => _state.Generation;

    /// <summary>Returns <c>true</c> when this builder is active and in a position that can accept a new text node.</summary>
    internal readonly bool CanAcceptText => _state.CanAcceptText;

    /// <summary>
    /// Attaches an <see cref="InteractionSnapshot"/> and optional <see cref="IComponentHost"/> to an
    /// already-constructed <see cref="FrameBuilder"/> (for scenes driven by <c>FrameLoopController</c>).
    /// </summary>
    public void AttachContext(scoped in InteractionSnapshot interaction, IComponentHost? componentHost = null) =>
        _state.AttachContext(in interaction, componentHost);

    /// <summary>Returns <c>true</c> if the specified element is hovered in the current frame snapshot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsHovered(uint componentId, uint stableKey) =>
        _state.IsHovered(componentId, stableKey);

    /// <summary>Returns <c>true</c> if the specified element is pressed in the current frame snapshot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsPressed(uint componentId, uint stableKey) =>
        _state.IsPressed(componentId, stableKey);

    /// <summary>Returns <c>true</c> if the specified element holds keyboard focus in the current frame snapshot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsFocused(uint componentId, uint stableKey) =>
        _state.IsFocused(componentId, stableKey);

    /// <summary>
    /// Active global <see cref="FocusRingMode"/> configured on the attached <see cref="IComponentHost"/>
    /// (defaults to <see cref="FocusRingMode.Always"/> when no host is attached).
    /// </summary>
    public readonly FocusRingMode FocusRingMode => _state.FocusRingMode;

    /// <summary>
    /// Returns <c>true</c> when the specified element is focused AND the active <see cref="FocusRingMode"/>
    /// allows rendering an automatic default focus ring (0 B GC).
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool ShouldShowFocusRing(uint componentId, uint stableKey) =>
        _state.ShouldShowFocusRing(componentId, stableKey);

    /// <summary>
    /// Reads a laid-out <see cref="LayoutBox"/> from the previous frame's arena by <paramref name="nodeIndex"/> (0 B GC).
    /// </summary>
    public readonly bool TryGetPreviousLayoutBox(uint nodeIndex, out LayoutBox box)
    {
        if (_state.Arena is { } arena)
        {
            return arena.TryGetPreviousLayoutBox(nodeIndex, out box);
        }

        box = default;
        return false;
    }

    /// <summary>
    /// Reads or retargets a keyed zero-GC spring owned by <paramref name="ownerId"/> on the attached
    /// <see cref="IComponentHost.Animations"/> pool (falling back safely to <paramref name="target"/>
    /// when no host is attached).
    /// </summary>
    public readonly float UseSpring(
        ComponentId ownerId,
        uint key,
        float target,
        in SpringConfig config,
        out bool isAnimating) =>
        _state.UseSpring(ownerId, key, target, in config, out isAnimating);

    /// <summary>
    /// Reads or retargets a keyed zero-GC spring owned by <paramref name="ownerId"/> on the attached
    /// <see cref="IComponentHost.Animations"/> pool.
    /// </summary>
    public readonly float UseSpring(
        ComponentId ownerId,
        uint key,
        float target,
        in SpringConfig config) =>
        _state.UseSpring(ownerId, key, target, in config, out _);

    /// <summary>
    /// Attaches a post-layout GPU <see cref="VisualEffect"/> to <paramref name="style"/> via the
    /// active half-arena's side-table (0 B GC; no-op when <paramref name="effect"/> is identity).
    /// </summary>
    public void AttachVisualEffect(ref Style style, in VisualEffect effect) =>
        _state.AttachVisualEffect(ref style, in effect);

    /// <summary>
    /// Reads or retargets a keyed zero-GC cubic-Bézier tween owned by <paramref name="ownerId"/> on
    /// the attached <see cref="IComponentHost.Animations"/> pool (snapping to <paramref name="target"/> when unbound).
    /// </summary>
    public readonly float UseTween(
        ComponentId ownerId,
        uint key,
        float target,
        float durationSeconds,
        in EasingCurve curve,
        out bool isAnimating) =>
        _state.UseTween(ownerId, key, target, durationSeconds, in curve, out isAnimating);

    /// <summary>Reads or retargets a keyed zero-GC cubic-Bézier tween owned by <paramref name="ownerId"/>.</summary>
    public readonly float UseTween(
        ComponentId ownerId,
        uint key,
        float target,
        float durationSeconds,
        in EasingCurve curve) =>
        _state.UseTween(ownerId, key, target, durationSeconds, in curve, out _);

    /// <summary>
    /// Advances a continuous keyed looping animation between <paramref name="from"/> and <paramref name="to"/>
    /// on the attached <see cref="IComponentHost.Animations"/> pool (0 B GC).
    /// </summary>
    public readonly float UseLoop(
        ComponentId ownerId,
        uint key,
        float from,
        float to,
        float durationSeconds,
        in EasingCurve curve,
        LoopMode mode,
        out bool isAnimating,
        bool isDecorative = true) =>
        _state.UseLoop(ownerId, key, from, to, durationSeconds, in curve, mode, out isAnimating, isDecorative);

    /// <summary>Advances a continuous keyed looping animation between <paramref name="from"/> and <paramref name="to"/> (0 B GC).</summary>
    public readonly float UseLoop(
        ComponentId ownerId,
        uint key,
        float from,
        float to,
        float durationSeconds,
        in EasingCurve curve,
        LoopMode mode = LoopMode.Repeat,
        bool isDecorative = true) =>
        _state.UseLoop(ownerId, key, from, to, durationSeconds, in curve, mode, out _, isDecorative);

    /// <summary>Returns the normalized <c>[0, 1)</c> phase of a continuous keyed loop on the attached animation pool (0 B GC).</summary>
    public readonly float UseLoopPhase(
        ComponentId ownerId,
        uint key,
        float durationSeconds,
        LoopMode mode,
        out bool isAnimating,
        bool isDecorative = true) =>
        _state.UseLoopPhase(ownerId, key, durationSeconds, mode, out isAnimating, isDecorative);

    /// <summary>Returns the normalized <c>[0, 1)</c> phase of a continuous keyed loop (0 B GC).</summary>
    public readonly float UseLoopPhase(
        ComponentId ownerId,
        uint key,
        float durationSeconds,
        LoopMode mode = LoopMode.Repeat,
        bool isDecorative = true) =>
        _state.UseLoopPhase(ownerId, key, durationSeconds, mode, out _, isDecorative);

    /// <summary>
    /// Interpolates a <see cref="ColorToken"/> using the active <see cref="FrameArena.ActivePalette"/>,
    /// restoring the target <see cref="ThemeColorId"/> once settled (0 B GC).
    /// </summary>
    public readonly ColorToken UseColorTransition(
        ComponentId ownerId,
        uint key,
        ColorToken target,
        float durationSeconds,
        in EasingCurve curve,
        out bool isAnimating) =>
        _state.UseColorTransition(ownerId, key, target, durationSeconds, in curve, out isAnimating);

    /// <summary>Interpolates a <see cref="ColorToken"/> using the active <see cref="FrameArena.ActivePalette"/> (0 B GC).</summary>
    public readonly ColorToken UseColorTransition(
        ComponentId ownerId,
        uint key,
        ColorToken target,
        float durationSeconds,
        in EasingCurve curve) =>
        _state.UseColorTransition(ownerId, key, target, durationSeconds, in curve, out _);

    /// <summary>
    /// Applies declarative Tailwind transitions (<see cref="TransitionSpec"/>) to <paramref name="style"/>
    /// and <paramref name="effect"/> via lazy animation slots (0 B GC; no-op when no host is attached).
    /// </summary>
    public readonly bool ApplyTransition(
        ComponentId ownerId,
        uint stableKey,
        ref Style style,
        ref VisualEffect effect,
        ref bool hasEffect,
        in TransitionSpec spec) =>
        _state.ApplyTransition(ownerId, stableKey, ref style, ref effect, ref hasEffect, in spec);

    /// <summary>
    /// Composes a built-in looping <see cref="PresetAnimation"/> (<c>animate-spin</c>/<c>pulse</c>/<c>bounce</c>/<c>ping</c>)
    /// onto <paramref name="effect"/> (0 B GC; no-op when no host is attached).
    /// </summary>
    public readonly void ApplyPresetAnimation(
        ComponentId ownerId,
        uint stableKey,
        ref Style style,
        ref VisualEffect effect,
        ref bool hasEffect,
        PresetAnimation preset) =>
        _state.ApplyPresetAnimation(ownerId, stableKey, ref style, ref effect, ref hasEffect, preset);

    /// <summary>
    /// Looks up a previously mounted child component on the attached <see cref="IComponentHost"/>
    /// with zero steady-state GC allocation.
    /// </summary>
    public readonly bool TryGetChild<TChild>(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        [NotNullWhen(true)] out TChild? child,
        out ComponentId childId)
        where TChild : RaviaComponent =>
        _state.TryGetChild(parentId, callSiteId, stableKey, out child, out childId);

    /// <summary>Mounts a newly constructed child component on the attached <see cref="IComponentHost"/>.</summary>
    public readonly ComponentId MountChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance) =>
        _state.MountChild(parentId, callSiteId, stableKey, instance);

    /// <summary>Renders a mounted child component (or reuses its memoized arena slice) through the attached <see cref="IComponentHost"/>.</summary>
    public void RenderChild(RaviaComponent child, ComponentId childId, bool paramsChanged, bool forceRender = false)
    {
        _state.EnsureActive();
        IComponentHost host = _state.RequireComponentHost();
        host.RenderChild(ref this, child, childId, paramsChanged, forceRender);
    }

    /// <summary>
    /// Binds a blittable <see cref="UiCommand"/> for an element emitted inside a <see cref="RenderFragment{TContext}"/>
    /// (0 B steady-state GC; pruned automatically on frame completion or unmount).
    /// </summary>
    public readonly void BindContextCommand(
        ComponentId ownerId,
        uint stableKey,
        ushort slotId,
        UiEventKind kind,
        UiCommand command) =>
        _state.BindContextCommand(ownerId, stableKey, slotId, kind, command);

    /// <summary>
    /// Registers a post-layout size waiter for <paramref name="ownerId"/> so the host's bounded
    /// pre-present settle loop re-renders the component if <paramref name="nodeIndex"/>'s laid-out
    /// size differs from (<paramref name="expectedWidth"/>, <paramref name="expectedHeight"/>).
    /// </summary>
    public readonly void RegisterLayoutSettleWaiter(
        ComponentId ownerId,
        uint nodeIndex,
        float expectedWidth,
        float expectedHeight) =>
        _state.RegisterLayoutSettleWaiter(ownerId, nodeIndex, expectedWidth, expectedHeight);

    /// <summary>
    /// Reads the latest post-layout size measured for <paramref name="ownerId"/>'s layout-settle waiter
    /// (rebase-safe across memoized subtree replays, 0 B GC).
    /// </summary>
    public readonly bool TryGetSettledLayoutSize(ComponentId ownerId, out float width, out float height) =>
        _state.TryGetSettledLayoutSize(ownerId, out width, out height);

    /// <summary>
    /// Opens a horizontal row container, defaulting <see cref="Style.Direction"/> to <see cref="FlexDirection.Row"/>
    /// while preserving explicit <see cref="FlexDirection.RowReverse"/> (<c>flex-row-reverse</c>) and CSS Grid layouts.
    /// </summary>
    public uint OpenRow(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.OpenRow(in style, componentId, stableKey, interaction, eventSlotId, rippleColorMode);

    /// <summary>
    /// Opens a vertical column container, defaulting <see cref="Style.Direction"/> to <see cref="FlexDirection.Column"/>
    /// while preserving explicit <see cref="FlexDirection.ColumnReverse"/> (<c>flex-col-reverse</c>) and CSS Grid layouts.
    /// </summary>
    public uint OpenCol(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.OpenCol(in style, componentId, stableKey, interaction, eventSlotId, rippleColorMode);

    /// <summary>Opens a generic box container preserving <paramref name="style"/>'s Flexbox or CSS Grid layout.</summary>
    public uint OpenBox(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.OpenBox(in style, componentId, stableKey, interaction, eventSlotId, rippleColorMode);

    /// <summary>
    /// Opens an interactive button container (defaults to <see cref="InteractionFlags.Clickable"/>,
    /// <see cref="InteractionFlags.Hoverable"/>, and <see cref="InteractionFlags.Focusable"/>),
    /// applying an automatic outer <see cref="ThemeColorId.FocusRing"/> when focused and
    /// <paramref name="applyDefaultFocusRing"/> is <c>true</c>.
    /// </summary>
    public uint OpenButton(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.OpenButton(in style, componentId, stableKey, interaction, eventSlotId, applyDefaultFocusRing, rippleColorMode);

    /// <summary>Closes the most recently opened row container.</summary>
    public void CloseRow() => _state.CloseContainer();

    /// <summary>Closes the most recently opened column container.</summary>
    public void CloseCol() => _state.CloseContainer();

    /// <summary>Closes the most recently opened box container.</summary>
    public void CloseBox() => _state.CloseContainer();

    /// <summary>Closes the most recently opened button container.</summary>
    public void CloseButton() => _state.CloseContainer();

    /// <summary>
    /// Opens a 2-node <c>&lt;ScrollView&gt;</c> (outer viewport with clipping + inner unconstrained
    /// scroll-content box) backed by <see cref="IComponentHost.ScrollStates"/>.
    /// </summary>
    public uint OpenScrollView(
        in Style style,
        ScrollDirection direction = ScrollDirection.Vertical,
        bool showScrollbar = true,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Scrollable,
        ushort eventSlotId = ElementNode.NoEventSlot,
        int scrollToEndKey = 0) =>
        _state.OpenScrollView(in style, direction, showScrollbar, componentId, stableKey, interaction, eventSlotId, scrollToEndKey);

    /// <summary>Closes the active <c>&lt;ScrollView&gt;</c>, emitting optional overlay scrollbar thumbs.</summary>
    public void CloseScrollView() => _state.CloseScrollView();

    /// <summary>
    /// Begins a variable-extent <c>&lt;Virtualize&gt;</c> window inside an enclosing <c>&lt;ScrollView&gt;</c>,
    /// emitting the leading spacer and returning the visible item range with 0 B steady-state GC allocation.
    /// </summary>
    public VirtualizeWindow BeginVirtualize(
        uint componentId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize = 40f,
        int overscan = 3,
        int resetKey = 0,
        Orientation orientation = Orientation.Vertical) =>
        _state.BeginVirtualize(componentId, stableKey, itemCount, estimatedItemSize, overscan, resetKey, orientation);

    /// <summary>Opens a thin <c>FlexShrink = 0</c> item wrapper for <paramref name="itemIndex"/> and records it for variable-extent measurement.</summary>
    public uint BeginVirtualizeItem(int slotIndex, int itemIndex, Orientation orientation = Orientation.Vertical) =>
        _state.BeginVirtualizeItem(slotIndex, itemIndex, orientation);

    /// <summary>Closes the active <c>&lt;Virtualize&gt;</c> item wrapper.</summary>
    public void EndVirtualizeItem() => _state.EndVirtualizeItem();

    /// <summary>Ends a <c>&lt;Virtualize&gt;</c> window, emitting the bottom spacer.</summary>
    public void EndVirtualize(in VirtualizeWindow window) => _state.EndVirtualize(in window);

    /// <summary>
    /// Emits a single-line desktop <c>&lt;TextInput&gt;</c> backed by a zero-GC pooled UTF-8 editing buffer,
    /// selection highlight quad, horizontal panning, and solid focused caret (0.0% idle CPU).
    /// </summary>
    public uint TextInput(
        in Style style,
        string? value = null,
        bool hasControlledValue = false,
        ReadOnlySpan<byte> placeholderUtf8 = default,
        bool isPassword = false,
        bool isReadOnly = false,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.PointerCapture,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        uint userKey = 0,
        AutofillContentType autofill = AutofillContentType.None) =>
        _state.TextInput(
            in style,
            value,
            hasControlledValue,
            placeholderUtf8,
            isPassword,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey,
            autofill);

    /// <summary>
    /// Overload of <see cref="TextInput"/> accepting a dynamic managed <paramref name="placeholder"/> string
    /// (encoded via stack UTF-8 buffer when <c>&lt;= 256</c> bytes).
    /// </summary>
    public uint TextInputWithPlaceholder(
        in Style style,
        string? value,
        bool hasControlledValue,
        string? placeholder,
        bool isPassword = false,
        bool isReadOnly = false,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.PointerCapture,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        uint userKey = 0,
        AutofillContentType autofill = AutofillContentType.None)
    {
        if (string.IsNullOrEmpty(placeholder))
        {
            return _state.TextInput(
                in style,
                value,
                hasControlledValue,
                ReadOnlySpan<byte>.Empty,
                isPassword,
                isReadOnly,
                componentId,
                stableKey,
                interaction,
                eventSlotId,
                applyDefaultFocusRing,
                userKey,
                autofill);
        }

        int byteCount = System.Text.Encoding.UTF8.GetByteCount(placeholder);
        if (byteCount <= 256)
        {
            Span<byte> buf = stackalloc byte[byteCount];
            int written = System.Text.Encoding.UTF8.GetBytes(placeholder, buf);
            return _state.TextInput(
                in style,
                value,
                hasControlledValue,
                buf[..written],
                isPassword,
                isReadOnly,
                componentId,
                stableKey,
                interaction,
                eventSlotId,
                applyDefaultFocusRing,
                userKey,
                autofill);
        }

        return _state.TextInput(
            in style,
            value,
            hasControlledValue,
            System.Text.Encoding.UTF8.GetBytes(placeholder),
            isPassword,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey,
            autofill);
    }

    /// <summary>
    /// Opens an in-arena <see cref="StyleFlags.OverlayPortal"/> container (<c>&lt;Popover&gt;</c> or
    /// <c>&lt;Tooltip&gt;</c>) automatically anchored to the enclosing element, escaping ancestor clips
    /// and laying out in the same frame in 1 GPU draw call.
    /// </summary>
    public uint OpenOverlay(
        in Style style,
        OverlayPlacement placement = OverlayPlacement.BottomStart,
        short offsetPx = 6,
        bool dismissOnOutsideClick = true,
        bool trapFocus = false,
        bool occludesPointer = true,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.OpenOverlay(
            in style,
            placement,
            offsetPx,
            dismissOnOutsideClick,
            trapFocus,
            occludesPointer,
            componentId,
            stableKey,
            interaction,
            eventSlotId);

    /// <summary>Closes the active <see cref="StyleFlags.OverlayPortal"/> container.</summary>
    public void CloseOverlay() => _state.CloseOverlay();

    /// <summary>Emits a leaf box container node.</summary>
    public uint Box(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.Box(in style, componentId, stableKey, interaction, eventSlotId, rippleColorMode);

    /// <summary>Emits a built-in curated monochrome <see cref="RaviaIcon"/> leaf node (0 B GC).</summary>
    public uint Icon(
        in Style style,
        RaviaIcon icon,
        float strokeWidth = 0f,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.Icon(in style, icon, strokeWidth, componentId, stableKey, interaction, eventSlotId, rippleColorMode);

    /// <summary>Emits a custom monochrome SVG path <c>&lt;Icon&gt;</c> leaf node from UTF-8 bytes (0 B GC).</summary>
    public uint IconPath(
        in Style style,
        ReadOnlySpan<byte> svgPathUtf8,
        float viewBox = 24f,
        float strokeWidth = 0f,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.IconPath(in style, svgPathUtf8, viewBox, strokeWidth, componentId, stableKey, interaction, eventSlotId, rippleColorMode);

    /// <summary>Emits a custom monochrome SVG path <c>&lt;Icon&gt;</c> leaf node from a managed string (0 B GC for paths &lt;= 512 bytes).</summary>
    public uint IconPath(
        in Style style,
        string? svgPath,
        float viewBox = 24f,
        float strokeWidth = 0f,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        RippleColorMode rippleColorMode = RippleColorMode.Auto) =>
        _state.IconPath(in style, svgPath, viewBox, strokeWidth, componentId, stableKey, interaction, eventSlotId, rippleColorMode);

    /// <summary>Appends an explicit single-pass SDF <see cref="RippleEffect"/> targeting an emitted node (0 B GC).</summary>
    public bool EmitRipple(in RippleEffect effect) => _state.EmitRipple(in effect);

    /// <summary>
    /// Emits a multi-line wrapped <c>&lt;TextArea&gt;</c> backed by a zero-GC pooled UTF-8 editing buffer,
    /// per-line selection highlight quads, vertical scrolling, and solid focused caret (0.0% idle CPU).
    /// </summary>
    public uint TextArea(
        in Style style,
        string? value = null,
        bool hasControlledValue = false,
        ReadOnlySpan<byte> placeholderUtf8 = default,
        int rows = 4,
        bool isReadOnly = false,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.PointerCapture,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        uint userKey = 0) =>
        _state.TextArea(
            in style,
            value,
            hasControlledValue,
            placeholderUtf8,
            rows,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey);

    /// <summary>
    /// Overload of <see cref="TextArea"/> accepting a dynamic managed <paramref name="placeholder"/> string
    /// (encoded via stack UTF-8 buffer when <c>&lt;= 512</c> bytes).
    /// </summary>
    public uint TextAreaWithPlaceholder(
        in Style style,
        string? value,
        bool hasControlledValue,
        string? placeholder,
        int rows = 4,
        bool isReadOnly = false,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.PointerCapture,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        uint userKey = 0)
    {
        if (string.IsNullOrEmpty(placeholder))
        {
            return _state.TextArea(
                in style,
                value,
                hasControlledValue,
                ReadOnlySpan<byte>.Empty,
                rows,
                isReadOnly,
                componentId,
                stableKey,
                interaction,
                eventSlotId,
                applyDefaultFocusRing,
                userKey);
        }

        int byteCount = System.Text.Encoding.UTF8.GetByteCount(placeholder);
        if (byteCount <= 512)
        {
            Span<byte> buf = stackalloc byte[byteCount];
            int written = System.Text.Encoding.UTF8.GetBytes(placeholder, buf);
            return _state.TextArea(
                in style,
                value,
                hasControlledValue,
                buf[..written],
                rows,
                isReadOnly,
                componentId,
                stableKey,
                interaction,
                eventSlotId,
                applyDefaultFocusRing,
                userKey);
        }

        return _state.TextArea(
            in style,
            value,
            hasControlledValue,
            System.Text.Encoding.UTF8.GetBytes(placeholder),
            rows,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey);
    }

    /// <summary>
    /// Emits a zero-GC leaf <c>&lt;Image&gt;</c> node backed by the 2-tier bounded GPU texture cache.
    /// </summary>
    public uint Image(
        in Style style,
        in ImageSource source,
        ImageFit? fitOverride = null,
        ColorToken placeholderBackground = default,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? altText = null,
        bool gapless = false,
        string? thumbHash = null,
        string? blurHash = null,
        int transitionMs = 0) =>
        _state.Image(
            in style,
            in source,
            fitOverride,
            placeholderBackground,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            altText,
            gapless: gapless,
            thumbHash: thumbHash,
            blurHash: blurHash,
            transitionMs: transitionMs);

    /// <summary>
    /// Opens a zero-GC <c>&lt;GpuViewport&gt;</c> container hosting an offscreen <see cref="IGpuViewport"/>
    /// texture with optional <c>.ravia</c> overlay children composited seamlessly on top.
    /// </summary>
    public uint OpenGpuViewport(
        in Style style,
        IGpuViewport? viewport,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? ariaLabel = null) =>
        _state.OpenGpuViewport(
            in style,
            viewport,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            ariaLabel);

    /// <summary>Closes the active <c>&lt;GpuViewport&gt;</c> container.</summary>
    public void CloseGpuViewport() => _state.CloseGpuViewport();

    /// <summary>
    /// Opens a zero-GC <c>&lt;Video&gt;</c> container hosting either a single-pass YUV GPU surface
    /// or (when <see cref="VideoProps.DrmProtected"/> is <c>true</c>) an automatic <c>&lt;NativeHost&gt;</c>
    /// hardware DRM underlay with optional <c>.ravia</c> overlay controls on top.
    /// </summary>
    public uint OpenVideo(
        in Style style,
        in VideoProps props,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? ariaLabel = null) =>
        _state.OpenVideo(
            in style,
            in props,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            ariaLabel);

    /// <summary>Closes the active <c>&lt;Video&gt;</c> container.</summary>
    public void CloseVideo() => _state.CloseVideo();

    /// <summary>
    /// Opens a zero-GC <c>&lt;NativeHost&gt;</c> underlay container punching an anti-aliased transparent
    /// hole in Ravia's swapchain while rendering optional <c>.ravia</c> overlay children cleanly on top.
    /// </summary>
    public uint OpenNativeHost(
        in Style style,
        INativeHostSurface? host,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot,
        string? ariaLabel = null) =>
        _state.OpenNativeHost(
            in style,
            host,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            ariaLabel);

    /// <summary>Closes the active <c>&lt;NativeHost&gt;</c> container.</summary>
    public void CloseNativeHost() => _state.CloseNativeHost();

    /// <summary>
    /// Attaches an explicit accessibility label (<c>AriaLabel</c> or <c>&lt;Image Alt&gt;</c>) to
    /// <paramref name="nodeIndex"/> in the host's zero-GC metadata table (0 B GC for literal strings).
    /// </summary>
    public void SetAccessibilityLabel(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        string? label) =>
        _state.SetAccessibilityLabel(nodeIndex, componentId, stableKey, label);

    /// <summary>Emits a UTF-8 text leaf node from a pre-encoded UTF-8 byte span.</summary>
    public uint Text(
        in Style style,
        scoped ReadOnlySpan<byte> utf8Text,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.Text(in style, utf8Text, componentId, stableKey, interaction, eventSlotId);

    /// <summary>Emits a UTF-8 text leaf node formatted zero-GC via <see cref="ArenaInterpolatedStringHandler"/>.</summary>
    public uint Text(
        in Style style,
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.Text(in style, handler, componentId, stableKey, interaction, eventSlotId);

    /// <summary>
    /// Copies a contiguous component subtree slice (nodes + UTF-8 slab bytes) from the previous
    /// half-arena into the active half-arena, rebasing all internal indices and text offsets with 0 B GC.
    /// </summary>
    internal bool TryCopySubtreeFromPreviousHalf(
        uint expectedPrevGeneration,
        uint prevNodeStart,
        uint prevNodeCount,
        uint prevUtf8Start,
        uint prevUtf8Length,
        out uint dstNodeStart,
        out uint dstUtf8Start) =>
        _state.TryCopySubtreeFromPreviousHalf(
            expectedPrevGeneration,
            prevNodeStart,
            prevNodeCount,
            prevUtf8Start,
            prevUtf8Length,
            out dstNodeStart,
            out dstUtf8Start);
}
