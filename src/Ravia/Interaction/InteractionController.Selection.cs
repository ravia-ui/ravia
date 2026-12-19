namespace Ravia;

public sealed partial class InteractionController
{
    private const float LinkDragThresholdPx = 4.0f;

    private bool _isSelectionDragging;
    private int _selectionDragAreaIndex = -1;
    private float _selectionDownX;
    private float _selectionDownY;
    private bool _selectionDraggedPastThreshold;

    private bool _hasPendingRichLink;
    private uint _pendingLinkComponentId;
    private uint _pendingLinkRichStableKey;
    private int _pendingLinkSpanIndex = -1;
    private ushort _pendingLinkSlotId;

    /// <summary>True while a pointer drag over a <c>&lt;SelectionArea&gt;</c> is active.</summary>
    public bool IsSelectionDragging => _isSelectionDragging;

    private bool TryHandleSelectionPointerDown(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers,
        byte clickCount)
    {
        ClearPendingSelectionAndLinkState();

        // 1. Perform clip-aware, overlay-occluding, transform-aware hit-test once (0 B GC).
        DiagnosticsHitMatch topHit = HitTester.HitTestAnyVisibleNode(arena, x, y);
        if (topHit.IsMatch && topHit.Kind == ElementKind.RichText)
        {
            uint hitRichNode = topHit.NodeIndex;
            TextHitTestExtResult linkHit = HitTestNodeText(arena, host, hitRichNode, x, y);
            if (linkHit.LinkId != 0 && linkHit.SpanIndex >= 0)
            {
                ref readonly ElementNode richNode = ref arena.ActiveNodes[(int)hitRichNode];
                if (richNode.ComponentId != 0)
                {
                    _hasPendingRichLink = true;
                    _pendingLinkComponentId = richNode.ComponentId;
                    _pendingLinkRichStableKey = richNode.StableKey;
                    _pendingLinkSpanIndex = linkHit.SpanIndex;
                    _pendingLinkSlotId = linkHit.LinkId;
                    _selectionDownX = x;
                    _selectionDownY = y;
                    _selectionDraggedPastThreshold = false;
                }
            }
        }

        // 2. Check whether the visible topmost node belongs to a <SelectionArea> entry or scope.
        SelectionAreaStateTable table = host.SelectionAreas;
        if (TryFindSelectionTargetAt(arena, host, table, in topHit, x, y, out int areaIdx, out int entryIdx, out int byteOffset))
        {
            _selectionDownX = x;
            _selectionDownY = y;
            _selectionDraggedPastThreshold = false;

            if (clickCount >= 3)
            {
                // Triple-click selects the entire text node/paragraph and cancels any pending link click.
                _hasPendingRichLink = false;
                SelectionAreaStateTable.SelectableTextEntry entry = table.Entries[entryIdx];
                int len = (int)entry.TextUtf8Length;
                bool changed = table.SetSelection(areaIdx, entryIdx, 0, entryIdx, len, host);
                table.EmitHighlightsToArena(arena);
                return changed || len > 0;
            }

            if (clickCount == 2)
            {
                // Double-click selects the enclosing word and cancels any pending link click.
                _hasPendingRichLink = false;
                SelectionAreaStateTable.SelectableTextEntry entry = table.Entries[entryIdx];
                ReadOnlySpan<byte> text = SliceNodeUtf8(arena, entry.TextUtf8Offset, entry.TextUtf8Length);
                SelectionAreaStateTable.FindWordRange(text, byteOffset, out int wStart, out int wEnd);
                bool changed = table.SetSelection(areaIdx, entryIdx, wStart, entryIdx, wEnd, host);
                table.EmitHighlightsToArena(arena);
                return changed || wEnd > wStart;
            }

            _isSelectionDragging = true;
            _selectionDragAreaIndex = areaIdx;
            bool selectionChanged;
            if ((modifiers & KeyModifiers.Shift) != 0 && table.HasAnySelection && table.ActiveAreaIndex == areaIdx)
            {
                selectionChanged = table.UpdateFocus(areaIdx, entryIdx, byteOffset, host);
            }
            else
            {
                selectionChanged = table.SetSelection(areaIdx, entryIdx, byteOffset, entryIdx, byteOffset, host);
            }

            table.EmitHighlightsToArena(arena);
            return selectionChanged || _hasPendingRichLink;
        }

        // Clicked outside any selectable area: clear prior selection highlights cleanly.
        bool cleared = table.ClearAllSelections(host);
        if (cleared)
        {
            table.EmitHighlightsToArena(arena);
        }

        return cleared || _hasPendingRichLink;
    }

