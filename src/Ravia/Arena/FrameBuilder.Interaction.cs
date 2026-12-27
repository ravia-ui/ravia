using System.Runtime.CompilerServices;

namespace Ravia;

/// <summary>
/// Per-target live interaction state returned by <see cref="FrameBuilder.GetInteraction(uint)"/>
/// for the currently owned component and resolved local key (<c>0 B</c> GC, zero boxing).
/// </summary>
public readonly struct InteractionState : IEquatable<InteractionState>
{
    /// <summary>True when the target element is hovered in the current frame snapshot.</summary>
    public readonly bool IsHovered;

    /// <summary>True when the target element is pressed in the current frame snapshot.</summary>
    public readonly bool IsPressed;

    /// <summary>True when the target element holds focus in the current frame snapshot.</summary>
    public readonly bool IsFocused;

    /// <summary>
    /// True when the target element is focused and the active <see cref="FocusRingMode"/>
    /// allows painting a default focus indicator.
    /// </summary>
    public readonly bool ShowFocusRing;

    /// <summary>Creates an <see cref="InteractionState"/> value.</summary>
    /// <param name="isHovered">Whether the target is hovered.</param>
    /// <param name="isPressed">Whether the target is pressed.</param>
    /// <param name="isFocused">Whether the target is focused.</param>
    /// <param name="showFocusRing">Whether a default focus ring should be displayed.</param>
    public InteractionState(bool isHovered, bool isPressed, bool isFocused, bool showFocusRing)
    {
        IsHovered = isHovered;
        IsPressed = isPressed;
        IsFocused = isFocused;
        ShowFocusRing = showFocusRing;
    }

    /// <inheritdoc />
    public bool Equals(InteractionState other) =>
        IsHovered == other.IsHovered &&
        IsPressed == other.IsPressed &&
        IsFocused == other.IsFocused &&
        ShowFocusRing == other.ShowFocusRing;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is InteractionState other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(IsHovered, IsPressed, IsFocused, ShowFocusRing);

    /// <summary>Value equality.</summary>
    public static bool operator ==(InteractionState left, InteractionState right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(InteractionState left, InteractionState right) => !left.Equals(right);
}

/// <summary>
/// Canonical <see cref="InteractionFlags"/> presets for handwritten controls and
/// <see cref="InteractionMode"/> routing.
/// </summary>
/// <remarks>
/// Event-slot assignment (<see cref="ElementNode.NoEventSlot"/> vs <see cref="ElementNode.SimpleEventSlot"/>)
/// is kept separate from capability flags so callers can bind either <c>OnEvent(in UiEvent)</c> or explicit slots.
/// </remarks>
public static class InteractionPresets
{
    /// <summary>Non-interactive element (<see cref="InteractionFlags.None"/>).</summary>
    public const InteractionFlags None = InteractionFlags.None;

    /// <summary>Standard clickable, hoverable, keyboard-focusable control preset.</summary>
    public const InteractionFlags Click =
        InteractionFlags.Clickable |
        InteractionFlags.Hoverable |
        InteractionFlags.Focusable;

    /// <summary>
    /// Default button interaction preset (alias for <see cref="Click"/>; intentionally omits
    /// <see cref="InteractionFlags.Ripple"/> to match <see cref="FrameBuilder.OpenButton"/> defaults).
    /// </summary>
    public const InteractionFlags Button = Click;

    /// <summary>Pointer-capturing, draggable, hoverable, focusable keyboard-interactive preset.</summary>
    public const InteractionFlags Drag =
        InteractionFlags.PointerCapture |
        InteractionFlags.PointerMove |
        InteractionFlags.Focusable |
        InteractionFlags.KeyInput |
        InteractionFlags.Hoverable;

    /// <summary>Maps an <see cref="InteractionMode"/> value to its canonical <see cref="InteractionFlags"/> preset.</summary>
    /// <param name="mode">Interaction mode to map.</param>
    /// <returns>The matching <see cref="InteractionFlags"/> preset.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="mode"/> is not a defined <see cref="InteractionMode"/> value.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static InteractionFlags FromMode(InteractionMode mode) => mode switch
    {
        InteractionMode.None => None,
        InteractionMode.Click => Click,
        InteractionMode.Drag => Drag,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported InteractionMode value."),
    };
}

/// <summary>
/// Value-type diagnostic describing the first duplicate interactive or measured-canvas target key
/// emitted under the same owner in a <see cref="FrameArena"/> (<c>0 B</c> GC, zero boxing).
/// </summary>
public readonly struct DuplicateTargetDiagnostic : IEquatable<DuplicateTargetDiagnostic>
{
    /// <summary>Owning component identifier shared by both target nodes.</summary>
    public readonly ComponentId OwnerId;

    /// <summary>Colliding non-zero resolved stable key.</summary>
    public readonly uint StableKey;

    /// <summary>Arena node index of the first emitted target.</summary>
    public readonly uint FirstNodeIndex;

    /// <summary>Arena node index of the colliding duplicate target.</summary>
    public readonly uint DuplicateNodeIndex;

    /// <summary>Element kind of the first emitted target.</summary>
    public readonly ElementKind FirstKind;

    /// <summary>Element kind of the colliding duplicate target.</summary>
    public readonly ElementKind DuplicateKind;

    /// <summary>Creates a <see cref="DuplicateTargetDiagnostic"/> record.</summary>
    /// <param name="ownerId">Owning component identifier.</param>
    /// <param name="stableKey">Colliding resolved stable key.</param>
    /// <param name="firstNodeIndex">First target node index.</param>
    /// <param name="duplicateNodeIndex">Duplicate target node index.</param>
    /// <param name="firstKind">Element kind of the first target.</param>
    /// <param name="duplicateKind">Element kind of the duplicate target.</param>
    public DuplicateTargetDiagnostic(
        ComponentId ownerId,
        uint stableKey,
        uint firstNodeIndex,
        uint duplicateNodeIndex,
        ElementKind firstKind,
        ElementKind duplicateKind)
    {
        OwnerId = ownerId;
        StableKey = stableKey;
        FirstNodeIndex = firstNodeIndex;
        DuplicateNodeIndex = duplicateNodeIndex;
        FirstKind = firstKind;
        DuplicateKind = duplicateKind;
    }

    /// <inheritdoc />
    public bool Equals(DuplicateTargetDiagnostic other) =>
        OwnerId.Value == other.OwnerId.Value &&
        StableKey == other.StableKey &&
        FirstNodeIndex == other.FirstNodeIndex &&
        DuplicateNodeIndex == other.DuplicateNodeIndex &&
        FirstKind == other.FirstKind &&
        DuplicateKind == other.DuplicateKind;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is DuplicateTargetDiagnostic other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() =>
        HashCode.Combine(OwnerId.Value, StableKey, FirstNodeIndex, DuplicateNodeIndex, FirstKind, DuplicateKind);

    /// <summary>Value equality.</summary>
    public static bool operator ==(DuplicateTargetDiagnostic left, DuplicateTargetDiagnostic right) => left.Equals(right);

    /// <summary>Value inequality.</summary>
    public static bool operator !=(DuplicateTargetDiagnostic left, DuplicateTargetDiagnostic right) => !left.Equals(right);
}

/// <summary>
/// Zero-GC arena scanner detecting duplicate interactive or measured-canvas (<see cref="ElementKind.Canvas"/>)
/// target keys within the same owner.
/// </summary>
public static class DuplicateTargetDiagnostics
{
    private const int FastTableCapacity = 256;
    private const int FastTableMask = FastTableCapacity - 1;
    private const int MaxFastTrackedTargets = 192;
    private const int VisibilityBitsetBytes = (FrameArena.MaxNodes + 7) >> 3;

    /// <summary>
    /// Scans <paramref name="nodes"/> in emission order for the first duplicate
    /// (<see cref="ElementNode.ComponentId"/>, <see cref="ElementNode.StableKey"/>) pair among visible
    /// interactive or <see cref="ElementKind.Canvas"/> targets (<c>0 B</c> GC).
    /// </summary>
    /// <remarks>
    /// Skips unowned (<c>ComponentId == 0</c>), unkeyed (<c>StableKey == 0</c>),
    /// <see cref="DiagnosticsOverlayIds.SentinelComponentId"/>, <see cref="StyleFlags.DisplayNone"/>
    /// subtrees (when <paramref name="nodes"/> forms a contiguous 0-based arena tree), and passive
    /// non-canvas elements. When scanning a partial slice starting at a non-zero arena index, prefer
    /// <see cref="TryFind(ReadOnlySpan{ElementNode}, uint, out DuplicateTargetDiagnostic)"/> so
    /// arena-absolute child/sibling links resolve relative to <c>baseNodeIndex</c>; otherwise
    /// mismatched topology safely falls back to flat per-node visibility scanning without skipping nodes.
    /// Uses a stack-allocated open-addressed hash table for <c>O(k)</c> scanning up to <c>192</c>
    /// tracked targets and falls back seamlessly to an exact <c>O(k²)</c> scan for denser arenas
    /// without allocating managed memory.
    /// </remarks>
    /// <param name="nodes">Emitted arena node slice to inspect.</param>
    /// <param name="duplicate">Populated with the first detected collision when returning <c>true</c>.</param>
    /// <returns><c>true</c> if a duplicate target was detected; otherwise <c>false</c>.</returns>
    public static bool TryFind(ReadOnlySpan<ElementNode> nodes, out DuplicateTargetDiagnostic duplicate) =>
        TryFind(nodes, baseNodeIndex: 0u, out duplicate);

    /// <summary>
    /// Scans a contiguous arena slice <paramref name="nodes"/> beginning at arena index
    /// <paramref name="baseNodeIndex"/> in emission order for the first duplicate
    /// (<see cref="ElementNode.ComponentId"/>, <see cref="ElementNode.StableKey"/>) pair among visible
    /// interactive or <see cref="ElementKind.Canvas"/> targets (<c>0 B</c> GC).
    /// </summary>
    /// <remarks>
    /// Resolves <see cref="ElementNode.FirstChildIndex"/> and <see cref="ElementNode.NextSiblingIndex"/>
    /// against <paramref name="baseNodeIndex"/> to exclude <see cref="StyleFlags.DisplayNone"/> subtrees
    /// when <paramref name="nodes"/> forms a contiguous pre-order tree or sibling run, and safely falls
    /// back to flat per-node visibility scanning for independent or disconnected node collections.
    /// Reported <see cref="DuplicateTargetDiagnostic.FirstNodeIndex"/> and
    /// <see cref="DuplicateTargetDiagnostic.DuplicateNodeIndex"/> include <paramref name="baseNodeIndex"/>.
    /// </remarks>
    /// <param name="nodes">Emitted arena node slice to inspect.</param>
    /// <param name="baseNodeIndex">Arena index of <c>nodes[0]</c> (<c>0</c> for full <see cref="FrameArena.ActiveNodes"/>).</param>
    /// <param name="duplicate">Populated with the first detected collision when returning <c>true</c>.</param>
    /// <returns><c>true</c> if a duplicate target was detected; otherwise <c>false</c>.</returns>
    public static bool TryFind(
        ReadOnlySpan<ElementNode> nodes,
        uint baseNodeIndex,
        out DuplicateTargetDiagnostic duplicate)
    {
        if (nodes.IsEmpty)
        {
            duplicate = default;
            return false;
        }

        Span<byte> visibleBitsStorage = stackalloc byte[VisibilityBitsetBytes];
        ReadOnlySpan<byte> visibleBits = BuildVisibilityBitset(
            nodes,
            baseNodeIndex,
            visibleBitsStorage,
            out bool useVisibilityBitset);

        Span<ulong> tableKeys = stackalloc ulong[FastTableCapacity];
        Span<uint> tableNodeIndices = stackalloc uint[FastTableCapacity];
        tableKeys.Clear();

        int trackedCount = 0;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (useVisibilityBitset && !IsVisibleBit(visibleBits, i))
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[i];
            if (!IsTrackedTarget(in node))
            {
                continue;
            }

            if (trackedCount >= MaxFastTrackedTargets)
            {
                return TryFindLinearFrom(nodes, baseNodeIndex, i, visibleBits, useVisibilityBitset, out duplicate);
            }

            ulong packedKey = PackKey(node.ComponentId, node.StableKey);
            int slot = HashSlot(packedKey);
            while (true)
            {
                ulong existing = tableKeys[slot];
                if (existing == 0UL)
                {
                    tableKeys[slot] = packedKey;
                    tableNodeIndices[slot] = (uint)i;
                    trackedCount++;
                    break;
                }

                if (existing == packedKey)
                {
                    uint firstIndex = tableNodeIndices[slot];
                    duplicate = new DuplicateTargetDiagnostic(
                        new ComponentId(node.ComponentId),
                        node.StableKey,
                        baseNodeIndex + firstIndex,
                        baseNodeIndex + (uint)i,
                        nodes[(int)firstIndex].Kind,
                        node.Kind);
                    return true;
                }

                slot = (slot + 1) & FastTableMask;
            }
        }

        duplicate = default;
        return false;
    }

    private static ReadOnlySpan<byte> BuildVisibilityBitset(
        ReadOnlySpan<ElementNode> nodes,
        uint baseNodeIndex,
        Span<byte> storage,
        out bool useBitset)
    {
        if (nodes.Length > FrameArena.MaxNodes || nodes.Length <= 1)
        {
            useBitset = false;
            return ReadOnlySpan<byte>.Empty;
        }

        int byteCount = (nodes.Length + 7) >> 3;
        Span<byte> bits = storage.Slice(0, byteCount);
        bits.Clear();

        Span<uint> stackNodes = stackalloc uint[FrameBuilder.MaxDepth + 1];
        Span<byte> stackHidden = stackalloc byte[FrameBuilder.MaxDepth + 1];
        int sp = 0;
        uint cur = 0u;
        bool ancestorHidden = false;
        uint expectedNext = 0u;

        while (true)
        {
            if (cur != expectedNext)
            {
                useBitset = false;
                return ReadOnlySpan<byte>.Empty;
            }

            expectedNext++;
            ref readonly ElementNode node = ref nodes[(int)cur];
            bool nodeHidden = ancestorHidden || (node.Style.Flags & StyleFlags.DisplayNone) != 0;
            if (!nodeHidden)
            {
                bits[(int)(cur >> 3)] |= (byte)(1 << (int)(cur & 7u));
            }

            bool hasChild = TryDecodeForwardLink(
                node.FirstChildIndex,
                baseNodeIndex,
                cur,
                nodes.Length,
                out uint firstChild,
                out bool invalidChild);
            bool hasSibling = TryDecodeForwardLink(
                node.NextSiblingIndex,
                baseNodeIndex,
                cur,
                nodes.Length,
                out uint nextSibling,
                out bool invalidSibling);
            if (invalidChild || invalidSibling)
            {
                useBitset = false;
                return ReadOnlySpan<byte>.Empty;
            }

            if (hasChild)
            {
                if (hasSibling)
                {
                    if (sp >= stackNodes.Length)
                    {
                        useBitset = false;
                        return ReadOnlySpan<byte>.Empty;
                    }

                    stackNodes[sp] = nextSibling;
                    stackHidden[sp] = ancestorHidden ? (byte)1 : (byte)0;
                    sp++;
                }

                cur = firstChild;
                ancestorHidden = nodeHidden;
                continue;
            }

            if (hasSibling)
            {
                cur = nextSibling;
                continue;
            }

            if (sp == 0)
            {
                break;
            }

            sp--;
            cur = stackNodes[sp];
            ancestorHidden = stackHidden[sp] != 0;
        }

        if (expectedNext != (uint)nodes.Length)
        {
            useBitset = false;
            return ReadOnlySpan<byte>.Empty;
        }

        useBitset = true;
        return bits;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool TryDecodeForwardLink(
        uint rawTargetIndex,
        uint baseNodeIndex,
        uint currentSliceIndex,
        int sliceLength,
        out uint targetSliceIndex,
        out bool isInvalidLink)
    {
        if (rawTargetIndex == ElementNode.NoneIndex)
        {
            targetSliceIndex = 0u;
            isInvalidLink = false;
            return false;
        }

        if (rawTargetIndex < baseNodeIndex)
        {
            targetSliceIndex = 0u;
            isInvalidLink = true;
            return false;
        }

        uint rel = rawTargetIndex - baseNodeIndex;
        if (rel <= currentSliceIndex)
        {
            targetSliceIndex = 0u;
            isInvalidLink = true;
            return false;
        }

        if (rel >= (uint)sliceLength)
        {
            targetSliceIndex = 0u;
            isInvalidLink = false;
            return false;
        }

        targetSliceIndex = rel;
        isInvalidLink = false;
        return true;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsVisibleBit(ReadOnlySpan<byte> visibleBits, int index) =>
        (visibleBits[index >> 3] & (1 << (index & 7))) != 0;

    private static bool TryFindLinearFrom(
        ReadOnlySpan<ElementNode> nodes,
        uint baseNodeIndex,
        int startIndex,
        ReadOnlySpan<byte> visibleBits,
        bool useVisibilityBitset,
        out DuplicateTargetDiagnostic duplicate)
    {
        for (int i = startIndex; i < nodes.Length; i++)
        {
            if (useVisibilityBitset && !IsVisibleBit(visibleBits, i))
            {
                continue;
            }

            ref readonly ElementNode candidate = ref nodes[i];
            if (!IsTrackedTarget(in candidate))
            {
                continue;
            }

            uint componentId = candidate.ComponentId;
            uint stableKey = candidate.StableKey;
            for (int j = 0; j < i; j++)
            {
                if (useVisibilityBitset && !IsVisibleBit(visibleBits, j))
                {
                    continue;
                }

                ref readonly ElementNode prior = ref nodes[j];
                if (prior.ComponentId == componentId &&
                    prior.StableKey == stableKey &&
                    IsTrackedTarget(in prior))
                {
                    duplicate = new DuplicateTargetDiagnostic(
                        new ComponentId(componentId),
                        stableKey,
                        baseNodeIndex + (uint)j,
                        baseNodeIndex + (uint)i,
                        prior.Kind,
                        candidate.Kind);
                    return true;
                }
            }
        }

        duplicate = default;
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool IsTrackedTarget(in ElementNode node) =>
        node.ComponentId != 0u &&
        node.ComponentId != DiagnosticsOverlayIds.SentinelComponentId &&
        node.StableKey != 0u &&
        (node.Style.Flags & StyleFlags.DisplayNone) == 0 &&
        (node.InteractionFlags != InteractionFlags.None ||
         node.EventSlotId != ElementNode.NoEventSlot ||
         node.Kind == ElementKind.Canvas);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static ulong PackKey(uint componentId, uint stableKey) =>
        ((ulong)componentId << 32) | stableKey;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int HashSlot(ulong packedKey)
    {
        ulong h = packedKey;
        h ^= h >> 33;
        h *= 0xFF51_AFD7_ED55_8CCDUL;
        h ^= h >> 33;
        return (int)h & FastTableMask;
    }
}

internal unsafe partial struct FrameBuilderState
{
    internal readonly bool HasSkippedDepth => _skippedDepth > 0;

    internal readonly bool HasRootNode => _rootNodeIndex != ElementNode.NoneIndex;

    internal readonly ReadOnlySpan<ElementNode> ActiveNodesSlice =>
        _nodes != null ? new ReadOnlySpan<ElementNode>(_nodes, (int)_nodeCount) : ReadOnlySpan<ElementNode>.Empty;
}

public unsafe ref partial struct FrameBuilder
{
    /// <summary>
    /// Queries live hover, press, focus, and focus-ring visibility state for the active
    /// <see cref="OwnerId"/> and resolved local <paramref name="key"/> (<c>0 B</c> GC).
    /// </summary>
    /// <remarks>
    /// Validates builder activity, ownership, and non-zero <paramref name="key"/> before checking
    /// interaction suppression. Inside a <see cref="PushSuppressInteraction"/> scope, returns
    /// <c>default</c> (all flags <c>false</c>).
    /// </remarks>
    /// <param name="key">Non-zero component-local target key (defaults to <c>1</c>).</param>
    /// <returns>The live <see cref="InteractionState"/> for the resolved target.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the builder is uninitialized, stale, inside a <see cref="CanvasScope"/>, or unowned.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="key"/> is <c>0</c>.</exception>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public readonly InteractionState GetInteraction(uint key = 1u)
    {
        _state.EnsureActive();
        uint effectiveKey = _state.RequireOwnerAndResolveKey(key, out ComponentId owner);
        if (_state.IsInteractionSuppressed)
        {
            return default;
        }

        return new InteractionState(
            isHovered: _state.IsHovered(owner.Value, effectiveKey),
            isPressed: _state.IsPressed(owner.Value, effectiveKey),
            isFocused: _state.IsFocused(owner.Value, effectiveKey),
            showFocusRing: _state.ShouldShowFocusRing(owner.Value, effectiveKey));
    }

    /// <summary>
    /// Scans all nodes emitted so far in this frame for the first duplicate interactive or
    /// measured-canvas (<see cref="ElementKind.Canvas"/>) target key within the same owner (<c>0 B</c> GC).
    /// </summary>
    /// <param name="duplicate">Populated with the first detected collision when returning <c>true</c>.</param>
    /// <returns><c>true</c> if a duplicate target was detected; otherwise <c>false</c>.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the builder is uninitialized, stale, or inside an active <see cref="CanvasScope"/>.</exception>
    public readonly bool TryFindDuplicateTarget(out DuplicateTargetDiagnostic duplicate)
    {
        _state.EnsureActive();
        return DuplicateTargetDiagnostics.TryFind(_state.ActiveNodesSlice, out duplicate);
    }

    /// <summary>
    /// Explicitly opts the emitted node at <paramref name="nodeIndex"/> into preserving existing keyboard
    /// focus when clicked without <see cref="InteractionFlags.Focusable"/> (for example, toolbar or
    /// appearance-switch chips). Ordinary non-focusable clickable controls continue to blur the active
    /// focus target unless opted in via this method (<c>0 B</c> steady-state GC).
    /// </summary>
    /// <param name="nodeIndex">Node index returned by an open/emit call during the active frame.</param>
    /// <exception cref="InvalidOperationException">Thrown when the builder is uninitialized, stale, or inside an active <see cref="CanvasScope"/>.</exception>
    public void MarkPreserveFocus(uint nodeIndex)
    {
        _state.EnsureActive();
        if (nodeIndex == ElementNode.NoneIndex || nodeIndex >= _state.NodeCount)
        {
            return;
        }

        _state.Arena?.MarkPreserveFocus(nodeIndex);
    }

    /// <summary>
    /// Emits a self-contained accessible button with a UTF-8 <paramref name="label"/> owned by the
    /// active <see cref="OwnerId"/> and resolved local <paramref name="key"/>, routing activation to
    /// <see cref="RaviaComponent.OnEvent(in UiEvent)"/> via <see cref="ElementNode.SimpleEventSlot"/> (<c>0 B</c> GC).
    /// </summary>
    /// <remarks>
    /// Aborts cleanly before opening the button container (marking <see cref="Truncated"/> and returning
    /// <see cref="ElementNode.NoneIndex"/>) when arena node, nesting depth, or UTF-8 slab capacity
    /// cannot fit both the button container and its passive text label.
    /// </remarks>
    /// <param name="label">UTF-8 button label bytes.</param>
    /// <param name="key">Non-zero component-local target key (defaults to <c>1</c>).</param>
    /// <returns>Emitted button node index, or <see cref="ElementNode.NoneIndex"/> on truncation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the builder is uninitialized, stale, inside a <see cref="CanvasScope"/>, or unowned.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="key"/> is <c>0</c>.</exception>
    public uint Button(scoped ReadOnlySpan<byte> label, uint key = 1u)
    {
        if (_state.ActiveStyleProviderRaw is not null)
        {
            return EmitStyledButtonSpan(label, key, StyleOverride.None, StyleVariantId.None, StyleClassId.None, unstyled: false);
        }

        _state.EnsureActive();
        uint effectiveKey = _state.RequireOwnerAndResolveKey(key, out ComponentId owner);

        bool utf8Overflow = !label.IsEmpty &&
                            (uint)label.Length > (uint)FrameArena.Utf8CapacityBytes - _state.Utf8ByteCount;
        if (utf8Overflow || !CanEmitButtonPair(in _state))
        {
            _state.MarkTruncated();
            return ElementNode.NoneIndex;
        }

        ResolveButtonStyles(in _state, owner, effectiveKey, out Style buttonStyle, out Style labelStyle, out bool applyFocusRing);
        uint buttonIndex = _state.OpenButton(
            in buttonStyle,
            owner.Value,
            effectiveKey,
            InteractionPresets.Button,
            ElementNode.SimpleEventSlot,
            applyDefaultFocusRing: applyFocusRing);
        try
        {
            _ = _state.Text(in labelStyle, label, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot);
        }
        finally
        {
            _state.CloseContainer();
        }

        return buttonIndex;
    }

    /// <summary>
    /// Emits a style-resolved accessible button with a UTF-8 <paramref name="label"/> and explicit
    /// <paramref name="localOverride"/> targeting <see cref="PrimitiveStyleTargets.Button"/> (<c>0 B</c> GC).
    /// </summary>
    public uint Button(
        scoped ReadOnlySpan<byte> label,
        uint key,
        in StyleOverride localOverride,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false) =>
        EmitStyledButtonSpan(label, key, in localOverride, variant, publicClass, unstyled);

    /// <summary>
    /// Emits a style-resolved accessible button with a UTF-8 <paramref name="label"/> and named
    /// <paramref name="variant"/> targeting <see cref="PrimitiveStyleTargets.Button"/> (<c>0 B</c> GC).
    /// </summary>
    public uint Button(
        scoped ReadOnlySpan<byte> label,
        uint key,
        StyleVariantId variant,
        StyleClassId publicClass = default,
        bool unstyled = false) =>
        EmitStyledButtonSpan(label, key, StyleOverride.None, variant, publicClass, unstyled);

    /// <summary>
    /// Emits a self-contained accessible button with a zero-GC interpolated UTF-8 <paramref name="label"/>
    /// owned by the active <see cref="OwnerId"/> and resolved local <paramref name="key"/>, routing activation to
    /// <see cref="RaviaComponent.OnEvent(in UiEvent)"/> via <see cref="ElementNode.SimpleEventSlot"/> (<c>0 B</c> GC).
    /// </summary>
    /// <remarks>
    /// Validates the interpolated handler cursor before opening the button container so invalid or
    /// mismatched handlers throw without leaking an orphan button node. Aborts cleanly before opening
    /// the button when <paramref name="label"/> overflowed the UTF-8 slab or fewer than two node slots remain.
    /// </remarks>
    /// <param name="label">Zero-GC arena interpolated string handler writing UTF-8 bytes directly into the active slab.</param>
    /// <param name="key">Non-zero component-local target key (defaults to <c>1</c>).</param>
    /// <returns>Emitted button node index, or <see cref="ElementNode.NoneIndex"/> on truncation.</returns>
    /// <exception cref="InvalidOperationException">Thrown when the builder is uninitialized, stale, inside a <see cref="CanvasScope"/>, unowned, or when <paramref name="label"/> does not match the active UTF-8 cursor.</exception>
    /// <exception cref="ArgumentOutOfRangeException">Thrown when <paramref name="key"/> is <c>0</c>.</exception>
    public uint Button(
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler label,
        uint key = 1u)
    {
        if (_state.ActiveStyleProviderRaw is not null)
        {
            return EmitStyledButtonHandler(label, key, StyleOverride.None, StyleVariantId.None, StyleClassId.None, unstyled: false);
        }

        _state.EnsureActive();
        uint effectiveKey = _state.RequireOwnerAndResolveKey(key, out ComponentId owner);

        if (_state.CanAcceptText && !label.MatchesCursor(in _state))
        {
            throw new InvalidOperationException("ArenaInterpolatedStringHandler does not match the active FrameBuilder cursor.");
        }

        if (label.Overflowed || !CanEmitButtonPair(in _state))
        {
            _state.MarkTruncated();
            return ElementNode.NoneIndex;
        }

        ResolveButtonStyles(in _state, owner, effectiveKey, out Style buttonStyle, out Style labelStyle, out bool applyFocusRing);
        uint buttonIndex = _state.OpenButton(
            in buttonStyle,
            owner.Value,
            effectiveKey,
            InteractionPresets.Button,
            ElementNode.SimpleEventSlot,
            applyDefaultFocusRing: applyFocusRing);
        try
        {
            _ = _state.Text(in labelStyle, label, 0u, 0u, InteractionFlags.None, ElementNode.NoEventSlot);
        }
        finally
        {
            _state.CloseContainer();
        }

        return buttonIndex;
    }

    /// <summary>
    /// Emits a style-resolved accessible button with an interpolated UTF-8 <paramref name="label"/> and
    /// explicit <paramref name="localOverride"/> targeting <see cref="PrimitiveStyleTargets.Button"/> (<c>0 B</c> GC).
    /// </summary>
    public uint Button(
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler label,
        uint key,
        in StyleOverride localOverride,
        StyleVariantId variant = default,
        StyleClassId publicClass = default,
        bool unstyled = false) =>
        EmitStyledButtonHandler(label, key, in localOverride, variant, publicClass, unstyled);

    /// <summary>
    /// Emits a style-resolved accessible button with an interpolated UTF-8 <paramref name="label"/> and
    /// named <paramref name="variant"/> targeting <see cref="PrimitiveStyleTargets.Button"/> (<c>0 B</c> GC).
    /// </summary>
    public uint Button(
        [InterpolatedStringHandlerArgument("")] scoped ArenaInterpolatedStringHandler label,
        uint key,
        StyleVariantId variant,
        StyleClassId publicClass = default,
        bool unstyled = false) =>
        EmitStyledButtonHandler(label, key, StyleOverride.None, variant, publicClass, unstyled);

    /// <summary>
    /// Builds the structural layout and touch-target defaults for simple <see cref="Button(ReadOnlySpan{byte}, uint)"/>
    /// controls, kept separate from visual appearance tokens for M16 style-layer composition.
    /// </summary>
    internal static Style BuildButtonStructuralDefaults(bool isTouch) =>
        ButtonDefaultStyle with
        {
            MinHeight = Dimension.Px(isTouch ? 44f : 36f),
            MinWidth = isTouch ? Dimension.Px(44f) : Dimension.Auto,
            FlexShrink = 0f,
            Padding = new Edges(8f, 14f, 8f, 14f),
        };

    /// <summary>
    /// Applies the locked neutral theme visual defaults and interactive hover/press tints onto a button
    /// style and produces its passive label typography style, without altering structural layout minima.
    /// </summary>
    internal static void ApplyButtonVisualDefaults(
        ref Style style,
        out Style labelStyle,
        in InteractionState state)
    {
        ThemeColorId background = state.IsPressed
            ? ThemeColorId.SurfaceElevated
            : state.IsHovered
                ? ThemeColorId.SurfaceHover
                : ThemeColorId.Surface;

        style.BorderWidth = 1f;
        style.BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle);
        style.BorderRadius = Corners.All(8f);
        style.Background = ColorToken.FromTheme(background);

        labelStyle = Style.Default with
        {
            FontSize = 13f,
            FontWeight = 600,
            TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
        };
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CanEmitButtonPair(scoped in FrameBuilderState state) =>
        !state.HasSkippedDepth &&
        state.Depth < MaxDepth &&
        !(state.Depth == 0 && (state.NodeCount > 0u || state.HasRootNode)) &&
        state.NodeCount + 2u <= FrameArena.MaxNodes;

    private static bool ResolveIsTouch(scoped in FrameBuilderState state)
    {
        if (state.ComponentHost is not null &&
            state.TryReadCascadingValue<ViewportInfo>(null, out ViewportInfo viewport))
        {
            return viewport.InputModality == InputModality.Touch;
        }

        return state.Arena?.InputModality == InputModality.Touch;
    }

    private static void ResolveButtonStyles(
        scoped in FrameBuilderState state,
        ComponentId owner,
        uint effectiveKey,
        out Style buttonStyle,
        out Style labelStyle,
        out bool applyFocusRing)
    {
        bool suppressed = state.IsInteractionSuppressed;
        InteractionState interaction = suppressed
            ? default
            : new InteractionState(
                isHovered: state.IsHovered(owner.Value, effectiveKey),
                isPressed: state.IsPressed(owner.Value, effectiveKey),
                isFocused: state.IsFocused(owner.Value, effectiveKey),
                showFocusRing: state.ShouldShowFocusRing(owner.Value, effectiveKey));

        applyFocusRing = !suppressed;
        buttonStyle = BuildButtonStructuralDefaults(ResolveIsTouch(in state));
        ApplyButtonVisualDefaults(ref buttonStyle, out labelStyle, in interaction);
    }
}
