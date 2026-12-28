namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC pure-C# Flexbox &amp; CSS Grid layout solver for <c>Ravia.WebGpu</c> writing computed
/// <see cref="LayoutBox"/> bounds directly into <see cref="FrameArena"/>'s <see cref="FramePacket.LayoutBoxesOut"/>.
/// Supports <see cref="StyleFlags.DisplayNone"/>, CSS Grid (<see cref="WebGpuGridLayout"/>),
/// <see cref="FlexWrap"/> (<c>NoWrap</c>/<c>Wrap</c>/<c>WrapReverse</c>), <c>FlexBasis</c>/<c>FlexGrow</c>/<c>FlexShrink</c>,
/// <see cref="AspectRatioPreset"/> + <see cref="NodeExt.CustomAspectRatio"/>, unconstrained scroll axes,
/// OS-shaped text measurement (<see cref="WebGpuTextMeasure"/>), natural <c>&lt;Image&gt;</c> intrinsic dimensions,
/// RTL row mirroring, <see cref="PositionMode.Absolute"/>, and <see cref="StyleFlags.OverlayPortal"/> anchoring.
/// </summary>
public sealed unsafe partial class WebGpuFlexLayout
{
    private readonly WebGpuGridLayout _gridLayout = new();
    private uint[] _overlayQueue = new uint[256];
    private uint[] _stackIndices = new uint[512];
    private float[] _stackMain = new float[512];
    private float[] _stackCross = new float[512];
    private float[] _stackMarginMain = new float[512];
    private float[] _stackMarginCross = new float[512];
    private int[] _lineStarts = new int[64];
    private int[] _lineCounts = new int[64];
    private float[] _lineCross = new float[64];
    private float[] _lineUsedMain = new float[64];
    private float[] _lineTotalGrow = new float[64];
    private float[] _intrinsicW = new float[512];
    private float[] _intrinsicH = new float[512];
    private float[] _intrinsicAvailW = new float[512];
    private float[] _intrinsicAvailH = new float[512];
    private uint[] _intrinsicStamp = new uint[512];
    private uint _frameStamp;

    private WebGpuGlyphCache? _activeGlyphs;
    private WebGpuTextMeasure? _activeTextMeasure;
    private WebGpuImageTable? _activeImages;
    private uint _activeFrame;

    /// <summary>
    /// Computes layout for every active node in <paramref name="arena"/> and writes global logical
    /// <see cref="LayoutBox"/> coordinates into <c>packet.LayoutBoxesOut</c> (0 B steady-state GC).
    /// </summary>
    public void ComputeLayout(FrameArena arena) =>
        ComputeLayout(arena, glyphs: null, textMeasure: null, images: null, currentFrame: 0u);

    /// <summary>
    /// Computes layout using real OS-shaped text metrics (<paramref name="textMeasure"/>) and
    /// resident natural <c>&lt;Image&gt;</c> dimensions (<paramref name="images"/>) (0 B steady-state GC).
    /// </summary>
    public void ComputeLayout(
        FrameArena arena,
        WebGpuGlyphCache? glyphs,
        WebGpuTextMeasure? textMeasure,
        WebGpuImageTable? images,
        uint currentFrame)
    {
        ArgumentNullException.ThrowIfNull(arena);
        FramePacket packet = arena.BuildPacket();
        if (packet.NodeCount == 0 || packet.RootNodeIndex == ElementNode.NoneIndex || packet.RootNodeIndex >= packet.NodeCount)
        {
            return;
        }

        _activeGlyphs = glyphs;
        _activeTextMeasure = textMeasure;
        _activeImages = images;
        _activeFrame = currentFrame;

        EnsureIntrinsicCapacity((int)packet.NodeCount);
        _frameStamp++;
        if (_frameStamp == 0)
        {
            Array.Clear(_intrinsicStamp);
            _frameStamp = 1;
        }

        for (uint i = 0; i < packet.NodeCount; i++)
        {
            packet.LayoutBoxesOut[i] = default;
        }

        bool rootRtl = (packet.FrameFlags & FramePacketFlags.DefaultRtl) != 0;
        int overlayCount = 0;
        LayoutNode(
            in packet,
            packet.RootNodeIndex,
            originX: 0f,
            originY: 0f,
            availW: packet.LogicalWidth,
            availH: packet.LogicalHeight,
            percentBasisW: packet.LogicalWidth,
            percentBasisH: packet.LogicalHeight,
            isRoot: true,
            forceWidth: false,
            forceHeight: false,
            ambientRtl: rootRtl,
            scratchTop: 0,
            lineTop: 0,
            ref overlayCount);

        for (int i = 0; i < overlayCount; i++)
        {
            LayoutOverlay(in packet, _overlayQueue[i], rootRtl, ref overlayCount);
        }
    }