    private bool TryHandleSelectionPointerMove(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y)
    {
        if (!_isSelectionDragging && !_hasPendingRichLink)
        {
            return false;
        }

        float dx = x - _selectionDownX;
        float dy = y - _selectionDownY;
        if (!_selectionDraggedPastThreshold && (dx * dx + dy * dy) > (LinkDragThresholdPx * LinkDragThresholdPx))
        {
            _selectionDraggedPastThreshold = true;
            _hasPendingRichLink = false;
        }

        if (!_isSelectionDragging)
        {
            return false;
        }

        SelectionAreaStateTable table = host.SelectionAreas;
        if (!TryResolveNearestEntryInArea(arena, host, table, _selectionDragAreaIndex, x, y, out int entryIdx, out int byteOffset))
        {
            return false;
        }

        bool changed = table.UpdateFocus(_selectionDragAreaIndex, entryIdx, byteOffset, host);
        if (changed)
        {
            table.EmitHighlightsToArena(arena);
        }

        return changed;
    }

    private bool TryHandleSelectionPointerUp(
        FrameArena arena,
        ComponentHost host,
        float x,
        float y,
        KeyModifiers modifiers)
    {
        bool wasDragging = _isSelectionDragging;
        bool checkLink = _hasPendingRichLink && !_selectionDraggedPastThreshold;
        uint linkCompId = _pendingLinkComponentId;
        uint linkRichKey = _pendingLinkRichStableKey;
        int linkSpanIdx = _pendingLinkSpanIndex;
        ushort linkSlotId = _pendingLinkSlotId;

        ClearPendingSelectionAndLinkState();

        if (checkLink && linkSlotId != 0 && linkCompId != 0)
        {
            DiagnosticsHitMatch upTopHit = HitTester.HitTestAnyVisibleNode(arena, x, y);
            if (upTopHit.IsMatch &&
                upTopHit.Kind == ElementKind.RichText &&
                upTopHit.NodeIndex < arena.NodeCount)
            {
                ref readonly ElementNode upNode = ref arena.ActiveNodes[(int)upTopHit.NodeIndex];
                if (upNode.ComponentId == linkCompId && upNode.StableKey == linkRichKey)
                {
                    TextHitTestExtResult upHit = HitTestNodeText(arena, host, upTopHit.NodeIndex, x, y);
                    if (upHit.LinkId == linkSlotId && upHit.SpanIndex == linkSpanIdx)
                    {
                        uint spanStableKey = FrameBuilder.ComputeSpanStableKey(linkRichKey, linkSpanIdx);
                        _ = host.DispatchEvent(
                            new ComponentId(linkCompId),
                            linkSlotId,
                            new UiEvent(
                                UiEventKind.Click,
                                pointerX: x,
                                pointerY: y,
                                modifiers: (byte)modifiers,
                                nodeIndex: upTopHit.NodeIndex,
                                stableKey: spanStableKey));
                        return true;
                    }
                }
            }
        }

        return wasDragging;
    }

    private bool TryHandleSelectionKeyDown(
        FrameArena arena,
        ComponentHost host,
        KeyCode key,
        KeyModifiers modifiers)
    {
        bool primaryShortcut = (modifiers & (KeyModifiers.Meta | KeyModifiers.Control)) != 0;
        bool shift = (modifiers & KeyModifiers.Shift) != 0;
        bool alt = (modifiers & KeyModifiers.Alt) != 0;
        SelectionAreaStateTable table = host.SelectionAreas;

        if (primaryShortcut && !shift && !alt)
        {
            if (key == KeyCode.C && table.TryExtractSelectedUtf8(arena, out ReadOnlySpan<byte> selectedUtf8))
            {
                host.Clipboard?.WriteUtf8(selectedUtf8);
                return true;
            }

            if (key == KeyCode.A && table.SelectAll(host))
            {
                table.EmitHighlightsToArena(arena);
                return true;
            }
        }

        if (key == KeyCode.Escape && modifiers == KeyModifiers.None && table.ClearAllSelections(host))
        {
            table.EmitHighlightsToArena(arena);
            return true;
        }

        return false;
    }

