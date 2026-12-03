namespace Ravia;

public ref partial struct FrameBuilder
{
    /// <summary>
    /// Opens a scrollable container with optional pull-to-refresh (<paramref name="enablePullToRefresh"/>,
    /// <paramref name="isRefreshing"/>, <paramref name="pullToRefreshThreshold"/>) and infinite-scroll
    /// (<paramref name="hasEndReachedHandler"/>, <paramref name="endReachedThreshold"/>) hooks (0 B GC).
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
        float endReachedThreshold) =>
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
            endReachedThreshold);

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
}