    internal void EnqueueOverlay(uint nodeIndex, ref int overlayCount)
    {
        if (overlayCount == _overlayQueue.Length)
        {
            Array.Resize(ref _overlayQueue, _overlayQueue.Length * 2);
        }

        _overlayQueue[overlayCount++] = nodeIndex;
    }

    internal void LayoutChildNode(
        in FramePacket packet,
        uint nodeIndex,
        float originX,
        float originY,
        float availW,
        float availH,
        float percentBasisW,
        float percentBasisH,
        bool forceWidth,
        bool forceHeight,
        bool ambientRtl,
        int scratchTop,
        ref int overlayCount) =>
        LayoutNode(in packet, nodeIndex, originX, originY, availW, availH, percentBasisW, percentBasisH, isRoot: false, forceWidth, forceHeight, ambientRtl, scratchTop, lineTop: _activeLineTop, ref overlayCount);

    private int _activeLineTop;

    internal void MeasureChildIntrinsic(in FramePacket packet, uint nodeIndex, float availW, float availH, bool ambientRtl, out float w, out float h) =>
        MeasureIntrinsic(in packet, nodeIndex, availW, availH, ambientRtl, out w, out h);

    // availW/availH are usually the size the parent already resolved for this node, so percentages must use the
    // parent's content size (percentBasisW/percentBasisH) or they would be applied twice.
    private void LayoutNode(
        in FramePacket packet,
        uint nodeIndex,
        float originX,
        float originY,
        float availW,
        float availH,
        float percentBasisW,
        float percentBasisH,
        bool isRoot,
        bool forceWidth,
        bool forceHeight,
        bool ambientRtl,
        int scratchTop,
        int lineTop,
        ref int overlayCount,
        bool overrideWidth = false,
        bool overrideHeight = false)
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

        bool isRtl = ResolveContainerRtl(in packet, nodeIndex, ambientRtl);

        if (node->Style.IsGrid)
        {
            int prevLineTop = _activeLineTop;
            _activeLineTop = lineTop;
            _gridLayout.LayoutGrid(this, in packet, nodeIndex, originX, originY, availW, availH, percentBasisW, percentBasisH, isRoot, forceWidth, forceHeight, overrideWidth, overrideHeight, isRtl, scratchTop, ref overlayCount);
            _activeLineTop = prevLineTop;
            return;
        }

        ResolveBoxInsets(in packet, nodeIndex, node, out float padL, out float padR, out float padT, out float padB);

        float width = ResolveExplicitSize(node->Style.Width, percentBasisW, out bool hasWidth);
        float height = ResolveExplicitSize(node->Style.Height, percentBasisH, out bool hasHeight);

        if (float.IsFinite(availW) && (overrideWidth || ((forceWidth || isRoot) && !hasWidth)))
        {
            width = availW;
            hasWidth = true;
        }

        if (float.IsFinite(availH) && (overrideHeight || ((forceHeight || isRoot) && !hasHeight)))
        {
            height = availH;
            hasHeight = true;
        }