    private void ClearPendingSelectionAndLinkState()
    {
        _isSelectionDragging = false;
        _selectionDragAreaIndex = -1;
        _selectionDraggedPastThreshold = false;
        _hasPendingRichLink = false;
        _pendingLinkComponentId = 0;
        _pendingLinkRichStableKey = 0;
        _pendingLinkSpanIndex = -1;
        _pendingLinkSlotId = 0;
    }

    private static bool TryFindSelectionTargetAt(
        FrameArena arena,
        ComponentHost host,
        SelectionAreaStateTable table,
        in DiagnosticsHitMatch topHit,
        float x,
        float y,
        out int areaIndex,
        out int entryIndex,
        out int byteOffset)
    {
        if (!topHit.IsMatch)
        {
            areaIndex = -1;
            entryIndex = -1;
            byteOffset = 0;
            return false;
        }

        // First pass: topmost visible node is directly a selectable <Text> or <RichText> entry.
        int directEntry = table.FindEntryByNodeIndex(topHit.NodeIndex);
        if (directEntry >= 0)
        {
            ReadOnlySpan<SelectionAreaStateTable.SelectableTextEntry> entries = table.Entries;
            areaIndex = entries[directEntry].AreaIndex;
            entryIndex = directEntry;
            TextHitTestExtResult hit = HitTestNodeText(arena, host, entries[directEntry].NodeIndex, x, y);
            byteOffset = hit.ByteIndex;
            return true;
        }

        // Second pass: topmost visible node is padding/container inside an active <SelectionArea>
        // (stopping at <SelectionOptOut>, nested <SelectionArea>, and <OverlayPortal> boundaries).
        int hitArea = -1;
        for (int a = 0; a < table.AreaCount; a++)
        {
            table.GetAreaEntryRange(a, out _, out int count);
            if (count <= 0)
            {
                continue;
            }

            if (table.IsNodeInAreaSubtree(arena, a, topHit.NodeIndex))
            {
                hitArea = a;
                break;
            }
        }

        if (hitArea >= 0 && TryResolveNearestEntryInArea(arena, host, table, hitArea, x, y, out entryIndex, out byteOffset))
        {
            areaIndex = hitArea;
            return true;
        }

        areaIndex = -1;
        entryIndex = -1;
        byteOffset = 0;
        return false;
    }

    private static bool TryResolveNearestEntryInArea(
        FrameArena arena,
        ComponentHost host,
        SelectionAreaStateTable table,
        int areaIndex,
        float x,
        float y,
        out int entryIndex,
        out int byteOffset)
    {
        table.GetAreaEntryRange(areaIndex, out int first, out int count);
        if (count <= 0)
        {
            entryIndex = -1;
            byteOffset = 0;
            return false;
        }

        ReadOnlySpan<SelectionAreaStateTable.SelectableTextEntry> entries = table.Entries;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;

        int bestEntry = first;
        float bestDistSq = float.PositiveInfinity;
        for (int i = first; i < first + count; i++)
        {
            uint nodeIdx = entries[i].NodeIndex;
            if (nodeIdx >= (uint)boxes.Length)
            {
                continue;
            }

            ref readonly LayoutBox box = ref boxes[(int)nodeIdx];
            if (BoxContains(in box, x, y))
            {
                bestEntry = i;
                break;
            }

            float cx = Math.Clamp(x, box.X, box.X + box.Width);
            float cy = Math.Clamp(y, box.Y, box.Y + box.Height);
            float dx = x - cx;
            float dy = y - cy;
            float distSq = dx * dx + dy * dy;
            if (distSq < bestDistSq)
            {
                bestDistSq = distSq;
                bestEntry = i;
            }
        }

        entryIndex = bestEntry;
        uint bestNodeIdx = entries[bestEntry].NodeIndex;
        if (bestNodeIdx < (uint)boxes.Length)
        {
            ref readonly LayoutBox b = ref boxes[(int)bestNodeIdx];
            if (y < b.Y)
            {
                byteOffset = 0;
                return true;
            }

            if (y > b.Y + b.Height)
            {
                byteOffset = (int)entries[bestEntry].TextUtf8Length;
                return true;
            }
        }

        TextHitTestExtResult hit = HitTestNodeText(arena, host, bestNodeIdx, x, y);
        byteOffset = hit.ByteIndex;
        return true;
    }

