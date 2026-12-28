namespace Ravia.WebGpu;

public sealed unsafe partial class WebGpuFlexLayout
{
    // widthIsFinal: availW is the width the node gets after shrinking. It must not be resolved again, or cached as a
    // normal measurement.
    private void MeasureIntrinsic(in FramePacket packet, uint nodeIndex, float availW, float availH, bool ambientRtl, out float w, out float h, bool widthIsFinal = false)
    {
        if (!widthIsFinal &&
            _intrinsicStamp[nodeIndex] == _frameStamp &&
            (_intrinsicAvailW[nodeIndex] == availW || MathF.Abs(_intrinsicAvailW[nodeIndex] - availW) < 0.01f) &&
            (_intrinsicAvailH[nodeIndex] == availH || MathF.Abs(_intrinsicAvailH[nodeIndex] - availH) < 0.01f))
        {
            w = _intrinsicW[nodeIndex];
            h = _intrinsicH[nodeIndex];
            return;
        }

        ElementNode* n = packet.Nodes + nodeIndex;
        bool isRtl = ResolveContainerRtl(in packet, nodeIndex, ambientRtl);
        w = ResolveExplicitSize(n->Style.Width, availW, out bool hasW);
        h = ResolveExplicitSize(n->Style.Height, availH, out bool hasH);
        if (widthIsFinal)
        {
            w = availW;
            hasW = true;
        }

        // Limits come first: text wraps in, and an aspect ratio follows, the limited size.
        if (hasW && !widthIsFinal) w = ClampMinMax(w, n->Style.MinWidth, n->Style.MaxWidth, availW);
        if (hasH) h = ClampMinMax(h, n->Style.MinHeight, n->Style.MaxHeight, availH);

        if (n->Kind is ElementKind.Text or ElementKind.RichText)
        {
            MeasureLeafText(in packet, nodeIndex, hasW ? w : availW, isRtl, out float tw, out float th);
            if (!hasW) w = tw;
            if (!hasH) h = th;
        }
        else if (n->Kind is ElementKind.Image or ElementKind.Icon)
        {
            ResolveMediaLeafSize(in packet, nodeIndex, availW, availH, ref w, ref h, ref hasW, ref hasH);
        }
        else if (n->Style.IsGrid && (!hasW || !hasH))
        {
            ResolveBoxInsets(in packet, nodeIndex, n, out float insL, out float insR, out float insT, out float insB);
            float padW = insL + insR;
            float padH = insT + insB;
            float innerW = hasW ? MathF.Max(0f, w - padW) : (float.IsFinite(availW) ? MathF.Max(0f, availW - padW) : 0f);
            float innerH = hasH ? MathF.Max(0f, h - padH) : (float.IsFinite(availH) ? MathF.Max(0f, availH - padH) : float.PositiveInfinity);
            _gridLayout.MeasureGridIntrinsic(this, in packet, n, innerW, innerH, isRtl, out float gw, out float gh);
            if (!hasW) w = gw + padW;
            if (!hasH) h = gh + padH;
        }
        else if (!hasW || !hasH)
        {
            ApplyAspectRatio(in packet, nodeIndex, ref w, ref h, hasW, hasH);
            if (TryGetAspectRatio(in packet, nodeIndex, out float preAr) && preAr > 0f && (hasW ^ hasH))
            {
                hasW = true;
                hasH = true;
            }
            else
            {
                ResolveBoxInsets(in packet, nodeIndex, n, out float insL, out float insR, out float insT, out float insB);
                float padW = insL + insR;
                float padH = insT + insB;
                bool isRow = n->Style.Direction is FlexDirection.Row or FlexDirection.RowReverse;
                float mainGap = isRow ? n->Style.GapColumn : n->Style.GapRow;
                float crossGap = isRow ? n->Style.GapRow : n->Style.GapColumn;
                bool wrap = n->Style.FlexWrap is FlexWrap.Wrap or FlexWrap.WrapReverse;

                float childAvailW = hasW ? MathF.Max(0f, w - padW) : (float.IsFinite(availW) ? MathF.Max(0f, availW - padW) : float.PositiveInfinity);
                float childAvailH = hasH ? MathF.Max(0f, h - padH) : (float.IsFinite(availH) ? MathF.Max(0f, availH - padH) : float.PositiveInfinity);
                float mainLimit = isRow ? childAvailW : childAvailH;

                float curLineMain = 0f;
                float curLineCross = 0f;
                int curLineItems = 0;
                float maxMain = 0f;
                float totalCross = 0f;
                int lines = 0;

                uint c = n->FirstChildIndex;
                int guard = 0;
                while (c != ElementNode.NoneIndex && c < packet.NodeCount && guard++ < FrameArena.MaxNodes)
                {
                    ElementNode* cn = packet.Nodes + c;
                    if ((cn->Style.Flags & (StyleFlags.DisplayNone | StyleFlags.OverlayPortal)) == 0 &&
                        cn->Style.Position != PositionMode.Absolute)
                    {
                        MeasureIntrinsic(in packet, c, childAvailW, childAvailH, isRtl, out float cw, out float ch);
                        float mMain = isRow
                            ? ResolveEdge(cn->Style.Margin.Left) + ResolveEdge(cn->Style.Margin.Right)
                            : ResolveEdge(cn->Style.Margin.Top) + ResolveEdge(cn->Style.Margin.Bottom);
                        float mCross = isRow
                            ? ResolveEdge(cn->Style.Margin.Top) + ResolveEdge(cn->Style.Margin.Bottom)
                            : ResolveEdge(cn->Style.Margin.Left) + ResolveEdge(cn->Style.Margin.Right);
                        float childMain = isRow ? cw : ch;
                        if ((cn->Style.Flags & StyleFlags.GridItemSpan) == 0 && cn->Style.FlexBasis.Unit != DimensionUnit.Auto)
                        {
                            float basisVal = ResolveExplicitSize(cn->Style.FlexBasis, mainLimit, out bool hasBasis);
                            if (hasBasis) childMain = LimitFlexBasis(cn, basisVal, isRow, mainLimit);
                        }

                        float itemMain = childMain + mMain;
                        float itemCross = (isRow ? ch : cw) + mCross;

                        if (wrap && curLineItems > 0 && float.IsFinite(mainLimit) && curLineMain + mainGap + itemMain > mainLimit)
                        {
                            if (curLineMain > maxMain) maxMain = curLineMain;
                            totalCross += curLineCross;
                            lines++;
                            curLineMain = itemMain;
                            curLineCross = itemCross;
                            curLineItems = 1;
                        }
                        else
                        {
                            if (curLineItems > 0) curLineMain += mainGap;
                            curLineMain += itemMain;
                            if (itemCross > curLineCross) curLineCross = itemCross;
                            curLineItems++;
                        }
                    }

                    c = cn->NextSiblingIndex;
                }

                if (curLineItems > 0)
                {
                    if (curLineMain > maxMain) maxMain = curLineMain;
                    totalCross += curLineCross;
                    lines++;
                }

                if (lines > 1) totalCross += crossGap * (lines - 1);
                float canvasFallbackW = n->Kind == ElementKind.Canvas && float.IsFinite(availW) ? availW : 0f;
                if (!hasW) w = MathF.Max(padW + (isRow ? maxMain : totalCross), canvasFallbackW);
                if (!hasH) h = MathF.Max(padH + (isRow ? totalCross : maxMain), n->Kind is ElementKind.Canvas or ElementKind.Video ? 200f : 0f);
            }
        }

        ApplyAspectRatio(in packet, nodeIndex, ref w, ref h, hasW, hasH);
        if (!widthIsFinal) w = ClampMinMax(w, n->Style.MinWidth, n->Style.MaxWidth, availW);
        h = ClampMinMax(h, n->Style.MinHeight, n->Style.MaxHeight, availH);
        if (widthIsFinal)
        {
            return;
        }

        _intrinsicStamp[nodeIndex] = _frameStamp;
        _intrinsicAvailW[nodeIndex] = availW;
        _intrinsicAvailH[nodeIndex] = availH;
        _intrinsicW[nodeIndex] = w;
        _intrinsicH[nodeIndex] = h;
    }

