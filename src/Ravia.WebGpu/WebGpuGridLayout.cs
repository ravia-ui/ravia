namespace Ravia.WebGpu;

/// <summary>
/// Zero-GC pure-C# CSS Grid layout solver invoked by <see cref="WebGpuFlexLayout"/> for
/// <see cref="StyleFlags.DisplayGrid"/> containers. Supports fixed columns (<c>1..24</c>),
/// <c>repeat(auto-fit, minmax(minPx, 1fr))</c> (<see cref="StyleFlags.GridAutoFit"/>),
/// <see cref="Style.GridColSpan"/>, <see cref="Style.GridColSpanFull"/>, <see cref="Style.GridRowSpan"/>,
/// row/column gaps, cell alignment, padding, scroll offsets, and RTL column mirroring.
/// </summary>
internal sealed unsafe class WebGpuGridLayout
{
    private struct GridPlacement
    {
        public uint NodeIndex;
        public int Col;
        public int Row;
        public int ColSpan;
        public int RowSpan;
        public float IntrinsicW;
        public float IntrinsicH;
        public float MarginL;
        public float MarginR;
        public float MarginT;
        public float MarginB;
    }

    private GridPlacement[] _placements = new GridPlacement[128];
    private uint[] _occupancy = new uint[128]; // 1 bit per column (up to 24 cols per row).
    private float[] _rowHeights = new float[128];
    private int _placeTop;
    private int _rowTop;

    /// <summary>Measures intrinsic content width and height for a CSS Grid container (0 B steady-state GC).</summary>
    public void MeasureGridIntrinsic(
        WebGpuFlexLayout owner,
        in FramePacket packet,
        ElementNode* node,
        float innerAvailW,
        float innerAvailH,
        bool isRtl,
        out float contentW,
        out float contentH)
    {
        int cols = ResolveTrackCount(in packet, node, innerAvailW, out float trackW);
        int placeStart = _placeTop;
        int rowStart = _rowTop;
        int placedCount = PlaceChildren(
            owner,
            in packet,
            node,
            cols,
            trackW,
            innerAvailH,
            isRtl,
            placeStart,
            rowStart,
            collectOverlays: false,
            overlayCount: ref _dummyOverlayCount,
            out int rowCount);

        float gapCol = node->Style.GapColumn;
        float gapRow = node->Style.GapRow;
        contentW = cols > 0 ? (cols * trackW) + (gapCol * Math.Max(0, cols - 1)) : 0f;
        contentH = ComputeRowHeights(placeStart, placedCount, rowStart, rowCount, gapRow);
        _placeTop = placeStart;
        _rowTop = rowStart;
    }

    private int _dummyOverlayCount;

