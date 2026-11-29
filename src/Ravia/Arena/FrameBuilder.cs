using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Stack-only zero-GC scene tree builder writing flat <see cref="ElementNode"/> and UTF-8 records
/// directly into a <see cref="FrameArena"/> with O(1) sibling linking and memoized subtree copying.
/// </summary>
public unsafe ref struct FrameBuilder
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

    /// <summary>Current container nesting depth.</summary>
    public readonly int Depth => _state.Depth;

    /// <summary>Returns <c>true</c> if any node, depth, secondary root, or UTF-8 slab append exceeded capacity and was safely skipped.</summary>
    public readonly bool Truncated => _state.Truncated;

    /// <summary>Active interaction snapshot queried by <see cref="IsHovered"/>, <see cref="IsPressed"/>, and <see cref="IsFocused"/>.</summary>
    public readonly InteractionSnapshot Interaction => _state.Interaction;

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
    public void RenderChild(RaviaComponent child, ComponentId childId, bool paramsChanged)
    {
        _state.EnsureActive();
        IComponentHost host = _state.RequireComponentHost();
        host.RenderChild(ref this, child, childId, paramsChanged);
    }

    /// <summary>Opens a horizontal row container, forcing <see cref="Style.Direction"/> to <see cref="FlexDirection.Row"/>.</summary>
    public uint OpenRow(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.OpenRow(in style, componentId, stableKey, interaction, eventSlotId);

    /// <summary>Opens a vertical column container, forcing <see cref="Style.Direction"/> to <see cref="FlexDirection.Column"/>.</summary>
    public uint OpenCol(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.OpenCol(in style, componentId, stableKey, interaction, eventSlotId);

    /// <summary>Opens a generic box container preserving <paramref name="style"/>'s Flexbox direction.</summary>
    public uint OpenBox(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.OpenBox(in style, componentId, stableKey, interaction, eventSlotId);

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
        bool applyDefaultFocusRing = true) =>
        _state.OpenButton(in style, componentId, stableKey, interaction, eventSlotId, applyDefaultFocusRing);

    /// <summary>Closes the most recently opened row container.</summary>
    public void CloseRow() => _state.CloseContainer();

    /// <summary>Closes the most recently opened column container.</summary>
    public void CloseCol() => _state.CloseContainer();

    /// <summary>Closes the most recently opened box container.</summary>
    public void CloseBox() => _state.CloseContainer();

    /// <summary>Closes the most recently opened button container.</summary>
    public void CloseButton() => _state.CloseContainer();

    /// <summary>Emits a leaf box container node.</summary>
    public uint Box(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        _state.Box(in style, componentId, stableKey, interaction, eventSlotId);

    /// <summary>Emits a UTF-8 text leaf node from a pre-encoded UTF-8 byte span.</summary>
    public uint Text(
        in Style style,
        ReadOnlySpan<byte> utf8Text,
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