        // Limits come first: text wraps in, and an aspect ratio follows, the limited size.
        if (hasWidth) width = ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, percentBasisW);
        if (hasHeight) height = ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);

        if (node->Kind is ElementKind.Text or ElementKind.RichText)
        {
            float measureAvailW = hasWidth ? width : availW;
            MeasureLeafText(in packet, nodeIndex, measureAvailW, isRtl, out float estW, out float estH);
            if (!hasWidth) width = estW;
            if (!hasHeight) height = estH;
            width = ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, percentBasisW);
            height = ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);
            packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(originX, originY, width, height, estW, estH);
            return;
        }

        if (node->Kind is ElementKind.Image or ElementKind.Icon)
        {
            ResolveMediaLeafSize(in packet, nodeIndex, availW, availH, ref width, ref height, ref hasWidth, ref hasHeight);
            width = ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, percentBasisW);
            height = ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);
            packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(originX, originY, width, height, width, height);
            return;
        }

        ApplyAspectRatio(in packet, nodeIndex, ref width, ref height, hasWidth, hasHeight);
        if (hasWidth && !hasHeight && TryGetAspectRatio(in packet, nodeIndex, out float arW) && arW > 0f) hasHeight = true;
        else if (!hasWidth && hasHeight && TryGetAspectRatio(in packet, nodeIndex, out float arH) && arH > 0f) hasWidth = true;

        bool isRow = node->Style.Direction is FlexDirection.Row or FlexDirection.RowReverse;
        float mainGap = isRow ? node->Style.GapColumn : node->Style.GapRow;
        float crossGap = isRow ? node->Style.GapRow : node->Style.GapColumn;
        bool scrollX = node->Style.EffectiveOverflowX == OverflowMode.Scroll;
        bool scrollY = node->Style.EffectiveOverflowY == OverflowMode.Scroll;

        // A size from the aspect ratio has limits too, and children take percentages of the limited size.
        if (hasWidth) width = ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, percentBasisW);
        if (hasHeight) height = ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);

        float innerAvailW = MathF.Max(0f, (hasWidth ? width : (float.IsFinite(availW) ? availW : 0f)) - padL - padR);
        float innerAvailH = MathF.Max(0f, (hasHeight ? height : (float.IsFinite(availH) ? availH : 0f)) - padT - padB);

        if (!hasWidth && !float.IsFinite(availW)) innerAvailW = float.PositiveInfinity;
        if (!hasHeight && !float.IsFinite(availH)) innerAvailH = float.PositiveInfinity;

        int frameStart = scratchTop;
        int flowCount = 0;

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
                EnqueueOverlay(child, ref overlayCount);
                child = c->NextSiblingIndex;
                continue;
            }

            if (c->Style.Position == PositionMode.Absolute)
            {
                child = c->NextSiblingIndex;
                continue;
            }

            MeasureIntrinsic(in packet, child, innerAvailW, innerAvailH, isRtl, out float cw, out float ch);
            float mainBasisLimit = isRow ? innerAvailW : innerAvailH;
            float mainSize = isRow ? cw : ch;
            if ((c->Style.Flags & StyleFlags.GridItemSpan) == 0 && c->Style.FlexBasis.Unit != DimensionUnit.Auto)
            {
                float basisVal = ResolveExplicitSize(c->Style.FlexBasis, mainBasisLimit, out bool hasBasis);
                if (hasBasis) mainSize = LimitFlexBasis(c, basisVal, isRow, mainBasisLimit);
            }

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
            _stackMarginMain[slot] = marginMain;
            _stackMarginCross[slot] = marginCross;
            flowCount++;
            child = c->NextSiblingIndex;
        }

        int childScratchTop = frameStart + flowCount;
        bool wrapEnabled = node->Style.FlexWrap is FlexWrap.Wrap or FlexWrap.WrapReverse;
        float wrapMainLimit = isRow ? innerAvailW : innerAvailH;
        int lineCount = PartitionFlexLines(in packet, frameStart, flowCount, lineTop, mainGap, wrapEnabled, wrapMainLimit, out float maxLineMain, out float totalLinesCross);
        int childLineTop = lineTop + lineCount;

        float totalCrossGaps = lineCount > 1 ? crossGap * (lineCount - 1) : 0f;
        float contentW = isRow ? maxLineMain : totalLinesCross + totalCrossGaps;
        float contentH = isRow ? totalLinesCross + totalCrossGaps : maxLineMain;

        if (!hasWidth)
        {
            width = contentW + padL + padR;
        }

        if (!hasHeight)
        {
            height = contentH + padT + padB;
        }

        ApplyAspectRatio(in packet, nodeIndex, ref width, ref height, hasWidth, hasHeight);
        width = ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, percentBasisW);
        height = ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);

        packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(
            originX,
            originY,
            width,
            height,
            contentW + padL + padR,
            contentH + padT + padB);

        float finalInnerW = MathF.Max(0f, width - padL - padR);
        float finalInnerH = MathF.Max(0f, height - padT - padB);
        float finalMain = isRow ? finalInnerW : finalInnerH;
        float finalCross = isRow ? finalInnerH : finalInnerW;

        bool reverseMain = node->Style.Direction is FlexDirection.RowReverse or FlexDirection.ColumnReverse;
        if (isRow && isRtl) reverseMain = !reverseMain;
        bool wrapReverse = node->Style.FlexWrap == FlexWrap.WrapReverse;

        float cursorCross = 0f;
        for (int lineIdx = 0; lineIdx < lineCount; lineIdx++)
        {
            int li = lineTop + (wrapReverse ? (lineCount - 1 - lineIdx) : lineIdx);
            int lineStart = _lineStarts[li];
            int count = _lineCounts[li];
            float lineCrossSize = lineCount == 1 ? finalCross : _lineCross[li];
            float lineGaps = count > 1 ? mainGap * (count - 1) : 0f;
            float usedMain = _lineUsedMain[li] + lineGaps;
            float freeMain = finalMain - usedMain;

            bool distributedGrow = false;
            bool distributedShrink = false;
            if (freeMain > 0f && _lineTotalGrow[li] > 0f)
            {
                float totalGrow = _lineTotalGrow[li];
                for (int i = 0; i < count; i++)
                {
                    int slot = lineStart + i;
                    float grow = packet.Nodes[_stackIndices[slot]].Style.FlexGrow;
                    if (grow > 0f)
                    {
                        _stackMain[slot] += freeMain * (grow / totalGrow);
                    }
                }

                distributedGrow = true;
                freeMain = 0f;
            }
            else if (freeMain < 0f && !wrapEnabled && !((isRow && scrollX) || (!isRow && scrollY)))
            {
                float deficit = -freeMain;
                float totalShrinkWeight = 0f;
                for (int i = 0; i < count; i++)
                {
                    int slot = lineStart + i;
                    ElementNode* c = packet.Nodes + _stackIndices[slot];
                    float shrink = c->Style.FlexShrink;
                    float minDim = ComputeFlexShrinkMinDim(c, isRow, finalMain, _stackMain[slot]);
                    if (shrink > 0f && _stackMain[slot] > minDim)
                    {
                        totalShrinkWeight += shrink * _stackMain[slot];
                    }
                }

                if (totalShrinkWeight > 0f)
                {
                    for (int i = 0; i < count; i++)
                    {
                        int slot = lineStart + i;
                        ElementNode* c = packet.Nodes + _stackIndices[slot];
                        float shrink = c->Style.FlexShrink;
                        float minDim = ComputeFlexShrinkMinDim(c, isRow, finalMain, _stackMain[slot]);
                        if (shrink > 0f && _stackMain[slot] > minDim)
                        {
                            float delta = deficit * ((shrink * _stackMain[slot]) / totalShrinkWeight);
                            float newMain = MathF.Max(minDim, _stackMain[slot] - delta);
                            _stackMain[slot] = newMain;

                            // Re-measure cross-axis height when a horizontal row child shrinks (e.g., wrapped titles/buttons).
                            if (isRow && c->Style.Height.Unit == DimensionUnit.Auto)
                            {
                                MeasureIntrinsic(in packet, _stackIndices[slot], newMain, finalCross, isRtl, out _, out float newCrossH, widthIsFinal: true);
                                _stackCross[slot] = newCrossH;
                                float crossWithMargin = newCrossH + _stackMarginCross[slot];
                                if (crossWithMargin > lineCrossSize)
                                {
                                    lineCrossSize = crossWithMargin;
                                }
                            }
                        }
                    }

                    distributedShrink = true;
                    if (isRow && !hasHeight && lineCount == 1 && lineCrossSize + padT + padB > height)
                    {
                        height = ClampMinMax(lineCrossSize + padT + padB, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);
                        finalInnerH = MathF.Max(0f, height - padT - padB);
                        finalCross = finalInnerH;
                        packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(
                            originX,
                            originY,
                            width,
                            height,
                            contentW + padL + padR,
                            height);
                    }
                }

                freeMain = 0f;
            }
            else if (freeMain < 0f)
            {
                freeMain = 0f;
            }

            float cursorMain = reverseMain ? freeMain : 0f;
            float extraBetween = 0f;
            switch (node->Style.JustifyContent)
            {
                case JustifyContent.FlexEnd:
                    cursorMain = reverseMain ? 0f : freeMain;
                    break;
                case JustifyContent.Center:
                    cursorMain = freeMain * 0.5f;
                    break;
                case JustifyContent.SpaceBetween:
                    cursorMain = count > 1 ? 0f : (reverseMain ? freeMain : 0f);
                    extraBetween = count > 1 ? freeMain / (count - 1) : 0f;
                    break;
                case JustifyContent.SpaceAround:
                    if (count > 0)
                    {
                        extraBetween = freeMain / count;
                        cursorMain = extraBetween * 0.5f;
                    }

                    break;
                case JustifyContent.SpaceEvenly:
                    extraBetween = freeMain / (count + 1);
                    cursorMain = extraBetween;
                    break;
            }

            for (int idx = 0; idx < count; idx++)
            {
                int i = reverseMain ? (count - 1 - idx) : idx;
                int slot = lineStart + i;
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
                    cCross = MathF.Max(0f, lineCrossSize - (isRow ? (mT + mB) : (mL + mR)));
                }

                float crossOffset = node->Style.AlignItems switch
                {
                    AlignItems.Center => MathF.Max(0f, (lineCrossSize - cCross) * 0.5f),
                    AlignItems.FlexEnd => MathF.Max(0f, lineCrossSize - cCross),
                    _ => 0f,
                };

                float cx = isRow
                    ? originX + padL + cursorMain + mL - node->ScrollOffsetX
                    : originX + padL + cursorCross + crossOffset + mL - node->ScrollOffsetX;
                float cy = isRow
                    ? originY + padT + cursorCross + crossOffset + mT - node->ScrollOffsetY
                    : originY + padT + cursorMain + mT - node->ScrollOffsetY;
                float cw = isRow ? cMain : cCross;
                float ch = isRow ? cCross : cMain;

                bool hasFlexBasis = (c->Style.Flags & StyleFlags.GridItemSpan) == 0 && c->Style.FlexBasis.Unit != DimensionUnit.Auto;
                bool overrideMain = (distributedGrow && c->Style.FlexGrow > 0f) ||
                                    (distributedShrink && c->Style.FlexShrink > 0f) ||
                                    hasFlexBasis;
                bool forceChildW = isRow ? overrideMain : stretchedCross;
                bool forceChildH = isRow ? stretchedCross : overrideMain;
                bool overrideChildW = isRow && overrideMain;
                bool overrideChildH = !isRow && overrideMain;

                LayoutNode(in packet, cIdx, cx, cy, cw, ch, innerAvailW, innerAvailH, isRoot: false, forceChildW, forceChildH, isRtl, childScratchTop, childLineTop, ref overlayCount, overrideChildW, overrideChildH);
                float actualMain = cMain;
                if (overrideMain)
                {
                    // A minimum can make the item larger than its share. The next item must not overlap it.
                    actualMain = MathF.Max(actualMain, isRow ? packet.LayoutBoxesOut[cIdx].Width : packet.LayoutBoxesOut[cIdx].Height);
                }

                if (!isRow && !overrideChildH && c->Style.Height.Unit == DimensionUnit.Auto)
                {
                    float laidOutH = packet.LayoutBoxesOut[cIdx].Height;
                    if (laidOutH > actualMain)
                    {
                        actualMain = laidOutH;
                    }
                }
                else if (isRow && !hasHeight && c->Style.Height.Unit == DimensionUnit.Auto)
                {
                    float laidOutCross = packet.LayoutBoxesOut[cIdx].Height + mT + mB;
                    if (laidOutCross > lineCrossSize)
                    {
                        lineCrossSize = laidOutCross;
                    }
                }

                cursorMain += actualMain + (isRow ? mL + mR : mT + mB) + mainGap + extraBetween;
            }

            if (!isRow && !hasHeight && count > 0)
            {
                float actualTotalH = MathF.Max(0f, cursorMain - mainGap - extraBetween) + padT + padB;
                if (actualTotalH > height)
                {
                    height = ClampMinMax(actualTotalH, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);
                    packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(
                        originX,
                        originY,
                        width,
                        height,
                        contentW + padL + padR,
                        actualTotalH);
                }
            }
            else if (isRow && !hasHeight && count > 0)
            {
                float actualTotalH = cursorCross + lineCrossSize + padT + padB;
                if (actualTotalH > height)
                {
                    height = ClampMinMax(actualTotalH, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);
                    packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(
                        originX,
                        originY,
                        width,
                        height,
                        contentW + padL + padR,
                        actualTotalH);
                }
            }

            cursorCross += lineCrossSize + crossGap;
        }

        int prevActiveLine = _activeLineTop;
        _activeLineTop = childLineTop;
        LayoutAbsoluteChildren(in packet, nodeIndex, node, originX, originY, width, height, isRtl, childScratchTop, ref overlayCount);
        _activeLineTop = prevActiveLine;
    }

    internal static void ResolveBorderInsets(
        in FramePacket packet,
        uint nodeIndex,
        ElementNode* node,
        out float borderL,
        out float borderR,
        out float borderT,
        out float borderB)
    {
        if (packet.NodeLayoutExts != null && nodeIndex < packet.NodeCount)
        {
            packet.NodeLayoutExts[nodeIndex].ResolveBorderWidths(
                node->Style.BorderWidth,
                out borderT,
                out borderR,
                out borderB,
                out borderL);
            return;
        }

        float bw = float.IsFinite(node->Style.BorderWidth) && node->Style.BorderWidth > 0f ? node->Style.BorderWidth : 0f;
        borderL = bw;
        borderR = bw;
        borderT = bw;
        borderB = bw;
    }

    internal static void ResolveBoxInsets(
        in FramePacket packet,
        uint nodeIndex,
        ElementNode* node,
        out float insetL,
        out float insetR,
        out float insetT,
        out float insetB)
    {
        ResolveBorderInsets(in packet, nodeIndex, node, out float bL, out float bR, out float bT, out float bB);
        insetL = ResolveEdge(node->Style.Padding.Left) + bL;
        insetR = ResolveEdge(node->Style.Padding.Right) + bR;
        insetT = ResolveEdge(node->Style.Padding.Top) + bT;
        insetB = ResolveEdge(node->Style.Padding.Bottom) + bB;
    }

    internal void LayoutAbsoluteChildren(
        in FramePacket packet,
        uint parentIndex,
        ElementNode* node,
        float originX,
        float originY,
        float width,
        float height,
        bool isRtl,
        int childScratchTop,
        ref int overlayCount)
    {
        ResolveBorderInsets(in packet, parentIndex, node, out float bL, out float bR, out float bT, out float bB);
        float padBoxX = originX + bL;
        float padBoxY = originY + bT;
        float padBoxW = MathF.Max(0f, width - bL - bR);
        float padBoxH = MathF.Max(0f, height - bT - bB);
        float scrollX = float.IsFinite(node->ScrollOffsetX) ? node->ScrollOffsetX : 0f;
        float scrollY = float.IsFinite(node->ScrollOffsetY) ? node->ScrollOffsetY : 0f;
        uint child = node->FirstChildIndex;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < packet.NodeCount && guard++ < FrameArena.MaxNodes)
        {
            ElementNode* c = packet.Nodes + child;
            if ((c->Style.Flags & (StyleFlags.DisplayNone | StyleFlags.OverlayPortal)) == 0 &&
                c->Style.Position == PositionMode.Absolute)
            {
                MeasureIntrinsic(in packet, child, padBoxW, padBoxH, isRtl, out float aw, out float ah);
                float ax = (float.IsFinite(c->Style.Inset.Left)
                    ? padBoxX + c->Style.Inset.Left
                    : (float.IsFinite(c->Style.Inset.Right) ? padBoxX + padBoxW - c->Style.Inset.Right - aw : padBoxX)) - scrollX;
                float ay = (float.IsFinite(c->Style.Inset.Top)
                    ? padBoxY + c->Style.Inset.Top
                    : (float.IsFinite(c->Style.Inset.Bottom) ? padBoxY + padBoxH - c->Style.Inset.Bottom - ah : padBoxY)) - scrollY;
                LayoutNode(in packet, child, ax, ay, aw, ah, padBoxW, padBoxH, isRoot: false, forceWidth: false, forceHeight: false, isRtl, childScratchTop, _activeLineTop, ref overlayCount);
            }

            child = c->NextSiblingIndex;
        }
    }

    private void LayoutOverlay(in FramePacket packet, uint overlayIdx, bool rootRtl, ref int overlayCount)
    {
        if (overlayIdx >= packet.NodeCount) return;

        ElementNode* ov = packet.Nodes + overlayIdx;
        MeasureIntrinsic(in packet, overlayIdx, packet.LogicalWidth, packet.LogicalHeight, rootRtl, out float ow, out float oh);
        float ox;
        float oy;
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
            case OverlayPlacement.ViewportBottom:
                ox = (packet.LogicalWidth - ow) * 0.5f;
                oy = packet.LogicalHeight - oh - offset;
                break;
            case OverlayPlacement.ViewportPoint:
                ox = ResolveEdge(ov->Style.Inset.Left);
                oy = ResolveEdge(ov->Style.Inset.Top);
                break;
            default:
                ox = anchor.X;
                oy = anchor.Y + anchor.Height + offset;
                break;
        }

        ox = Math.Clamp(ox, 0f, MathF.Max(0f, packet.LogicalWidth - ow));
        oy = Math.Clamp(oy, 0f, MathF.Max(0f, packet.LogicalHeight - oh));
        LayoutNode(in packet, overlayIdx, ox, oy, ow, oh, packet.LogicalWidth, packet.LogicalHeight, isRoot: false, forceWidth: false, forceHeight: false, rootRtl, scratchTop: 0, lineTop: 0, ref overlayCount);
    }

    // An item that does not grow is at least as large as its minimum. The basis of an item that grows decides its share of
    // the space, and a maximum must not change how items shrink, so both stay as they are here.
    private static float LimitFlexBasis(ElementNode* c, float basis, bool isRow, float available)
    {
        Dimension minimum = isRow ? c->Style.MinWidth : c->Style.MinHeight;
        return c->Style.FlexGrow > 0f || minimum.Unit == DimensionUnit.Auto ? basis : MathF.Max(basis, ResolveDim(minimum, available, 0f));
    }

    private static float ComputeFlexShrinkMinDim(ElementNode* c, bool isRow, float finalMain, float currentMain)
    {
        if (isRow)
        {
            return ResolveDim(c->Style.MinWidth, finalMain, 0f);
        }

        if (c->Style.MinHeight.Unit != DimensionUnit.Auto)
        {
            return ResolveDim(c->Style.MinHeight, finalMain, 0f);
        }

        // CSS Flexbox §4.5 automatic minimum height: non-overflow-clipped items with content
        // (grids, text, images, or child subtrees) never crush smaller than their intrinsic height
        // and overlap subsequent column siblings.
        bool hasContent = c->FirstChildIndex != ElementNode.NoneIndex ||
                          c->Kind is ElementKind.Text or ElementKind.RichText or ElementKind.Image or ElementKind.Icon;
        if (hasContent && c->Style.EffectiveOverflowY == OverflowMode.Visible)
        {
            return currentMain;
        }

        return 0f;
    }
}