    private void MeasureLeafText(in FramePacket packet, uint nodeIndex, float availW, bool ambientRtl, out float w, out float h)
    {
        if (_activeTextMeasure is not null && _activeGlyphs is not null)
        {
            _activeTextMeasure.MeasureNode(in packet, nodeIndex, availW, _activeFrame, ambientRtl, out w, out h);
            return;
        }

        ElementNode* node = packet.Nodes + nodeIndex;
        float fontSize = node->Style.FontSize > 0f ? node->Style.FontSize : 14f;
        float lineHeight = node->Style.LineHeight > 0f ? node->Style.LineHeight : fontSize * 1.35f;
        float rawW = MathF.Max(8f, node->TextUtf8Length * fontSize * 0.56f);
        w = float.IsFinite(availW) ? MathF.Min(availW, rawW) : rawW;
        h = lineHeight;
    }

    private void ResolveMediaLeafSize(
        in FramePacket packet,
        uint nodeIndex,
        float availW,
        float availH,
        ref float w,
        ref float h,
        ref bool hasW,
        ref bool hasH)
    {
        ElementNode* n = packet.Nodes + nodeIndex;
        if (n->Kind == ElementKind.Icon)
        {
            if (!hasW) { w = 24f; hasW = true; }
            if (!hasH) { h = 24f; hasH = true; }
            return;
        }

        // Apply explicit Style.AspectRatio or NodeExt.CustomAspectRatio (e.g. ThumbHash) only when at least one axis is explicit.
        if ((hasW || hasH) && TryGetAspectRatio(in packet, nodeIndex, out float explicitAr) && explicitAr > 0f)
        {
            if (hasW && !hasH) { h = w / explicitAr; hasH = true; }
            else if (!hasW && hasH) { w = h * explicitAr; hasW = true; }
            return;
        }

        // Resolve natural dimensions from WebGpuImageTable once loaded (scaling uniformly when both axes are Auto).
        if (_activeImages is not null &&
            _activeImages.TryGetNaturalSize(n->ImageHandle, out uint natW, out uint natH) &&
            natW > 0 && natH > 0)
        {
            float dpi = packet.DpiScale > 0f && float.IsFinite(packet.DpiScale) ? packet.DpiScale : 1f;
            float natLogicalW = natW / dpi;
            float natLogicalH = natH / dpi;
            float natAr = natW / (float)natH;
            if (hasW && !hasH)
            {
                h = w / natAr;
                hasH = true;
            }
            else if (!hasW && hasH)
            {
                w = h * natAr;
                hasW = true;
            }
            else if (!hasW && !hasH)
            {
                float scale = 1f;
                if (float.IsFinite(availW) && natLogicalW > availW)
                {
                    scale = MathF.Min(scale, availW / natLogicalW);
                }

                if (float.IsFinite(availH) && natLogicalH > availH)
                {
                    scale = MathF.Min(scale, availH / natLogicalH);
                }

                w = natLogicalW * scale;
                h = natLogicalH * scale;
                hasW = true;
                hasH = true;
            }
        }
    }

