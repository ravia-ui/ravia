namespace Ravia;

public ref partial struct FrameBuilder
{
    /// <summary>
    /// Opens a scrollable container with optional pull-to-refresh (<paramref name="enablePullToRefresh"/>,
    /// <paramref name="isRefreshing"/>, <paramref name="pullToRefreshThreshold"/>), infinite-scroll
    /// (<paramref name="hasEndReachedHandler"/>, <paramref name="endReachedThreshold"/>), and imperative
    /// <paramref name="controller"/> hooks (0 B GC).
    /// </summary>
    public uint OpenScrollView(
        in Style style,
        ScrollDirection direction,
        bool showScrollbar,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        int scrollToEndKey,
        bool enablePullToRefresh,
        bool isRefreshing,
        float pullToRefreshThreshold,
        bool hasEndReachedHandler,
        float endReachedThreshold,
        RaviaScrollController? controller = null,
        ScrollbarVisibility? scrollbarVisibility = null) =>
        _state.OpenScrollView(
            in style,
            direction,
            showScrollbar,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            scrollToEndKey,
            enablePullToRefresh,
            isRefreshing,
            pullToRefreshThreshold,
            hasEndReachedHandler,
            endReachedThreshold,
            controller,
            scrollbarVisibility);

    /// <summary>
    /// Begins a virtualized item window along <paramref name="orientation"/> with optional declarative
    /// scroll-into-view (<paramref name="ensureVisibleIndex"/>, <paramref name="ensureVisibleMargin"/>,
    /// <paramref name="ensureVisibleKey"/>) in O(log N) with 0 B steady-state GC allocation.
    /// </summary>
    public VirtualizeWindow BeginVirtualize(
        uint componentId,
        uint stableKey,
        int itemCount,
        float estimatedItemSize,
        int overscan,
        int resetKey,
        Orientation orientation,
        int ensureVisibleIndex,
        float ensureVisibleMargin = 0f,
        int ensureVisibleKey = 0) =>
        _state.BeginVirtualize(
            componentId,
            stableKey,
            itemCount,
            estimatedItemSize,
            overscan,
            resetKey,
            orientation,
            ensureVisibleIndex,
            ensureVisibleMargin,
            ensureVisibleKey);

    /// <summary>Sets or resets a keyed spring's current value immediately (0 B GC).</summary>
    public readonly void SetSpringValue(ComponentId ownerId, uint key, float value, in SpringConfig config) =>
        _state.SetSpringValue(ownerId, key, value, in config);

    /// <summary>Updates a keyed spring's velocity without altering its current position (0 B GC).</summary>
    public readonly void SetSpringVelocity(ComponentId ownerId, uint key, float velocity) =>
        _state.SetSpringVelocity(ownerId, key, velocity);

    /// <summary>
    /// Seeds a keyed spring at <paramref name="fromValue"/> with <paramref name="initialVelocity"/>
    /// and retargets it toward <paramref name="target"/> (0 B GC).
    /// </summary>
    public readonly void KickSpring(
        ComponentId ownerId,
        uint key,
        float fromValue,
        float target,
        float initialVelocity,
        in SpringConfig config) =>
        _state.KickSpring(ownerId, key, fromValue, target, initialVelocity, in config);

    /// <summary>
    /// Registers a keyed post-layout settle waiter on <paramref name="nodeIndex"/> so components
    /// can read exact laid-out box dimensions across frames (0 B GC).
    /// </summary>
    public readonly void RegisterLayoutSettleWaiter(
        ComponentId ownerId,
        uint nodeIndex,
        float expectedWidth,
        float expectedHeight,
        uint stableKey) =>
        _state.RegisterLayoutSettleWaiter(ownerId, nodeIndex, expectedWidth, expectedHeight, stableKey);

    /// <summary>
    /// Attaches an explicit semantic <see cref="AccessibilityRole"/> override to <paramref name="nodeIndex"/>
    /// with 0 B steady-state GC allocation.
    /// </summary>
    public readonly void SetAccessibilityRole(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        AccessibilityRole role) =>
        _state.SetAccessibilityRole(nodeIndex, componentId, stableKey, role);

    /// <summary>
    /// Attaches an explicit UTF-8 accessibility state value (e.g., <c>"On"</c>, <c>"72%"</c>) to
    /// <paramref name="nodeIndex"/> with 0 B steady-state GC allocation.
    /// </summary>
    public readonly void SetAccessibilityValue(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        scoped ReadOnlySpan<byte> utf8Value) =>
        _state.SetAccessibilityValue(nodeIndex, componentId, stableKey, utf8Value);

    /// <summary>True when a <c>Ravia.Diagnostics</c> inspector session or overlay is currently attached (0 B GC).</summary>
    public readonly bool IsDiagnosticsAttached => _state.IsDiagnosticsAttached;

    /// <summary>
    /// Records the compile-time <paramref name="baseKey"/> corresponding to a loop-mixed <paramref name="stableKey"/>
    /// when <see cref="IsDiagnosticsAttached"/> is <c>true</c> (0 B GC steady-state).
    /// </summary>
    public readonly void RecordDiagnosticsBaseKey(ComponentId ownerId, uint stableKey, uint baseKey) =>
        _state.RecordDiagnosticsBaseKey(ownerId, stableKey, baseKey);

    internal static FrameBuilder CreateForDiagnosticsOverlay(
        FrameArena arena,
        uint generation,
        uint attachContainerIdx,
        uint attachLastChildIdx) =>
        new(FrameBuilderState.CreateForDiagnosticsOverlay(arena, generation, attachContainerIdx, attachLastChildIdx));

    private FrameBuilder(FrameBuilderState state)
    {
        _state = state;
    }

    /// <summary>
    /// Attaches an explicit <c>TestId</c> lookup identifier to <paramref name="nodeIndex"/> with
    /// 0 B steady-state GC allocation (used by <c>Ravia.Testing</c> <c>FindByKeyAsync</c> and live E2E drivers).
    /// </summary>
    public readonly void SetTestId(
        uint nodeIndex,
        uint componentId,
        uint stableKey,
        string? testId) =>
        _state.SetTestId(nodeIndex, componentId, stableKey, testId);

    /// <summary>
    /// Emits a single-line <c>&lt;TextInput&gt;</c> that optionally synchronizes its UTF-8 buffer directly
    /// from <paramref name="syncUtf8"/> on Frame 1 and external updates with 0 B GC.
    /// </summary>
    public uint TextInputUtf8Sync(
        in Style style,
        scoped ReadOnlySpan<byte> syncUtf8,
        bool applySyncUtf8,
        scoped ReadOnlySpan<byte> placeholderUtf8 = default,
        bool isPassword = false,
        bool isReadOnly = false,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable | InteractionFlags.KeyInput | InteractionFlags.PointerCapture,
        ushort eventSlotId = ElementNode.NoEventSlot,
        bool applyDefaultFocusRing = true,
        uint userKey = 0,
        AutofillContentType autofill = AutofillContentType.None) =>
        _state.TextInputUtf8Sync(
            in style,
            syncUtf8,
            applySyncUtf8,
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
}
