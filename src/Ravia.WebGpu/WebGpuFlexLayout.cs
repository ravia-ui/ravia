namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC pure-C# Flexbox/Box layout solver for <c>Ravia.WebGpu</c> writing computed
/// <see cref="LayoutBox"/> bounds directly into <see cref="FrameArena"/>'s <see cref="FramePacket.LayoutBoxesOut"/>.
/// Supports <see cref="StyleFlags.DisplayNone"/>, <see cref="PositionMode.Absolute"/>,
/// <see cref="FlexDirection"/>, <see cref="JustifyContent"/>, <see cref="AlignItems"/>,
/// <c>Padding</c>/<c>Margin</c>/<c>Gap</c>/<c>FlexGrow</c>, and <see cref="StyleFlags.OverlayPortal"/>
/// anchor placement with viewport clamping.
/// </summary>
public sealed unsafe class WebGpuFlexLayout
{
    private uint[] _overlayQueue = new uint[256];
    private uint[] _stackIndices = new uint[512];
    private float[] _stackMain = new float[512];
    private float[] _stackCross = new float[512];
    private float[] _intrinsicW = new float[512];
    private float[] _intrinsicH = new float[512];
    private float[] _intrinsicAvailW = new float[512];
    private float[] _intrinsicAvailH = new float[512];
    private uint[] _intrinsicStamp = new uint[512];
    private uint _frameStamp;

    /// <summary>
    /// Computes layout for every active node in <paramref name="arena"/> and writes global logical
    /// <see cref="LayoutBox"/> coordinates into <c>packet.LayoutBoxesOut</c> (0 B steady-state GC).
    /// </summary>
    public void ComputeLayout(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        FramePacket packet = arena.BuildPacket();
        if (packet.NodeCount == 0 || packet.RootNodeIndex == ElementNode.NoneIndex || packet.RootNodeIndex >= packet.NodeCount)
        {
            return;
        }

        EnsureIntrinsicCapacity((int)packet.NodeCount);
        _frameStamp++;
        if (_frameStamp == 0)
        {
            Array.Clear(_intrinsicStamp);
            _frameStamp = 1;
        }

        // Clear all output boxes deterministically.
        for (uint i = 0; i < packet.NodeCount; i++)
        {
            packet.LayoutBoxesOut[i] = default;
        }

        int overlayCount = 0;
        LayoutNode(
            in packet,
            packet.RootNodeIndex,
            originX: 0f,
            originY: 0f,
            availW: packet.LogicalWidth,
            availH: packet.LogicalHeight,
            isRoot: true,
            forceWidth: false,
            forceHeight: false,
            scratchTop: 0,
            ref overlayCount);

        // Pass 2: Position hoisted OverlayPortal subtrees anchored to OverlayAnchorIndex (including nested overlays).
        for (int i = 0; i < overlayCount; i++)
        {
            uint overlayIdx = _overlayQueue[i];
            LayoutOverlay(in packet, overlayIdx, ref overlayCount);
        }
    }