    private static TextHitTestExtResult HitTestNodeText(
        FrameArena arena,
        ComponentHost host,
        uint nodeIndex,
        float x,
        float y)
    {
        if (nodeIndex >= arena.NodeCount)
        {
            return new TextHitTestExtResult(0, -1, 0);
        }

        ref readonly ElementNode node = ref arena.ActiveNodes[(int)nodeIndex];
        ref readonly LayoutBox box = ref arena.ActiveLayoutBoxes[(int)nodeIndex];
        ReadOnlySpan<byte> utf8 = SliceNodeUtf8(arena, node.TextUtf8Offset, node.TextUtf8Length);
        if (utf8.IsEmpty)
        {
            return new TextHitTestExtResult(0, -1, 0);
        }

        arena.ResolveNodeDirectionAndBorders(
            nodeIndex,
            out NodeLayoutExt layoutExt,
            out bool ambientRtl,
            out float borderTop,
            out float borderRight,
            out _,
            out float borderLeft);
        float padLeft = node.Style.Padding.Left + borderLeft;
        float padTop = node.Style.Padding.Top + borderTop;
        float padRight = node.Style.Padding.Right + borderRight;
        float localX = x - (box.X + padLeft);
        float localY = y - (box.Y + padTop);
        float contentW = MathF.Max(0f, box.Width - padLeft - padRight);

        bool hasExt = arena.TryGetNodeExt(nodeIndex, out NodeExt ext);
        ReadOnlySpan<RichTextSpan> spans = hasExt && node.Kind == ElementKind.RichText
            ? arena.GetRichTextSpans(in ext)
            : ReadOnlySpan<RichTextSpan>.Empty;
        bool noWrap = (node.Style.Flags & StyleFlags.TextNoWrap) != 0;

        if (host.TextMetrics is { } metrics)
        {
            return metrics.HitTestTextExt(
                utf8,
                in ext,
                hasExt,
                spans,
                localX,
                localY,
                contentW,
                node.Style.FontSize,
                node.Style.LineHeight,
                node.Style.FontWeight,
                noWrap,
                arena.DpiScale,
                arena.OsTextScale,
                in layoutExt,
                ambientRtl);
        }

        // Pure managed monospace fallback when no GPU text-metrics provider is attached (headless unit tests).
        float fontSize = node.Style.FontSize > 0f ? node.Style.FontSize : 14f;
        float charAdvance = fontSize * 0.6f;
        int approxByte = localX <= 0f
            ? 0
            : Math.Clamp((int)MathF.Round(localX / MathF.Max(1f, charAdvance)), 0, utf8.Length);
        while (approxByte > 0 && approxByte < utf8.Length && (utf8[approxByte] & 0xC0) == 0x80)
        {
            approxByte--;
        }

        int hitSpan = -1;
        ushort hitLink = 0;
        for (int i = 0; i < spans.Length; i++)
        {
            uint start = spans[i].ByteStart;
            uint end = start + spans[i].ByteLength;
            if ((uint)approxByte >= start && (uint)approxByte < end)
            {
                hitSpan = i;
                hitLink = spans[i].LinkId;
                break;
            }
        }

        return new TextHitTestExtResult(approxByte, hitSpan, hitLink);
    }

    private static bool BoxContains(in LayoutBox box, float x, float y) =>
        x >= box.X && x <= box.X + box.Width && y >= box.Y && y <= box.Y + box.Height;

    private static ReadOnlySpan<byte> SliceNodeUtf8(FrameArena arena, uint offset, uint length)
    {
        ReadOnlySpan<byte> slab = arena.ActiveUtf8Bytes;
        if (length == 0 || (ulong)offset + length > (ulong)slab.Length)
        {
            return ReadOnlySpan<byte>.Empty;
        }

        return slab.Slice((int)offset, (int)length);
    }
}