    internal void ApplyAspectRatio(in FramePacket packet, uint nodeIndex, ref float width, ref float height, bool hasWidth, bool hasHeight)
    {
        if (hasWidth == hasHeight) return;
        if (!TryGetAspectRatio(in packet, nodeIndex, out float ratio) || ratio <= 0f) return;
        if (hasWidth && !hasHeight)
        {
            height = width / ratio;
        }
        else if (!hasWidth && hasHeight)
        {
            width = height * ratio;
        }
    }

    private static bool TryGetAspectRatio(in FramePacket packet, uint nodeIndex, out float ratio)
    {
        if (WebGpuTextMeasure.TryGetNodeExt(in packet, nodeIndex, out NodeExt ext) && ext.HasCustomAspectRatio)
        {
            ratio = ext.CustomAspectRatio;
            return true;
        }

        AspectRatioPreset preset = packet.Nodes[nodeIndex].Style.AspectRatio;
        ratio = preset switch
        {
            AspectRatioPreset.Square => 1f,
            AspectRatioPreset.Video => 16f / 9f,
            AspectRatioPreset.Photo => 4f / 3f,
            AspectRatioPreset.Portrait => 9f / 16f,
            _ => 0f,
        };
        return ratio > 0f;
    }

    private static bool ResolveContainerRtl(in FramePacket packet, uint nodeIndex, bool ambientRtl)
    {
        if (packet.NodeLayoutExts != null && nodeIndex < packet.NodeCount)
        {
            TextDirection dir = packet.NodeLayoutExts[nodeIndex].TextDirection;
            if (dir == TextDirection.Rtl) return true;
            if (dir == TextDirection.Ltr) return false;
        }

        return ambientRtl;
    }

