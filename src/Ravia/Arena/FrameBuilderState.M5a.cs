namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    internal readonly uint NodeExtCount => _nodeExtCount;
    internal readonly uint RichTextSpanCount => _richTextSpanCount;
    internal readonly bool HasFreeNodeExtSlot => _nodeExtCount < FrameArena.MaxNodeExts;

    internal bool AddSelectionHighlight(uint targetNodeIndex, int startByte, int endByte, ColorToken color)
    {
        EnsureActive();
        if (startByte < 0 || endByte <= startByte || targetNodeIndex >= _nodeCount)
        {
            return false;
        }

        return _arena.TryAddComponentSelectionHighlight(targetNodeIndex, _nodeCount, (uint)startByte, (uint)endByte, color);
    }

    /// <summary>
    /// Attaches a non-empty <see cref="NodeExt"/> record to <paramref name="nodeIndex"/> in the active
    /// half-arena (falling back cleanly with <c>_truncated = true</c> if <see cref="FrameArena.MaxNodeExts"/>
    /// is exhausted).
    /// </summary>
    internal bool TryAttachNodeExt(uint nodeIndex, in NodeExt ext)
    {
        EnsureActive();
        if (nodeIndex >= _nodeCount)
        {
            return false;
        }

        ushort existingIdx = _nodeExtIndices[nodeIndex];
        if (existingIdx != 0 && existingIdx <= _nodeExtCount)
        {
            _nodeExts[existingIdx - 1] = ext;
            return true;
        }

        if (_nodeExtCount >= FrameArena.MaxNodeExts)
        {
            _truncated = true;
            return false;
        }

        _nodeExts[_nodeExtCount] = ext;
        _nodeExtCount++;
        _nodeExtIndices[nodeIndex] = (ushort)_nodeExtCount;
        _arena.SyncNodeExtCounts(_nodeExtCount, _richTextSpanCount);
        return true;
    }

    /// <summary>Emits an extended UTF-8 <c>&lt;Text&gt;</c> leaf node with optional <see cref="NodeExt"/> metadata (0 B GC).</summary>
    internal uint TextWithExt(
        in Style style,
        in NodeExt ext,
        scoped ReadOnlySpan<byte> utf8Text,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId)
    {
        uint nodeIndex = Text(in style, utf8Text, componentId, stableKey, interaction, eventSlotId);
        if (nodeIndex != ElementNode.NoneIndex)
        {
            NodeExt resolved = ext;
            ApplyDiagnosticsNodeExtOverrideIfAny(componentId, stableKey, ref resolved, out bool hasDiagOverride);
            if (!resolved.IsDefault || hasDiagOverride)
            {
                _ = TryAttachNodeExt(nodeIndex, in resolved);
            }
        }

        return nodeIndex;
    }

    /// <summary>Emits an extended UTF-8 <c>&lt;Text&gt;</c> leaf node formatted zero-GC via <see cref="ArenaInterpolatedStringHandler"/>.</summary>
    internal uint TextWithExt(
        in Style style,
        in NodeExt ext,
        scoped ArenaInterpolatedStringHandler handler,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId)
    {
        uint nodeIndex = Text(in style, handler, componentId, stableKey, interaction, eventSlotId);
        if (nodeIndex != ElementNode.NoneIndex)
        {
            NodeExt resolved = ext;
            ApplyDiagnosticsNodeExtOverrideIfAny(componentId, stableKey, ref resolved, out bool hasDiagOverride);
            if (!resolved.IsDefault || hasDiagOverride)
            {
                _ = TryAttachNodeExt(nodeIndex, in resolved);
            }
        }

        return nodeIndex;
    }

    /// <summary>
    /// Begins building an inline attributed <c>&lt;RichText&gt;</c> leaf node, deferring
    /// <see cref="EmitNode"/> until <see cref="EndRichText"/> so every interpolated <c>&lt;Span&gt;</c>
    /// sees <see cref="CanAcceptText"/> == <c>true</c> even when <c>&lt;RichText&gt;</c> is the root node.
    /// </summary>
    internal void BeginRichText(
        in Style style,
        in NodeExt ext,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId)
    {
        EnsureActive();
        if (_inRichText)
        {
            throw new InvalidOperationException("Nested <RichText> blocks are not supported.");
        }

        _inRichText = true;
        _richTextStyle = style;
        _richTextExt = ext;
        _richTextComponentId = componentId;
        _richTextStableKey = stableKey;
        _richTextInteraction = interaction;
        _richTextEventSlotId = eventSlotId;
        _richTextUtf8Start = _utf8ByteCount;
        _richTextSpanStart = _richTextSpanCount;
        _pendingRichTextSpanCount = 0;
        _richTextOverflowed = !CanAcceptText;
    }

    /// <summary>Appends a UTF-8 byte span into the active <c>&lt;RichText&gt;</c> node (0 B GC).</summary>
    internal int AddRichTextSpan(scoped ReadOnlySpan<byte> utf8Text, in RichTextSpan spanStyle)
    {
        EnsureActive();
        if (!_inRichText)
        {
            throw new InvalidOperationException("AddRichTextSpan requires an active BeginRichText block.");
        }

        if (_richTextOverflowed)
        {
            return -1;
        }

        if (_richTextSpanCount >= FrameArena.MaxRichTextSpans)
        {
            _richTextOverflowed = true;
            _truncated = true;
            return -1;
        }

        uint nodeRelativeStart = _utf8ByteCount - _richTextUtf8Start;
        uint byteLen = (uint)utf8Text.Length;
        if ((ulong)_utf8ByteCount + byteLen > FrameArena.Utf8CapacityBytes)
        {
            _richTextOverflowed = true;
            _truncated = true;
            return -1;
        }

        if (byteLen > 0)
        {
            utf8Text.CopyTo(new Span<byte>(_utf8Base + _utf8ByteCount, utf8Text.Length));
            _utf8ByteCount += byteLen;
            _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex, _hasOverlays);
        }

        return AppendRichSpanDescriptor(nodeRelativeStart, byteLen, in spanStyle);
    }

    /// <summary>Appends an interpolated UTF-8 span into the active <c>&lt;RichText&gt;</c> node (0 B GC).</summary>
    internal int AddRichTextSpan(scoped ArenaInterpolatedStringHandler handler, in RichTextSpan spanStyle)
    {
        EnsureActive();
        if (!_inRichText)
        {
            throw new InvalidOperationException("AddRichTextSpan requires an active BeginRichText block.");
        }

        if (_richTextOverflowed || handler.Overflowed)
        {
            _richTextOverflowed = true;
            _truncated = true;
            return -1;
        }

        if (handler.Utf8BasePointer != _utf8Base || handler.StartOffset != _utf8ByteCount)
        {
            _richTextOverflowed = true;
            _truncated = true;
            return -1;
        }

        if (_richTextSpanCount >= FrameArena.MaxRichTextSpans)
        {
            _richTextOverflowed = true;
            _truncated = true;
            return -1;
        }

        uint nodeRelativeStart = handler.StartOffset - _richTextUtf8Start;
        uint byteLen = handler.Length;
        _utf8ByteCount = handler.EndOffset;
        _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex, _hasOverlays);

        return AppendRichSpanDescriptor(nodeRelativeStart, byteLen, in spanStyle);
    }

    /// <summary>
    /// Finalizes the active <c>&lt;RichText&gt;</c> block and emits a single <see cref="ElementKind.RichText"/>
    /// node (rolling back cleanly on arena/span overflow).
    /// </summary>
    internal uint EndRichText()
    {
        EnsureActive();
        if (!_inRichText)
        {
            throw new InvalidOperationException("EndRichText called without a matching BeginRichText.");
        }

        _inRichText = false;
        if (_richTextOverflowed || _nodeExtCount >= FrameArena.MaxNodeExts)
        {
            RollbackPendingRichText();
            _truncated = true;
            return ElementNode.NoneIndex;
        }

        uint totalUtf8Len = _utf8ByteCount - _richTextUtf8Start;
        uint nodeIndex = EmitNode(
            ElementKind.RichText,
            in _richTextStyle,
            _richTextUtf8Start,
            totalUtf8Len,
            _richTextComponentId,
            _richTextStableKey,
            _richTextInteraction,
            _richTextEventSlotId);

        if (nodeIndex == ElementNode.NoneIndex)
        {
            RollbackPendingRichText();
            return ElementNode.NoneIndex;
        }

        NodeExt ext = _richTextExt;
        ApplyDiagnosticsNodeExtOverrideIfAny(_richTextComponentId, _richTextStableKey, ref ext, out _);
        ext.RichSpanStart = _pendingRichTextSpanCount > 0 ? _richTextSpanStart : 0u;
        ext.RichSpanCount = _pendingRichTextSpanCount;

        if (!TryAttachNodeExt(nodeIndex, in ext))
        {
            // Node already emitted; clear its span association cleanly.
            _richTextSpanCount = _richTextSpanStart;
            _pendingRichTextSpanCount = 0;
            _arena.SyncNodeExtCounts(_nodeExtCount, _richTextSpanCount);
        }

        _pendingRichTextSpanCount = 0;
        return nodeIndex;
    }

    /// <summary>Opens a non-<c>Focusable</c> <c>&lt;SelectionArea&gt;</c> container and records it with the host (0 B GC).</summary>
    internal uint BeginSelectionArea(
        in Style style,
        uint componentId,
        uint stableKey,
        ColorToken highlightColor)
    {
        uint nodeIndex = OpenContainer(
            in style,
            componentId,
            stableKey,
            InteractionFlags.None,
            ElementNode.NoEventSlot);

        if (nodeIndex != ElementNode.NoneIndex && _componentHost?.SelectionAreas is { } table)
        {
            table.RecordAreaScope(componentId, stableKey, nodeIndex, highlightColor, _componentHost.CurrentFrame);
        }

        return nodeIndex;
    }

    /// <summary>Closes the active <c>&lt;SelectionArea&gt;</c> container.</summary>
    internal void EndSelectionArea() => CloseContainer();

    /// <summary>Marks <paramref name="nodeIndex"/> and its subtree as excluded from <c>&lt;SelectionArea&gt;</c> selection (0 B GC).</summary>
    internal void RecordSelectionOptOut(uint nodeIndex, uint componentId)
    {
        EnsureActive();
        if (nodeIndex != ElementNode.NoneIndex && _componentHost?.SelectionAreas is { } table)
        {
            table.RecordOptOutScope(componentId, nodeIndex, _componentHost.CurrentFrame);
        }
    }

    /// <summary>Opens a <c>&lt;SelectionOptOut&gt;</c> container excluded from enclosing <c>&lt;SelectionArea&gt;</c> selection (0 B GC).</summary>
    internal uint BeginSelectionOptOut(in Style style, uint componentId, uint stableKey)
    {
        uint nodeIndex = OpenContainer(
            in style,
            componentId,
            stableKey,
            InteractionFlags.None,
            ElementNode.NoEventSlot);
        RecordSelectionOptOut(nodeIndex, componentId);
        return nodeIndex;
    }

    /// <summary>Closes the active <c>&lt;SelectionOptOut&gt;</c> container.</summary>
    internal void EndSelectionOptOut() => CloseContainer();

    /// <summary>
    /// Emits a multi-line wrapped <c>&lt;TextArea&gt;</c> synced directly from UTF-8 bytes with 0 B GC.
    /// </summary>
    internal uint TextAreaUtf8(
        in Style inputStyle,
        ReadOnlySpan<byte> syncUtf8,
        bool applySyncUtf8,
        ReadOnlySpan<byte> placeholderUtf8,
        int rows,
        bool isReadOnly,
        uint componentId,
        uint stableKey,
        InteractionFlags interaction,
        ushort eventSlotId,
        bool applyDefaultFocusRing = true,
        uint userKey = 0) =>
        TextAreaCore(
            in inputStyle,
            value: null,
            hasControlledValue: false,
            syncUtf8,
            useUtf8Sync: true,
            applySyncUtf8,
            placeholderUtf8,
            rows,
            isReadOnly,
            componentId,
            stableKey,
            interaction,
            eventSlotId,
            applyDefaultFocusRing,
            userKey);

    internal readonly uint ActiveRichTextComponentId => _richTextComponentId;
    internal readonly uint ActiveRichTextStableKey => _richTextStableKey;

    private int AppendRichSpanDescriptor(uint nodeRelativeStart, uint byteLen, in RichTextSpan spanStyle)
    {
        uint writeIdx = _richTextSpanCount;
        RichTextSpan record = spanStyle;
        record.ByteStart = nodeRelativeStart;
        record.ByteLength = byteLen;
        _richTextSpans[writeIdx] = record;

        int localSpanIndex = (int)_pendingRichTextSpanCount;
        _pendingRichTextSpanCount++;
        _richTextSpanCount++;
        _arena.SyncNodeExtCounts(_nodeExtCount, _richTextSpanCount);
        return localSpanIndex;
    }

    private void RollbackPendingRichText()
    {
        _utf8ByteCount = _richTextUtf8Start;
        _richTextSpanCount = _richTextSpanStart;
        _pendingRichTextSpanCount = 0;
        _arena.SyncCounts(_nodeCount, _utf8ByteCount, _rootNodeIndex, _hasOverlays);
        _arena.SyncNodeExtCounts(_nodeExtCount, _richTextSpanCount);
    }
}