    private void LayoutNode(
        in FramePacket packet,
        uint nodeIndex,
        float originX,
        float originY,
        float availW,
        float availH,
        bool isRoot,
        bool forceWidth,
        bool forceHeight,
        int scratchTop,
        ref int overlayCount)
    {
        if (nodeIndex >= packet.NodeCount)
        {
            return;
        }

        ElementNode* node = packet.Nodes + nodeIndex;
        if ((node->Style.Flags & StyleFlags.DisplayNone) != 0)
        {
            packet.LayoutBoxesOut[nodeIndex] = default;
            return;
        }

        float padL = ResolveEdge(node->Style.Padding.Left);
        float padR = ResolveEdge(node->Style.Padding.Right);
        float padT = ResolveEdge(node->Style.Padding.Top);
        float padB = ResolveEdge(node->Style.Padding.Bottom);

        float width = ResolveExplicitSize(node->Style.Width, availW, out bool hasWidth);
        float height = ResolveExplicitSize(node->Style.Height, availH, out bool hasHeight);

        if (forceWidth && !hasWidth)
        {
            width = availW;
            hasWidth = true;
        }

        if (forceHeight && !hasHeight)
        {
            height = availH;
            hasHeight = true;
        }

        if (isRoot)
        {
            if (!hasWidth)
            {
                width = availW;
                hasWidth = true;
            }

            if (!hasHeight)
            {
                height = availH;
                hasHeight = true;
            }
        }

        if (node->Kind == ElementKind.Text)
        {
            float fontSize = node->Style.FontSize > 0f ? node->Style.FontSize : 14f;
            float lineHeight = node->Style.LineHeight > 0f ? node->Style.LineHeight : fontSize * 1.35f;
            float estW = MathF.Min(availW, MathF.Max(8f, node->TextUtf8Length * fontSize * 0.56f));
            float estH = lineHeight;
            if (!hasWidth) width = estW;
            if (!hasHeight) height = estH;
            width = ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, availW);
            height = ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, availH);
            packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(originX, originY, width, height, estW, estH);
            return;
        }

        bool isRow = node->Style.Direction is FlexDirection.Row or FlexDirection.RowReverse;
        float mainGap = isRow ? node->Style.GapColumn : node->Style.GapRow;

        // Collect flow children into flat reusable stack frame (0 B steady-state GC, no sibling cap).
        int frameStart = scratchTop;
        int flowCount = 0;
        float totalFixedMain = 0f;
        float totalGrow = 0f;
        float maxCross = 0f;

        float innerAvailW = MathF.Max(0f, (hasWidth ? width : availW) - padL - padR);
        float innerAvailH = MathF.Max(0f, (hasHeight ? height : availH) - padT - padB);

        uint child = node->FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < packet.NodeCount && guard++ < FrameArena.MaxNodes)
        {
            ElementNode* c = packet.Nodes + child;
            if ((c->Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                child = c->NextSiblingIndex;
                continue;
            }

            if ((c->Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                if (overlayCount == _overlayQueue.Length)
                {
                    Array.Resize(ref _overlayQueue, _overlayQueue.Length * 2);
                }

                _overlayQueue[overlayCount++] = child;
                child = c->NextSiblingIndex;
                continue;
            }

            if (c->Style.Position == PositionMode.Absolute)
            {
                child = c->NextSiblingIndex;
                continue;
            }

            MeasureIntrinsic(in packet, child, innerAvailW, innerAvailH, out float cw, out float ch);
            float mainSize = isRow ? cw : ch;
            float crossSize = isRow ? ch : cw;
            float marginMain = isRow
                ? ResolveEdge(c->Style.Margin.Left) + ResolveEdge(c->Style.Margin.Right)
                : ResolveEdge(c->Style.Margin.Top) + ResolveEdge(c->Style.Margin.Bottom);
            float marginCross = isRow
                ? ResolveEdge(c->Style.Margin.Top) + ResolveEdge(c->Style.Margin.Bottom)
                : ResolveEdge(c->Style.Margin.Left) + ResolveEdge(c->Style.Margin.Right);

            int slot = frameStart + flowCount;
            EnsureStackCapacity(slot + 1);
            _stackIndices[slot] = child;
            _stackMain[slot] = mainSize;
            _stackCross[slot] = crossSize;
            totalFixedMain += mainSize + marginMain;
            if (c->Style.FlexGrow > 0f)
            {
                totalGrow += c->Style.FlexGrow;
            }

            maxCross = MathF.Max(maxCross, crossSize + marginCross);
            flowCount++;
            child = c->NextSiblingIndex;
        }

        int childScratchTop = frameStart + flowCount;
        float totalGaps = flowCount > 1 ? mainGap * (flowCount - 1) : 0f;
        float contentW = isRow ? totalFixedMain + totalGaps : maxCross;
        float contentH = isRow ? maxCross : totalFixedMain + totalGaps;

        if (!hasWidth)
        {
            width = contentW + padL + padR;
        }

        if (!hasHeight)
        {
            height = contentH + padT + padB;
        }

        width = ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, availW);
        height = ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, availH);

        packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(originX, originY, width, height, contentW, contentH);

        float finalInnerW = MathF.Max(0f, width - padL - padR);
        float finalInnerH = MathF.Max(0f, height - padT - padB);
        float finalMain = isRow ? finalInnerW : finalInnerH;
        float finalCross = isRow ? finalInnerH : finalInnerW;

        float freeMain = MathF.Max(0f, finalMain - totalFixedMain - totalGaps);
        bool distributedGrow = totalGrow > 0f && freeMain > 0f;
        if (distributedGrow)
        {
            for (int i = 0; i < flowCount; i++)
            {
                int slot = frameStart + i;
                float grow = packet.Nodes[_stackIndices[slot]].Style.FlexGrow;
                if (grow > 0f)
                {
                    _stackMain[slot] += freeMain * (grow / totalGrow);
                }
            }

            freeMain = 0f;
        }

        float cursorMain = 0f;
        float extraBetween = 0f;
        switch (node->Style.JustifyContent)
        {
            case JustifyContent.FlexEnd:
                cursorMain = freeMain;
                break;
            case JustifyContent.Center:
                cursorMain = freeMain * 0.5f;
                break;
            case JustifyContent.SpaceBetween:
                extraBetween = flowCount > 1 ? freeMain / (flowCount - 1) : 0f;
                break;
            case JustifyContent.SpaceAround:
                if (flowCount > 0)
                {
                    extraBetween = freeMain / flowCount;
                    cursorMain = extraBetween * 0.5f;
                }

                break;
            case JustifyContent.SpaceEvenly:
                extraBetween = freeMain / (flowCount + 1);
                cursorMain = extraBetween;
                break;
        }

        bool reverse = node->Style.Direction is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
        for (int idx = 0; idx < flowCount; idx++)
        {
            int i = reverse ? (flowCount - 1 - idx) : idx;
            int slot = frameStart + i;
            uint cIdx = _stackIndices[slot];
            ElementNode* c = packet.Nodes + cIdx;
            float mL = ResolveEdge(c->Style.Margin.Left);
            float mR = ResolveEdge(c->Style.Margin.Right);
            float mT = ResolveEdge(c->Style.Margin.Top);
            float mB = ResolveEdge(c->Style.Margin.Bottom);

            float cMain = _stackMain[slot];
            float cCross = _stackCross[slot];
            bool hasExplicitCross = isRow
                ? c->Style.Height.Unit != DimensionUnit.Auto
                : c->Style.Width.Unit != DimensionUnit.Auto;
            bool stretchedCross = node->Style.AlignItems == AlignItems.Stretch && !hasExplicitCross;
            if (stretchedCross)
            {
                cCross = MathF.Max(cCross, finalCross - (isRow ? (mT + mB) : (mL + mR)));
            }

            float crossOffset = node->Style.AlignItems switch
            {
                AlignItems.Center => MathF.Max(0f, (finalCross - cCross) * 0.5f),
                AlignItems.FlexEnd => MathF.Max(0f, finalCross - cCross),
                _ => 0f,
            };

            float cx = isRow
                ? originX + padL + cursorMain + mL - node->ScrollOffsetX
                : originX + padL + crossOffset + mL - node->ScrollOffsetX;
            float cy = isRow
                ? originY + padT + crossOffset + mT - node->ScrollOffsetY
                : originY + padT + cursorMain + mT - node->ScrollOffsetY;
            float cw = isRow ? cMain : cCross;
            float ch = isRow ? cCross : cMain;

            bool grewMain = distributedGrow && c->Style.FlexGrow > 0f;
            bool forceChildW = isRow ? grewMain : stretchedCross;
            bool forceChildH = isRow ? stretchedCross : grewMain;

            LayoutNode(in packet, cIdx, cx, cy, cw, ch, isRoot: false, forceWidth: forceChildW, forceHeight: forceChildH, childScratchTop, ref overlayCount);
            cursorMain += cMain + (isRow ? mL + mR : mT + mB) + mainGap + extraBetween;
        }

        // Layout PositionMode.Absolute children against this container's padding box.
        child = node->FirstChildIndex;
        guard = 0;
        while (child != ElementNode.NoneIndex && child < packet.NodeCount && guard++ < FrameArena.MaxNodes)
        {
            ElementNode* c = packet.Nodes + child;
            if ((c->Style.Flags & (StyleFlags.DisplayNone | StyleFlags.OverlayPortal)) == 0 &&
                c->Style.Position == PositionMode.Absolute)
            {
                float ax = originX + ResolveEdge(c->Style.Inset.Left);
                float ay = originY + ResolveEdge(c->Style.Inset.Top);
                MeasureIntrinsic(in packet, child, width, height, out float aw, out float ah);
                LayoutNode(in packet, child, ax, ay, aw, ah, isRoot: false, forceWidth: false, forceHeight: false, childScratchTop, ref overlayCount);
            }

            child = c->NextSiblingIndex;
        }
    }

    private void LayoutOverlay(in FramePacket packet, uint overlayIdx, ref int overlayCount)
    {
        if (overlayIdx >= packet.NodeCount)
        {
            return;
        }

        ElementNode* ov = packet.Nodes + overlayIdx;
        MeasureIntrinsic(in packet, overlayIdx, packet.LogicalWidth, packet.LogicalHeight, out float ow, out float oh);
        float ox = 0f;
        float oy = 0f;
        float offset = ov->Style.OverlayOffsetPx;

        LayoutBox anchor = ov->OverlayAnchorIndex < packet.NodeCount
            ? packet.LayoutBoxesOut[ov->OverlayAnchorIndex]
            : new LayoutBox(0f, 0f, packet.LogicalWidth, packet.LogicalHeight, packet.LogicalWidth, packet.LogicalHeight);

        switch (ov->Style.OverlayPlacement)
        {
            case OverlayPlacement.TopStart:
                ox = anchor.X;
                oy = anchor.Y - oh - offset;
                break;
            case OverlayPlacement.TopCenter:
                ox = anchor.X + ((anchor.Width - ow) * 0.5f);
                oy = anchor.Y - oh - offset;
                break;
            case OverlayPlacement.TopEnd:
                ox = anchor.X + anchor.Width - ow;
                oy = anchor.Y - oh - offset;
                break;
            case OverlayPlacement.BottomCenter:
                ox = anchor.X + ((anchor.Width - ow) * 0.5f);
                oy = anchor.Y + anchor.Height + offset;
                break;
            case OverlayPlacement.BottomEnd:
                ox = anchor.X + anchor.Width - ow;
                oy = anchor.Y + anchor.Height + offset;
                break;
            case OverlayPlacement.LeftCenter:
                ox = anchor.X - ow - offset;
                oy = anchor.Y + ((anchor.Height - oh) * 0.5f);
                break;
            case OverlayPlacement.RightCenter:
                ox = anchor.X + anchor.Width + offset;
                oy = anchor.Y + ((anchor.Height - oh) * 0.5f);
                break;
            case OverlayPlacement.ViewportCenter:
                ox = (packet.LogicalWidth - ow) * 0.5f;
                oy = (packet.LogicalHeight - oh) * 0.5f;
                break;
            default: // BottomStart / None
                ox = anchor.X;
                oy = anchor.Y + anchor.Height + offset;
                break;
        }

        ox = Math.Clamp(ox, 0f, MathF.Max(0f, packet.LogicalWidth - ow));
        oy = Math.Clamp(oy, 0f, MathF.Max(0f, packet.LogicalHeight - oh));
        LayoutNode(in packet, overlayIdx, ox, oy, ow, oh, isRoot: false, forceWidth: false, forceHeight: false, scratchTop: 0, ref overlayCount);
    }

    private void MeasureIntrinsic(in FramePacket packet, uint nodeIndex, float availW, float availH, out float w, out float h)
    {
        if (_intrinsicStamp[nodeIndex] == _frameStamp &&
            MathF.Abs(_intrinsicAvailW[nodeIndex] - availW) < 0.01f &&
            MathF.Abs(_intrinsicAvailH[nodeIndex] - availH) < 0.01f)
        {
            w = _intrinsicW[nodeIndex];
            h = _intrinsicH[nodeIndex];
            return;
        }

        ElementNode* n = packet.Nodes + nodeIndex;
        w = ResolveExplicitSize(n->Style.Width, availW, out bool hasW);
        h = ResolveExplicitSize(n->Style.Height, availH, out bool hasH);

        if (n->Kind == ElementKind.Text)
        {
            float fontSize = n->Style.FontSize > 0f ? n->Style.FontSize : 14f;
            float lineH = n->Style.LineHeight > 0f ? n->Style.LineHeight : fontSize * 1.35f;
            if (!hasW) w = MathF.Min(availW, MathF.Max(8f, n->TextUtf8Length * fontSize * 0.56f));
            if (!hasH) h = lineH;
        }
        else if (!hasW || !hasH)
        {
            float padW = ResolveEdge(n->Style.Padding.Left) + ResolveEdge(n->Style.Padding.Right);
            float padH = ResolveEdge(n->Style.Padding.Top) + ResolveEdge(n->Style.Padding.Bottom);
            bool isRow = n->Style.Direction is FlexDirection.Row or FlexDirection.RowReverse;
            float gap = isRow ? n->Style.GapColumn : n->Style.GapRow;
            float sumMain = 0f;
            float maxCross = 0f;
            int count = 0;
            uint c = n->FirstChildIndex;
            int guard = 0;
            while (c != ElementNode.NoneIndex && c < packet.NodeCount && guard++ < FrameArena.MaxNodes)
            {
                ElementNode* cn = packet.Nodes + c;
                if ((cn->Style.Flags & (StyleFlags.DisplayNone | StyleFlags.OverlayPortal)) == 0 &&
                    cn->Style.Position != PositionMode.Absolute)
                {
                    MeasureIntrinsic(in packet, c, MathF.Max(0f, availW - padW), MathF.Max(0f, availH - padH), out float cw, out float ch);
                    if (isRow)
                    {
                        sumMain += cw;
                        maxCross = MathF.Max(maxCross, ch);
                    }
                    else
                    {
                        sumMain += ch;
                        maxCross = MathF.Max(maxCross, cw);
                    }

                    count++;
                }

                c = cn->NextSiblingIndex;
            }

            if (count > 1) sumMain += gap * (count - 1);
            if (!hasW) w = MathF.Max(padW + (isRow ? sumMain : maxCross), n->Kind == ElementKind.Canvas ? availW : 0f);
            if (!hasH) h = MathF.Max(padH + (isRow ? maxCross : sumMain), n->Kind is ElementKind.Canvas or ElementKind.Video ? 200f : 0f);
        }

        w = ClampMinMax(w, n->Style.MinWidth, n->Style.MaxWidth, availW);
        h = ClampMinMax(h, n->Style.MinHeight, n->Style.MaxHeight, availH);

        _intrinsicStamp[nodeIndex] = _frameStamp;
        _intrinsicAvailW[nodeIndex] = availW;
        _intrinsicAvailH[nodeIndex] = availH;
        _intrinsicW[nodeIndex] = w;
        _intrinsicH[nodeIndex] = h;
    }

    private void EnsureStackCapacity(int required)
    {
        if (required <= _stackIndices.Length) return;
        int next = _stackIndices.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _stackIndices, next);
        Array.Resize(ref _stackMain, next);
        Array.Resize(ref _stackCross, next);
    }

    private void EnsureIntrinsicCapacity(int required)
    {
        if (required <= _intrinsicStamp.Length) return;
        int next = _intrinsicStamp.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _intrinsicW, next);
        Array.Resize(ref _intrinsicH, next);
        Array.Resize(ref _intrinsicAvailW, next);
        Array.Resize(ref _intrinsicAvailH, next);
        Array.Resize(ref _intrinsicStamp, next);
    }

    private static float ResolveExplicitSize(Dimension dim, float basis, out bool isExplicit)
    {
        switch (dim.Unit)
        {
            case DimensionUnit.Pixels:
                isExplicit = true;
                return MathF.Max(0f, dim.Value);
            case DimensionUnit.Percent:
                isExplicit = true;
                return MathF.Max(0f, basis * (dim.Value * 0.01f));
            default:
                isExplicit = false;
                return 0f;
        }
    }

    private static float ResolveEdge(float value) => float.IsFinite(value) ? value : 0f;

    private static float ResolveDim(Dimension dim, float basis, float fallback) => dim.Unit switch
    {
        DimensionUnit.Pixels => dim.Value,
        DimensionUnit.Percent => basis * (dim.Value * 0.01f),
        _ => fallback,
    };

    private static float ClampMinMax(float val, Dimension minDim, Dimension maxDim, float basis)
    {
        if (minDim.Unit != DimensionUnit.Auto)
        {
            val = MathF.Max(val, ResolveDim(minDim, basis, 0f));
        }

        if (maxDim.Unit != DimensionUnit.Auto)
        {
            val = MathF.Min(val, ResolveDim(maxDim, basis, val));
        }

        return MathF.Max(0f, val);
    }
}