    private int PartitionFlexLines(
        in FramePacket packet,
        int frameStart,
        int flowCount,
        int lineTop,
        float mainGap,
        bool wrapEnabled,
        float mainLimit,
        out float maxLineMain,
        out float totalLinesCross)
    {
        maxLineMain = 0f;
        totalLinesCross = 0f;
        if (flowCount == 0) return 0;

        int lineCount = 0;
        int lineStart = frameStart;
        int curCount = 0;
        float curMain = 0f;
        float curCross = 0f;
        float curGrow = 0f;

        for (int i = 0; i < flowCount; i++)
        {
            int slot = frameStart + i;
            float itemMain = _stackMain[slot] + _stackMarginMain[slot];
            float itemCross = _stackCross[slot] + _stackMarginCross[slot];
            float grow = packet.Nodes[_stackIndices[slot]].Style.FlexGrow;
            float gap = curCount > 0 ? mainGap : 0f;

            if (wrapEnabled && curCount > 0 && float.IsFinite(mainLimit) && curMain + gap + itemMain > mainLimit)
            {
                int lSlot = lineTop + lineCount;
                EnsureLineCapacity(lSlot + 1);
                _lineStarts[lSlot] = lineStart;
                _lineCounts[lSlot] = curCount;
                _lineCross[lSlot] = curCross;
                _lineUsedMain[lSlot] = curMain - (curCount > 1 ? mainGap * (curCount - 1) : 0f);
                _lineTotalGrow[lSlot] = curGrow;
                if (curMain > maxLineMain) maxLineMain = curMain;
                totalLinesCross += curCross;
                lineCount++;

                lineStart = slot;
                curCount = 0;
                curMain = 0f;
                curCross = 0f;
                curGrow = 0f;
                gap = 0f;
            }

            curMain += gap + itemMain;
            if (itemCross > curCross) curCross = itemCross;
            if (grow > 0f) curGrow += grow;
            curCount++;
        }

        int finalSlot = lineTop + lineCount;
        EnsureLineCapacity(finalSlot + 1);
        _lineStarts[finalSlot] = lineStart;
        _lineCounts[finalSlot] = curCount;
        _lineCross[finalSlot] = curCross;
        _lineUsedMain[finalSlot] = curMain - (curCount > 1 ? mainGap * (curCount - 1) : 0f);
        _lineTotalGrow[finalSlot] = curGrow;
        if (curMain > maxLineMain) maxLineMain = curMain;
        totalLinesCross += curCross;
        lineCount++;

        return lineCount;
    }

    private void EnsureStackCapacity(int required)
    {
        if (required <= _stackIndices.Length) return;
        int next = _stackIndices.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _stackIndices, next);
        Array.Resize(ref _stackMain, next);
        Array.Resize(ref _stackCross, next);
        Array.Resize(ref _stackMarginMain, next);
        Array.Resize(ref _stackMarginCross, next);
    }

    private void EnsureLineCapacity(int required)
    {
        if (required <= _lineStarts.Length) return;
        int next = _lineStarts.Length * 2;
        while (next < required) next *= 2;
        Array.Resize(ref _lineStarts, next);
        Array.Resize(ref _lineCounts, next);
        Array.Resize(ref _lineCross, next);
        Array.Resize(ref _lineUsedMain, next);
        Array.Resize(ref _lineTotalGrow, next);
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

    internal static float ResolveExplicitSize(Dimension dim, float basis, out bool isExplicit)
    {
        switch (dim.Unit)
        {
            case DimensionUnit.Pixels:
                isExplicit = true;
                return float.IsFinite(dim.Value) ? MathF.Max(0f, dim.Value) : 0f;
            case DimensionUnit.Percent:
                if (!float.IsFinite(basis) || !float.IsFinite(dim.Value))
                {
                    isExplicit = false;
                    return 0f;
                }

                isExplicit = true;
                return MathF.Max(0f, basis * (dim.Value * 0.01f));
            default:
                isExplicit = false;
                return 0f;
        }
    }

    internal static float ResolveEdge(float value) => float.IsFinite(value) ? value : 0f;

    private static float ResolveDim(Dimension dim, float basis, float fallback) => dim.Unit switch
    {
        DimensionUnit.Pixels => float.IsFinite(dim.Value) ? dim.Value : fallback,
        DimensionUnit.Percent => float.IsFinite(basis) && float.IsFinite(dim.Value) ? basis * (dim.Value * 0.01f) : fallback,
        _ => fallback,
    };

    internal static float ClampMinMax(float val, Dimension minDim, Dimension maxDim, float basis)
    {
        if (minDim.Unit != DimensionUnit.Auto)
        {
            val = MathF.Max(val, ResolveDim(minDim, basis, 0f));
        }

        if (maxDim.Unit != DimensionUnit.Auto)
        {
            val = MathF.Min(val, ResolveDim(maxDim, basis, val));
        }

        return float.IsFinite(val) ? MathF.Max(0f, val) : 0f;
    }
}
