namespace Ravia;

public sealed partial class TextInputStateTable
{
    private void ComputeNativeOverlayVisibility(FrameArena arena, uint currentFrame)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int nodeCount = nodes.Length;
        if (nodeCount == 0 || arena.RootNodeIndex >= (uint)nodeCount)
        {
            return;
        }

        // Collect Pass-2 OverlayPortal roots and occluding overlay rectangles on the stack (0 B GC).
        const int MaxOverlays = 32;
        Span<uint> overlayRoots = stackalloc uint[MaxOverlays];
        Span<float> occludeRects = stackalloc float[MaxOverlays * 4];
        Span<byte> overlayOccludes = stackalloc byte[MaxOverlays];
        int overlayCount = 0;

        float vpW = arena.LogicalWidth;
        float vpH = arena.LogicalHeight;

        // First scan Pass-2 overlays so Pass-1 base inputs know if any occluding overlay covers them.
        if (arena.HasOverlays)
        {
            CollectOverlayPortals(
                nodes,
                boxes,
                arena.ActiveVisualEffects,
                arena.RootNodeIndex,
                overlayRoots,
                occludeRects,
                overlayOccludes,
                ref overlayCount);
        }

        // Pass 1: base tree (skipping OverlayPortal and DisplayNone subtrees).
        TraverseAndClipSlots(
            nodes,
            boxes,
            arena.RootNodeIndex,
            0f,
            0f,
            vpW,
            vpH,
            allowRootOverlay: false,
            occludeRects,
            overlayOccludes,
            overlayStartIndex: 0,
            overlayCount: overlayCount,
            currentFrame);