    /// <summary>Lays out a CSS Grid container and all its flow + absolute children (0 B steady-state GC).</summary>
    public void LayoutGrid(
        WebGpuFlexLayout owner,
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
        bool overrideWidth,
        bool overrideHeight,
        bool isRtl,
        int scratchTop,
        ref int overlayCount)
    {
        ElementNode* node = packet.Nodes + nodeIndex;
        WebGpuFlexLayout.ResolveBoxInsets(in packet, nodeIndex, node, out float padL, out float padR, out float padT, out float padB);

        float width = WebGpuFlexLayout.ResolveExplicitSize(node->Style.Width, percentBasisW, out bool hasWidth);
        float height = WebGpuFlexLayout.ResolveExplicitSize(node->Style.Height, percentBasisH, out bool hasHeight);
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

        if (hasWidth) width = WebGpuFlexLayout.ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, percentBasisW);
        if (hasHeight) height = WebGpuFlexLayout.ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);
        float basisW = hasWidth ? width : (float.IsFinite(availW) ? availW : 0f);
        float innerAvailW = MathF.Max(0f, basisW - padL - padR);
        bool scrollY = node->Style.EffectiveOverflowY == OverflowMode.Scroll;
        float innerAvailH = scrollY
            ? float.PositiveInfinity
            : (hasHeight ? MathF.Max(0f, height - padT - padB) : (float.IsFinite(availH) ? MathF.Max(0f, availH - padT - padB) : float.PositiveInfinity));

        int cols = ResolveTrackCount(in packet, node, innerAvailW, out float trackW);
        int placeStart = _placeTop;
        int rowStart = _rowTop;
        int placedCount = PlaceChildren(
            owner,
            in packet,
            node,
            cols,
            trackW,
            innerAvailH,
            isRtl,
            placeStart,
            rowStart,
            collectOverlays: true,
            overlayCount: ref overlayCount,
            out int rowCount);

        float gapCol = node->Style.GapColumn;
        float gapRow = node->Style.GapRow;
        float gridContentH = ComputeRowHeights(placeStart, placedCount, rowStart, rowCount, gapRow);
        float gridContentW = cols > 0 ? (cols * trackW) + (gapCol * Math.Max(0, cols - 1)) : 0f;

        if (!hasWidth)
        {
            width = gridContentW + padL + padR;
        }

        if (!hasHeight)
        {
            height = gridContentH + padT + padB;
        }

        owner.ApplyAspectRatio(in packet, nodeIndex, ref width, ref height, hasWidth, hasHeight);
        width = WebGpuFlexLayout.ClampMinMax(width, node->Style.MinWidth, node->Style.MaxWidth, percentBasisW);
        height = WebGpuFlexLayout.ClampMinMax(height, node->Style.MinHeight, node->Style.MaxHeight, percentBasisH);

        packet.LayoutBoxesOut[nodeIndex] = new LayoutBox(
            originX,
            originY,
            width,
            height,
            gridContentW + padL + padR,
            gridContentH + padT + padB);

        // Recompute track width against final clamped container width.
        float finalInnerW = MathF.Max(0f, width - padL - padR);
        float finalTrackW = cols > 0 ? MathF.Max(0f, (finalInnerW - (gapCol * (cols - 1))) / cols) : 0f;

        _placeTop = placeStart + placedCount;
        _rowTop = rowStart + rowCount;

        for (int i = 0; i < placedCount; i++)
        {
            GridPlacement p = _placements[placeStart + i];
            int visualCol = isRtl ? Math.Max(0, cols - p.Col - p.ColSpan) : p.Col;
            float cellX = originX + padL + (visualCol * (finalTrackW + gapCol)) - node->ScrollOffsetX;
            float cellW = (p.ColSpan * finalTrackW) + (gapCol * Math.Max(0, p.ColSpan - 1));

            float rowY = 0f;
            for (int r = 0; r < p.Row; r++)
            {
                rowY += _rowHeights[rowStart + r] + gapRow;
            }

            float cellH = 0f;
            for (int r = p.Row; r < p.Row + p.RowSpan && r < rowCount; r++)
            {
                cellH += _rowHeights[rowStart + r];
                if (r > p.Row) cellH += gapRow;
            }

            float cellY = originY + padT + rowY - node->ScrollOffsetY;
            float availChildW = MathF.Max(0f, cellW - p.MarginL - p.MarginR);
            float availChildH = MathF.Max(0f, cellH - p.MarginT - p.MarginB);

            ElementNode* c = packet.Nodes + p.NodeIndex;
            bool hasExplicitW = c->Style.Width.Unit != DimensionUnit.Auto;
            bool hasExplicitH = c->Style.Height.Unit != DimensionUnit.Auto;
            bool stretch = node->Style.AlignItems == AlignItems.Stretch;

            float childW = stretch && !hasExplicitW ? availChildW : MathF.Min(p.IntrinsicW, availChildW);
            float childH = stretch && !hasExplicitH ? availChildH : p.IntrinsicH;
            float offsetY = node->Style.AlignItems switch
            {
                AlignItems.Center => MathF.Max(0f, (availChildH - childH) * 0.5f),
                AlignItems.FlexEnd => MathF.Max(0f, availChildH - childH),
                _ => 0f,
            };

            owner.LayoutChildNode(
                in packet,
                p.NodeIndex,
                cellX + p.MarginL,
                cellY + p.MarginT + offsetY,
                availChildW,
                stretch && !hasExplicitH ? availChildH : childH,
                percentBasisW: availChildW,
                percentBasisH: childH,
                forceWidth: !hasExplicitW,
                forceHeight: stretch && !hasExplicitH,
                isRtl,
                scratchTop,
                ref overlayCount);
        }

        owner.LayoutAbsoluteChildren(in packet, nodeIndex, node, originX, originY, width, height, isRtl, scratchTop, ref overlayCount);
        _placeTop = placeStart;
        _rowTop = rowStart;
    }

    private static int ResolveTrackCount(in FramePacket packet, ElementNode* node, float innerAvailW, out float trackW)
    {
        float gapCol = node->Style.GapColumn;
        int cols;
        if (node->Style.IsGridAutoFit)
        {
            float minPx = MathF.Max(1f, node->Style.GridAutoFitMinPx);
            int maxFitting = float.IsFinite(innerAvailW) && innerAvailW > 0f
                ? Math.Clamp((int)MathF.Floor((innerAvailW + gapCol) / (minPx + gapCol)), 1, Style.MaxGridTracks)
                : 1;

            // CSS auto-fit collapses empty trailing tracks when total item column spans < maxFitting.
            int totalSpan = 0;
            uint ch = node->FirstChildIndex;
            int guard = 0;
            while (ch != ElementNode.NoneIndex && ch < packet.NodeCount && guard++ < FrameArena.MaxNodes)
            {
                ElementNode* c = packet.Nodes + ch;
                if ((c->Style.Flags & (StyleFlags.DisplayNone | StyleFlags.OverlayPortal)) == 0 &&
                    c->Style.Position != PositionMode.Absolute)
                {
                    byte cs = c->Style.GridColSpan;
                    totalSpan += cs == Style.GridColSpanFull ? maxFitting : Math.Max(1, (int)cs);
                    if (totalSpan >= maxFitting) break;
                }

                ch = c->NextSiblingIndex;
            }

            cols = totalSpan > 0 ? Math.Clamp(Math.Min(maxFitting, totalSpan), 1, Style.MaxGridTracks) : maxFitting;
            trackW = float.IsFinite(innerAvailW) && innerAvailW > 0f
                ? MathF.Max(minPx, (innerAvailW - (gapCol * (cols - 1))) / cols)
                : minPx;
            return cols;
        }

        cols = Math.Clamp((int)node->Style.GridColumns, 1, Style.MaxGridTracks);
        trackW = float.IsFinite(innerAvailW) && innerAvailW > 0f
            ? MathF.Max(0f, (innerAvailW - (gapCol * (cols - 1))) / cols)
            : 0f;
        return cols;
    }

    private int PlaceChildren(
        WebGpuFlexLayout owner,
        in FramePacket packet,
        ElementNode* node,
        int cols,
        float trackW,
        float innerAvailH,
        bool isRtl,
        int placeStart,
        int rowStart,
        bool collectOverlays,
        ref int overlayCount,
        out int rowCount)
    {
        float gapCol = node->Style.GapColumn;
        int placed = 0;
        int cursorCol = 0;
        int cursorRow = 0;
        rowCount = 0;
        int clearedOccRows = 0;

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
                if (collectOverlays)
                {
                    owner.EnqueueOverlay(child, ref overlayCount);
                }

                child = c->NextSiblingIndex;
                continue;
            }

            if (c->Style.Position == PositionMode.Absolute)
            {
                child = c->NextSiblingIndex;
                continue;
            }

            byte rawColSpan = c->Style.GridColSpan;
            int colSpan = rawColSpan == Style.GridColSpanFull
                ? cols
                : Math.Clamp(rawColSpan == 0 ? 1 : rawColSpan, 1, cols);
            int rowSpan = Math.Clamp(c->Style.GridRowSpan == 0 ? 1 : (int)c->Style.GridRowSpan, 1, Style.MaxGridTracks);

            // Auto-placement: advance to next unoccupied slot where colSpan fits.
            while (true)
            {
                if (cursorCol + colSpan > cols)
                {
                    cursorCol = 0;
                    cursorRow++;
                }

                int neededOcc = rowStart + cursorRow + rowSpan;
                EnsureOccupancyRows(neededOcc);
                while (clearedOccRows < cursorRow + rowSpan)
                {
                    _occupancy[rowStart + clearedOccRows++] = 0u;
                }

                uint spanMask = ((1u << colSpan) - 1u) << cursorCol;
                bool blocked = false;
                for (int r = cursorRow; r < cursorRow + rowSpan; r++)
                {
                    if ((_occupancy[rowStart + r] & spanMask) != 0u)
                    {
                        blocked = true;
                        break;
                    }
                }

                if (!blocked)
                {
                    for (int r = cursorRow; r < cursorRow + rowSpan; r++)
                    {
                        _occupancy[rowStart + r] |= spanMask;
                    }

                    break;
                }

                cursorCol++;
            }

            float cellW = (colSpan * trackW) + (gapCol * Math.Max(0, colSpan - 1));
            float mL = WebGpuFlexLayout.ResolveEdge(c->Style.Margin.Left);
            float mR = WebGpuFlexLayout.ResolveEdge(c->Style.Margin.Right);
            float mT = WebGpuFlexLayout.ResolveEdge(c->Style.Margin.Top);
            float mB = WebGpuFlexLayout.ResolveEdge(c->Style.Margin.Bottom);

            // Protect our current placement & occupancy slices if the child is itself a nested Grid!
            _placeTop = placeStart + placed + 1;
            _rowTop = rowStart + Math.Max(rowCount, clearedOccRows);
            owner.MeasureChildIntrinsic(in packet, child, MathF.Max(0f, cellW - mL - mR), innerAvailH, isRtl, out float cw, out float ch);

            int pSlot = placeStart + placed;
            if (pSlot >= _placements.Length)
            {
                int next = _placements.Length * 2;
                while (next <= pSlot) next *= 2;
                Array.Resize(ref _placements, next);
            }

            _placements[pSlot] = new GridPlacement
            {
                NodeIndex = child,
                Col = cursorCol,
                Row = cursorRow,
                ColSpan = colSpan,
                RowSpan = rowSpan,
                IntrinsicW = cw,
                IntrinsicH = ch,
                MarginL = mL,
                MarginR = mR,
                MarginT = mT,
                MarginB = mB,
            };
            placed++;

            if (cursorRow + rowSpan > rowCount) rowCount = cursorRow + rowSpan;
            cursorCol += colSpan;
            child = c->NextSiblingIndex;
        }

        return placed;
    }

    private float ComputeRowHeights(int placeStart, int placedCount, int rowStart, int rowCount, float gapRow)
    {
        if (rowCount == 0) return 0f;
        EnsureRowHeightCapacity(rowStart + rowCount);
        Array.Clear(_rowHeights, rowStart, rowCount);

        // Pass 1: single-row items establish baseline row heights.
        for (int i = 0; i < placedCount; i++)
        {
            ref readonly GridPlacement p = ref _placements[placeStart + i];
            if (p.RowSpan == 1)
            {
                float h = p.IntrinsicH + p.MarginT + p.MarginB;
                if (h > _rowHeights[rowStart + p.Row]) _rowHeights[rowStart + p.Row] = h;
            }
        }

        // Pass 2: multi-row spans distribute any height deficit evenly across spanned rows.
        for (int i = 0; i < placedCount; i++)
        {
            ref readonly GridPlacement p = ref _placements[placeStart + i];
            if (p.RowSpan > 1)
            {
                float needed = p.IntrinsicH + p.MarginT + p.MarginB;
                float spanned = gapRow * (p.RowSpan - 1);
                for (int r = p.Row; r < p.Row + p.RowSpan && r < rowCount; r++)
                {
                    spanned += _rowHeights[rowStart + r];
                }

                if (needed > spanned)
                {
                    float extra = (needed - spanned) / p.RowSpan;
                    for (int r = p.Row; r < p.Row + p.RowSpan && r < rowCount; r++)
                    {
                        _rowHeights[rowStart + r] += extra;
                    }
                }
            }
        }

        float total = gapRow * Math.Max(0, rowCount - 1);
        for (int r = 0; r < rowCount; r++)
        {
            total += _rowHeights[rowStart + r];
        }

        return total;
    }

    private void EnsureOccupancyRows(int required)
    {
        if (required <= _occupancy.Length) return;
        int next = _occupancy.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _occupancy, next);
    }

    private void EnsureRowHeightCapacity(int required)
    {
        if (required <= _rowHeights.Length) return;
        int next = _rowHeights.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _rowHeights, next);
    }
}
