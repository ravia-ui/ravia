using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Stack-only zero-GC scene tree builder writing flat <see cref="ElementNode"/> and UTF-8 records
/// directly into a <see cref="FrameArena"/> with O(1) sibling linking.
/// </summary>
public unsafe ref struct FrameBuilder
{
    /// <summary>Maximum supported container nesting depth.</summary>
    public const int MaxDepth = 64;

    private readonly FrameArena _arena;
    private readonly ElementNode* _nodes;
    private readonly byte* _utf8Base;
    private readonly uint _generation;
    private InteractionSnapshot _interaction;
    private IComponentHost? _componentHost;
    private ContainerFrameStack _stack;
    private int _depth;
    private int _skippedDepth;
    private uint _nodeCount;
    private uint _utf8ByteCount;
    private uint _rootNodeIndex;
    private bool _truncated;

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
        _arena = arena;
        _nodes = arena.GetActiveNodesPointer();
        _utf8Base = arena.GetActiveUtf8Pointer();
        _generation = generation;
        _interaction = interaction;
        _componentHost = componentHost;
        _stack = default;
        _depth = 0;
        _skippedDepth = 0;
        _nodeCount = 0;
        _utf8ByteCount = 0;
        _rootNodeIndex = ElementNode.NoneIndex;
        _truncated = false;
    }

    /// <summary>Number of nodes emitted so far in this frame.</summary>
    public readonly uint NodeCount => _nodeCount;

    /// <summary>Number of UTF-8 bytes emitted so far in this frame.</summary>
    public readonly uint Utf8ByteCount => _utf8ByteCount;

    /// <summary>Current container nesting depth.</summary>
    public readonly int Depth => _depth;

    /// <summary>Returns <c>true</c> if any node, depth, secondary root, or UTF-8 slab append exceeded capacity and was safely skipped.</summary>
    public readonly bool Truncated => _truncated;

    /// <summary>Active interaction snapshot queried by <see cref="IsHovered"/>, <see cref="IsPressed"/>, and <see cref="IsFocused"/>.</summary>
    public readonly InteractionSnapshot Interaction => _interaction;

    /// <summary>Raw unmanaged base pointer of the active UTF-8 slab (<c>null</c> if disposed or stale).</summary>
    internal readonly byte* Utf8BasePointer =>
        _arena is not null && _arena.IsBuilderActive(_generation) ? _utf8Base : null;

    /// <summary>Owning arena instance for <see cref="ArenaInterpolatedStringHandler"/> generation checks.</summary>
    internal readonly FrameArena? Arena => _arena;

    /// <summary>Captured frame generation counter.</summary>
    internal readonly uint Generation => _generation;

    /// <summary>Returns <c>true</c> when this builder is active and in a position that can accept a new text node.</summary>
    internal readonly bool CanAcceptText =>
        _arena is not null &&
        _arena.IsBuilderActive(_generation) &&
        _skippedDepth == 0 &&
        !(_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex);

    /// <summary>
    /// Attaches an <see cref="InteractionSnapshot"/> and optional <see cref="IComponentHost"/> to an
    /// already-constructed <see cref="FrameBuilder"/> (for scenes driven by <c>FrameLoopController</c>).
    /// </summary>
    public void AttachContext(scoped in InteractionSnapshot interaction, IComponentHost? componentHost = null)
    {
        EnsureActive();
        _interaction = interaction;
        _componentHost = componentHost;
    }

    /// <summary>Returns <c>true</c> if the specified element is hovered in the current frame snapshot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsHovered(uint componentId, uint stableKey) =>
        _interaction.IsHovered(componentId, stableKey);

    /// <summary>Returns <c>true</c> if the specified element is pressed in the current frame snapshot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsPressed(uint componentId, uint stableKey) =>
        _interaction.IsPressed(componentId, stableKey);

    /// <summary>Returns <c>true</c> if the specified element holds keyboard focus in the current frame snapshot.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly bool IsFocused(uint componentId, uint stableKey) =>
        _interaction.IsFocused(componentId, stableKey);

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
        where TChild : RaviaComponent
    {
        EnsureActive();
        IComponentHost host = RequireComponentHost();
        return host.TryGetChild(parentId, callSiteId, stableKey, out child, out childId);
    }

    /// <summary>Mounts a newly constructed child component on the attached <see cref="IComponentHost"/>.</summary>
    public readonly ComponentId MountChild(
        ComponentId parentId,
        uint callSiteId,
        uint stableKey,
        RaviaComponent instance)
    {
        EnsureActive();
        IComponentHost host = RequireComponentHost();
        return host.MountChild(parentId, callSiteId, stableKey, instance);
    }

    /// <summary>Renders a mounted child component through the attached <see cref="IComponentHost"/>.</summary>
    public void RenderChild(RaviaComponent child, ComponentId childId, bool paramsChanged)
    {
        EnsureActive();
        IComponentHost host = RequireComponentHost();
        host.RenderChild(ref this, child, childId, paramsChanged);
    }

    /// <summary>Opens a horizontal row container, forcing <see cref="Style.Direction"/> to <see cref="FlexDirection.Row"/>.</summary>
    /// <param name="style">Container style.</param>
    /// <param name="componentId">Optional component identifier.</param>
    /// <param name="stableKey">Optional stable reconciliation key.</param>
    /// <param name="interaction">Optional interaction capability bitflags.</param>
    /// <param name="eventSlotId">Optional 1-based component event slot (<c>0</c> = none).</param>
    /// <returns>The allocated node index, or <see cref="ElementNode.NoneIndex"/> on overflow.</returns>
    public uint OpenRow(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        Style rowStyle = style;
        rowStyle.Direction = FlexDirection.Row;
        return OpenContainer(in rowStyle, componentId, stableKey, interaction, eventSlotId);
    }

    /// <summary>Opens a vertical column container, forcing <see cref="Style.Direction"/> to <see cref="FlexDirection.Column"/>.</summary>
    /// <param name="style">Container style.</param>
    /// <param name="componentId">Optional component identifier.</param>
    /// <param name="stableKey">Optional stable reconciliation key.</param>
    /// <param name="interaction">Optional interaction capability bitflags.</param>
    /// <param name="eventSlotId">Optional 1-based component event slot (<c>0</c> = none).</param>
    /// <returns>The allocated node index, or <see cref="ElementNode.NoneIndex"/> on overflow.</returns>
    public uint OpenCol(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        Style colStyle = style;
        colStyle.Direction = FlexDirection.Column;
        return OpenContainer(in colStyle, componentId, stableKey, interaction, eventSlotId);
    }

    /// <summary>Opens a generic box container preserving <paramref name="style"/>'s Flexbox direction.</summary>
    public uint OpenBox(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        OpenContainer(in style, componentId, stableKey, interaction, eventSlotId);

    /// <summary>
    /// Opens an interactive button container (defaults to <see cref="InteractionFlags.Clickable"/>,
    /// <see cref="InteractionFlags.Hoverable"/>, and <see cref="InteractionFlags.Focusable"/>).
    /// </summary>
    public uint OpenButton(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.Clickable | InteractionFlags.Hoverable | InteractionFlags.Focusable,
        ushort eventSlotId = ElementNode.NoEventSlot) =>
        OpenContainer(in style, componentId, stableKey, interaction, eventSlotId);

    /// <summary>Closes the most recently opened row container.</summary>
    public void CloseRow() => CloseContainer();

    /// <summary>Closes the most recently opened column container.</summary>
    public void CloseCol() => CloseContainer();

    /// <summary>Closes the most recently opened box container.</summary>
    public void CloseBox() => CloseContainer();

    /// <summary>Closes the most recently opened button container.</summary>
    public void CloseButton() => CloseContainer();

    /// <summary>Emits a leaf box container node.</summary>
    /// <param name="style">Box style.</param>
    /// <param name="componentId">Optional component identifier.</param>
    /// <param name="stableKey">Optional stable reconciliation key.</param>
    /// <param name="interaction">Optional interaction capability bitflags.</param>
    /// <param name="eventSlotId">Optional 1-based component event slot (<c>0</c> = none).</param>
    /// <returns>The allocated node index, or <see cref="ElementNode.NoneIndex"/> on overflow.</returns>
    public uint Box(
        in Style style,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        EnsureActive();
        if (_skippedDepth > 0)
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        return EmitNode(ElementKind.Container, in style, 0, 0, componentId, stableKey, interaction, eventSlotId);
    }

    /// <summary>Emits a UTF-8 text leaf node from a pre-encoded UTF-8 byte span.</summary>
    /// <param name="style">Text style.</param>
    /// <param name="utf8Text">UTF-8 encoded bytes (e.g., <c>"Hello"u8</c>).</param>
    /// <param name="componentId">Optional component identifier.</param>
    /// <param name="stableKey">Optional stable reconciliation key.</param>
    /// <param name="interaction">Optional interaction capability bitflags.</param>
    /// <param name="eventSlotId">Optional 1-based component event slot (<c>0</c> = none).</param>
    /// <returns>The allocated node index, or <see cref="ElementNode.NoneIndex"/> on overflow.</returns>
    public uint Text(
        in Style style,
        ReadOnlySpan<byte> utf8Text,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint offset = _utf8ByteCount;
        uint length = 0;

        if (!utf8Text.IsEmpty)
        {
            uint remaining = (uint)FrameArena.Utf8CapacityBytes - _utf8ByteCount;
            if ((uint)utf8Text.Length > remaining)
            {
                _truncated = true;
                return ElementNode.NoneIndex;
            }

            utf8Text.CopyTo(new Span<byte>(_utf8Base + offset, utf8Text.Length));
            length = (uint)utf8Text.Length;
            _utf8ByteCount = offset + length;
        }

        uint nodeIndex = EmitNode(ElementKind.Text, in style, offset, length, componentId, stableKey, interaction, eventSlotId);
        if (nodeIndex == ElementNode.NoneIndex)
        {
            // Roll back UTF-8 bytes if node array was full.
            _utf8ByteCount = offset;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
        }

        return nodeIndex;
    }

    /// <summary>Emits a UTF-8 text leaf node formatted zero-GC via <see cref="ArenaInterpolatedStringHandler"/>.</summary>
    /// <param name="style">Text style.</param>
    /// <param name="handler">Interpolated UTF-8 handler populated directly in the arena slab.</param>
    /// <param name="componentId">Optional component identifier.</param>
    /// <param name="stableKey">Optional stable reconciliation key.</param>
    /// <param name="interaction">Optional interaction capability bitflags.</param>
    /// <param name="eventSlotId">Optional 1-based component event slot (<c>0</c> = none).</param>
    /// <returns>The allocated node index, or <see cref="ElementNode.NoneIndex"/> on overflow.</returns>
    public uint Text(
        in Style style,
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler handler,
        uint componentId = 0,
        uint stableKey = 0,
        InteractionFlags interaction = InteractionFlags.None,
        ushort eventSlotId = ElementNode.NoEventSlot)
    {
        EnsureActive();
        if (_skippedDepth > 0 || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
            return ElementNode.NoneIndex;
        }

        if (handler.Utf8BasePointer != _utf8Base || handler.StartOffset != _utf8ByteCount)
        {
            throw new InvalidOperationException("ArenaInterpolatedStringHandler does not match the active FrameBuilder cursor.");
        }

        if (handler.Overflowed)
        {
            _truncated = true;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
            return ElementNode.NoneIndex;
        }

        uint offset = handler.StartOffset;
        uint length = handler.Length;
        _utf8ByteCount = handler.EndOffset;
        uint nodeIndex = EmitNode(ElementKind.Text, in style, offset, length, componentId, stableKey, interaction, eventSlotId);
        if (nodeIndex == ElementNode.NoneIndex)
        {
            _utf8ByteCount = offset;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
        }

        return nodeIndex;
    }

    private uint OpenContainer(
        in Style style,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId)
    {
        EnsureActive();
        if (_skippedDepth > 0 || _depth >= MaxDepth)
        {
            _skippedDepth++;
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint nodeIndex = EmitNode(ElementKind.Container, in style, 0, 0, componentId, stableKey, interaction, eventSlotId);
        if (nodeIndex == ElementNode.NoneIndex)
        {
            _skippedDepth++;
            return ElementNode.NoneIndex;
        }

        _stack[_depth] = new ContainerStackEntry(nodeIndex, ElementNode.NoneIndex);
        _depth++;
        return nodeIndex;
    }

    private void CloseContainer()
    {
        EnsureActive();
        if (_skippedDepth > 0)
        {
            _skippedDepth--;
            return;
        }

        if (_depth <= 0)
        {
            throw new InvalidOperationException("Cannot close container when no container is open.");
        }

        _depth--;
    }

    private uint EmitNode(
        ElementKind kind,
        in Style style,
        uint textOffset,
        uint textLength,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId)
    {
        if (_nodeCount >= FrameArena.MaxNodes || (_depth == 0 && _rootNodeIndex != ElementNode.NoneIndex))
        {
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint index = _nodeCount++;
        ElementNode* node = _nodes + index;
        node->Kind = kind;
        node->InteractionFlags = interaction;
        node->EventSlotId = eventSlotId;
        node->FirstChildIndex = ElementNode.NoneIndex;
        node->NextSiblingIndex = ElementNode.NoneIndex;
        node->ChildCount = 0;
        node->TextUtf8Offset = textOffset;
        node->TextUtf8Length = textLength;
        node->ComponentId = componentId;
        node->StableKey = stableKey;
        node->Style = style;

        if (_depth == 0)
        {
            _rootNodeIndex = index;
        }
        else
        {
            ref ContainerStackEntry parentEntry = ref _stack[_depth - 1];
            ElementNode* parentNode = _nodes + parentEntry.NodeIndex;
            if (parentEntry.LastChildIndex == ElementNode.NoneIndex)
            {
                parentNode->FirstChildIndex = index;
            }
            else
            {
                (_nodes + parentEntry.LastChildIndex)->NextSiblingIndex = index;
            }

            parentEntry.LastChildIndex = index;
            parentNode->ChildCount++;
        }

        _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex);
        return index;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly void EnsureActive()
    {
        if (_arena is null)
        {
            throw new InvalidOperationException("FrameBuilder was not initialized by FrameArena.BeginFrame.");
        }

        _arena.ValidateBuilder(_generation);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private readonly IComponentHost RequireComponentHost() =>
        _componentHost ?? throw new InvalidOperationException(
            "No IComponentHost is attached to FrameBuilder. Call AttachContext or pass a host to FrameArena.BeginFrame.");

    private struct ContainerStackEntry
    {
        public uint NodeIndex;
        public uint LastChildIndex;

        public ContainerStackEntry(uint nodeIndex, uint lastChildIndex)
        {
            NodeIndex = nodeIndex;
            LastChildIndex = lastChildIndex;
        }
    }

    [InlineArray(MaxDepth)]
    private struct ContainerFrameStack
    {
        private ContainerStackEntry _element0;
    }
}