        // Pass 2: each OverlayPortal subtree (occluded only by subsequent occluding overlays j > k,
        // skipping nested OverlayPortal descendants so they are evaluated in their own Pass-2 turn).
        for (int k = 0; k < overlayCount; k++)
        {
            TraverseAndClipSlots(
                nodes,
                boxes,
                overlayRoots[k],
                0f,
                0f,
                vpW,
                vpH,
                allowRootOverlay: true,
                occludeRects,
                overlayOccludes,
                overlayStartIndex: k + 1,
                overlayCount: overlayCount,
                currentFrame);
        }
    }

    private static void CollectOverlayPortals(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint rootIndex,
        Span<uint> overlayRoots,
        Span<float> occludeRects,
        Span<byte> overlayOccludes,
        ref int overlayCount)
    {
        CollectDirectOverlayPortals(nodes, boxes, visualEffects, rootIndex, followRootSiblings: true, overlayRoots, occludeRects, overlayOccludes, ref overlayCount);

        // Drain nested OverlayPortals inside already-collected portals in exact Pass-2 GPU paint order.
        for (int i = 0; i < overlayCount; i++)
        {
            uint firstChild = nodes[(int)overlayRoots[i]].FirstChildIndex;
            if (firstChild != ElementNode.NoneIndex)
            {
                CollectDirectOverlayPortals(nodes, boxes, visualEffects, firstChild, followRootSiblings: true, overlayRoots, occludeRects, overlayOccludes, ref overlayCount);
            }
        }
    }

    private static void CollectDirectOverlayPortals(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        ReadOnlySpan<VisualEffect> visualEffects,
        uint startIndex,
        bool followRootSiblings,
        Span<uint> overlayRoots,
        Span<float> occludeRects,
        Span<byte> overlayOccludes,
        ref int overlayCount)
    {
        int nodeCount = nodes.Length;
        Span<uint> stack = stackalloc uint[FrameBuilder.MaxDepth + 4];
        int sp = 0;
        stack[sp++] = startIndex;

        while (sp > 0)
        {
            uint idx = stack[--sp];
            if (idx >= (uint)nodeCount)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)idx];
            if ((followRootSiblings || idx != startIndex) && node.NextSiblingIndex != ElementNode.NoneIndex && sp < stack.Length)
            {
                stack[sp++] = node.NextSiblingIndex;
            }

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0)
            {
                if (overlayCount < overlayRoots.Length)
                {
                    ref readonly LayoutBox b = ref boxes[(int)idx];
                    float left = b.X;
                    float top = b.Y;
                    float right = b.X + b.Width;
                    float bottom = b.Y + b.Height;
                    bool visible = b.Width > 0f && b.Height > 0f;

                    uint fxIdx = node.Style.VisualEffectIndex;
                    if (visible && fxIdx > 0 && fxIdx <= (uint)visualEffects.Length)
                    {
                        ref readonly VisualEffect fx = ref visualEffects[(int)(fxIdx - 1)];
                        if (fx.Opacity <= 0.001f || MathF.Abs(fx.ScaleX) <= 0.001f || MathF.Abs(fx.ScaleY) <= 0.001f)
                        {
                            visible = false;
                        }
                        else
                        {
                            float pivotX = b.X + (b.Width * fx.OriginX);
                            float pivotY = b.Y + (b.Height * fx.OriginY);
                            float sx = MathF.Abs(fx.ScaleX);
                            float sy = MathF.Abs(fx.ScaleY);
                            float halfW = (b.Width * sx) * 0.5f;
                            float halfH = (b.Height * sy) * 0.5f;
                            float cx = pivotX + (((b.X + (b.Width * 0.5f)) - pivotX) * sx) + fx.TranslateX;
                            float cy = pivotY + (((b.Y + (b.Height * 0.5f)) - pivotY) * sy) + fx.TranslateY;
                            left = cx - halfW;
                            top = cy - halfH;
                            right = cx + halfW;
                            bottom = cy + halfH;
                        }
                    }

                    overlayRoots[overlayCount] = idx;
                    overlayOccludes[overlayCount] = (node.Style.Flags & StyleFlags.OverlayOccludesPointer) != 0 && visible
                        ? (byte)1
                        : (byte)0;
                    int r = overlayCount * 4;
                    occludeRects[r] = left;
                    occludeRects[r + 1] = top;
                    occludeRects[r + 2] = right;
                    occludeRects[r + 3] = bottom;
                    overlayCount++;
                }

                continue;
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && sp < stack.Length)
            {
                stack[sp++] = node.FirstChildIndex;
            }
        }
    }

    private void TraverseAndClipSlots(
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        uint startIndex,
        float initClipL,
        float initClipT,
        float initClipR,
        float initClipB,
        bool allowRootOverlay,
        ReadOnlySpan<float> occludeRects,
        ReadOnlySpan<byte> overlayOccludes,
        int overlayStartIndex,
        int overlayCount,
        uint currentFrame)
    {
        int nodeCount = nodes.Length;
        Span<uint> nodeStack = stackalloc uint[FrameBuilder.MaxDepth + 4];
        Span<float> clipL = stackalloc float[FrameBuilder.MaxDepth + 4];
        Span<float> clipT = stackalloc float[FrameBuilder.MaxDepth + 4];
        Span<float> clipR = stackalloc float[FrameBuilder.MaxDepth + 4];
        Span<float> clipB = stackalloc float[FrameBuilder.MaxDepth + 4];

        int sp = 0;
        nodeStack[sp] = startIndex;
        clipL[sp] = initClipL;
        clipT[sp] = initClipT;
        clipR[sp] = initClipR;
        clipB[sp] = initClipB;
        sp++;

        while (sp > 0)
        {
            sp--;
            uint idx = nodeStack[sp];
            float cL = clipL[sp];
            float cT = clipT[sp];
            float cR = clipR[sp];
            float cB = clipB[sp];

            if (idx >= (uint)nodeCount)
            {
                continue;
            }

            ref readonly ElementNode node = ref nodes[(int)idx];
            if (idx != startIndex && node.NextSiblingIndex != ElementNode.NoneIndex && sp < nodeStack.Length)
            {
                nodeStack[sp] = node.NextSiblingIndex;
                clipL[sp] = cL;
                clipT[sp] = cT;
                clipR[sp] = cR;
                clipB[sp] = cB;
                sp++;
            }

            if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.OverlayPortal) != 0 && !(allowRootOverlay && idx == startIndex))
            {
                continue;
            }

            if ((node.Style.Flags & StyleFlags.RoleTextInput) != 0)
            {
                UpdateSlotOverlayClip(idx, cL, cT, cR, cB, occludeRects, overlayOccludes, overlayStartIndex, overlayCount, currentFrame);
            }

            float nextL = cL;
            float nextT = cT;
            float nextR = cR;
            float nextB = cB;

            OverflowMode ox = node.Style.EffectiveOverflowX;
            OverflowMode oy = node.Style.EffectiveOverflowY;
            if (ox is OverflowMode.Clip or OverflowMode.Scroll || oy is OverflowMode.Clip or OverflowMode.Scroll)
            {
                ref readonly LayoutBox b = ref boxes[(int)idx];
                float border = float.IsFinite(node.Style.BorderWidth) && node.Style.BorderWidth > 0f ? node.Style.BorderWidth : 0f;
                if (ox is OverflowMode.Clip or OverflowMode.Scroll)
                {
                    nextL = MathF.Max(nextL, b.X + border);
                    nextR = MathF.Min(nextR, b.X + b.Width - border);
                }

                if (oy is OverflowMode.Clip or OverflowMode.Scroll)
                {
                    nextT = MathF.Max(nextT, b.Y + border);
                    nextB = MathF.Min(nextB, b.Y + b.Height - border);
                }
            }

            if (node.FirstChildIndex != ElementNode.NoneIndex && sp < nodeStack.Length)
            {
                nodeStack[sp] = node.FirstChildIndex;
                clipL[sp] = nextL;
                clipT[sp] = nextT;
                clipR[sp] = nextR;
                clipB[sp] = nextB;
                sp++;
            }
        }
    }

    private void UpdateSlotOverlayClip(
        uint containerNodeIndex,
        float clipL,
        float clipT,
        float clipR,
        float clipB,
        ReadOnlySpan<float> occludeRects,
        ReadOnlySpan<byte> overlayOccludes,
        int overlayStartIndex,
        int overlayCount,
        uint currentFrame)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            TextInputSlot? slot = _slots[i];
            if (slot is null ||
                !slot.InUse ||
                slot.ContainerNodeIndex != containerNodeIndex ||
                (currentFrame != 0 && slot.VisitedFrame != currentFrame))
            {
                continue;
            }

            float visL = MathF.Max(slot.InnerLeftX, clipL);
            float visT = MathF.Max(slot.InnerTopY, clipT);
            float visR = MathF.Min(slot.InnerLeftX + slot.InnerWidth, clipR);
            float visB = MathF.Min(slot.InnerTopY + slot.InnerHeight, clipB);
            float visW = visR - visL;
            float visH = visB - visT;
            if (visW <= 1f || visH <= 1f)
            {
                slot.IsVisibleForNativeOverlay = false;
                return;
            }

            for (int j = overlayStartIndex; j < overlayCount; j++)
            {
                if (overlayOccludes[j] == 0)
                {
                    continue;
                }

                int r = j * 4;
                if (visL < occludeRects[r + 2] && visR > occludeRects[r] &&
                    visT < occludeRects[r + 3] && visB > occludeRects[r + 1])
                {
                    slot.IsVisibleForNativeOverlay = false;
                    return;
                }
            }

            slot.IsVisibleForNativeOverlay = true;
            slot.ClippedLeftX = visL;
            slot.ClippedTopY = visT;
            slot.ClippedWidth = visW;
            slot.ClippedHeight = visH;
            return;
        }
    }
}
