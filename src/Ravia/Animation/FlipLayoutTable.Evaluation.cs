namespace Ravia;

public sealed partial class FlipLayoutTable
{
    private const int MaxWalkDepth = FrameBuilder.MaxDepth + 8;

    private struct WalkFrame
    {
        public uint NodeIndex;
        public float AccumScrollX;
        public float AccumScrollY;
        public float AncFlipX;
        public float AncFlipY;
        public bool HasAncFlip;
    }

    /// <summary>
    /// Runs a single <c>O(N)</c> stack-allocated DFS over <paramref name="arena"/>'s fresh
    /// <see cref="FrameArena.ActiveLayoutBoxes"/> to detect position changes on <c>transition-layout</c>
    /// targets and compose inverted GPU translates directly onto <paramref name="arena"/> before
    /// GPU submission (0 B GC, 0 extra <c>taffy</c> relayouts, 0 spurious dirty invalidations).
    /// When <paramref name="snapToLayout"/> is <c>true</c> (e.g., during viewport or safe-area resize),
    /// baselines re-anchor immediately to the new layout and any in-flight FLIP offsets settle cleanly
    /// so all widgets resize 1:1 with the window instead of lagging or freezing in their pre-resize layout.
    /// </summary>
    public void EvaluateAndPatch(FrameArena arena, uint currentFrame, bool snapToLayout = false)
    {
        ArgumentNullException.ThrowIfNull(arena);
        if (_inUseCount == 0 ||
            _slots is null ||
            _nodeToSlot is null ||
            _touchedNodes is null ||
            arena.NodeCount == 0 ||
            arena.RootNodeIndex >= arena.NodeCount)
        {
            return;
        }

        FlipSlot[] slots = _slots;
        int[] nodeToSlot = _nodeToSlot;
        int[] touchedNodes = _touchedNodes;
        uint nodeCount = arena.NodeCount;
        int touchedCount = 0;

        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly FlipSlot slot = ref slots[i];
            if (!slot.InUse || slot.VisitedFrame != currentFrame || slot.NodeIndex >= nodeCount)
            {
                continue;
            }

            int nIdx = (int)slot.NodeIndex;
            if (nodeToSlot[nIdx] < 0)
            {
                touchedNodes[touchedCount++] = nIdx;
            }

            nodeToSlot[nIdx] = i;
        }

        if (touchedCount == 0)
        {
            return;
        }

        try
        {
            snapToLayout |= _reducedMotion;
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
            Span<WalkFrame> stack = stackalloc WalkFrame[MaxWalkDepth];
            int depth = 0;

            stack[depth++] = new WalkFrame
            {
                NodeIndex = arena.RootNodeIndex,
                AccumScrollX = 0f,
                AccumScrollY = 0f,
                AncFlipX = 0f,
                AncFlipY = 0f,
                HasAncFlip = false,
            };

            while (depth > 0)
            {
                WalkFrame frame = stack[--depth];
                uint nodeIdx = frame.NodeIndex;
                if (nodeIdx >= nodeCount)
                {
                    continue;
                }

                ref readonly ElementNode node = ref nodes[(int)nodeIdx];

                // Push next sibling first (processed after this subtree).
                if (node.NextSiblingIndex != ElementNode.NoneIndex && depth < MaxWalkDepth)
                {
                    stack[depth++] = new WalkFrame
                    {
                        NodeIndex = node.NextSiblingIndex,
                        AccumScrollX = frame.AccumScrollX,
                        AccumScrollY = frame.AccumScrollY,
                        AncFlipX = frame.AncFlipX,
                        AncFlipY = frame.AncFlipY,
                        HasAncFlip = frame.HasAncFlip,
                    };
                }

                if ((node.Style.Flags & StyleFlags.DisplayNone) != 0)
                {
                    continue;
                }

                // OverlayPortal detaches from ancestor scroll translation into viewport coordinates (layout.rs:433-434).
                bool isOverlay = (node.Style.Flags & StyleFlags.OverlayPortal) != 0;
                float nodeScrollX = isOverlay ? 0f : frame.AccumScrollX;
                float nodeScrollY = isOverlay ? 0f : frame.AccumScrollY;
                float ancFlipX = isOverlay ? 0f : frame.AncFlipX;
                float ancFlipY = isOverlay ? 0f : frame.AncFlipY;
                bool hasAncFlip = !isOverlay && frame.HasAncFlip;

                float childAncFlipX = ancFlipX;
                float childAncFlipY = ancFlipY;
                bool childHasAncFlip = hasAncFlip;

                int slotIdx = nodeToSlot[(int)nodeIdx];
                if (slotIdx >= 0)
                {
                    ref readonly LayoutBox box = ref boxes[(int)nodeIdx];
                    float unscrolledX = box.X + nodeScrollX;
                    float unscrolledY = box.Y + nodeScrollY;

                    EvaluateTargetSlot(
                        arena,
                        nodeIdx,
                        ref slots[slotIdx],
                        unscrolledX,
                        unscrolledY,
                        hasAncFlip ? ancFlipX : 0f,
                        hasAncFlip ? ancFlipY : 0f,
                        snapToLayout);

                    childAncFlipX = unscrolledX;
                    childAncFlipY = unscrolledY;
                    childHasAncFlip = true;
                }

                if (node.FirstChildIndex != ElementNode.NoneIndex && depth < MaxWalkDepth)
                {
                    float childScrollX = nodeScrollX + (float.IsFinite(node.ScrollOffsetX) ? node.ScrollOffsetX : 0f);
                    float childScrollY = nodeScrollY + (float.IsFinite(node.ScrollOffsetY) ? node.ScrollOffsetY : 0f);
                    stack[depth++] = new WalkFrame
                    {
                        NodeIndex = node.FirstChildIndex,
                        AccumScrollX = childScrollX,
                        AccumScrollY = childScrollY,
                        AncFlipX = childAncFlipX,
                        AncFlipY = childAncFlipY,
                        HasAncFlip = childHasAncFlip,
                    };
                }
            }
        }
        finally
        {
            for (int i = 0; i < touchedCount; i++)
            {
                nodeToSlot[touchedNodes[i]] = -1;
            }
        }
    }

    private void EvaluateTargetSlot(
        FrameArena arena,
        uint nodeIdx,
        ref FlipSlot slot,
        float unscrolledX,
        float unscrolledY,
        float ancUnscrolledX,
        float ancUnscrolledY,
        bool snapToLayout)
    {
        if (!slot.HasBaseVisualSnapshot)
        {
            if (arena.TryGetActiveVisualEffect(nodeIdx, out VisualEffect baseFx, out bool hadNoSnap))
            {
                slot.BaseVisualEffect = baseFx;
                slot.BaseHadNoSnap = hadNoSnap;
                slot.HasBaseVisualSnapshot = true;
            }
        }

        float relX = unscrolledX - ancUnscrolledX;
        float relY = unscrolledY - ancUnscrolledY;

        if (!float.IsFinite(relX) || !float.IsFinite(relY))
        {
            return;
        }

        if (snapToLayout)
        {
            slot.BaselineRelX = relX;
            slot.BaselineRelY = relY;
            slot.HasBaseline = true;
            if (slot.IsActive)
            {
                SettleSlot(ref slot);
            }
        }
        else if (!slot.HasBaseline)
        {
            slot.BaselineRelX = relX;
            slot.BaselineRelY = relY;
            slot.HasBaseline = true;
            return;
        }
        else
        {
            float dx = slot.BaselineRelX - relX;
            float dy = slot.BaselineRelY - relY;
            if (MathF.Abs(dx) > DisplacementThresholdPt || MathF.Abs(dy) > DisplacementThresholdPt)
            {
                slot.BaselineRelX = relX;
                slot.BaselineRelY = relY;

                if (!slot.Spec.UseSpring && slot.Spec.DurationSeconds <= 1e-5f)
                {
                    if (slot.IsActive)
                    {
                        SettleSlot(ref slot);
                    }
                }
                else
                {
                    slot.OffsetX += dx;
                    slot.OffsetY += dy;
                    slot.NeedsSettleRestore = false;
                    if (!slot.Spec.UseSpring)
                    {
                        slot.StartOffsetX = slot.OffsetX;
                        slot.StartOffsetY = slot.OffsetY;
                        slot.ElapsedSeconds = 0f;
                        slot.VelX = 0.0;
                        slot.VelY = 0.0;
                    }

                    if (!slot.IsActive)
                    {
                        slot.IsActive = true;
                        _activeCount++;
                    }
                }
            }
        }

        if (slot.IsActive)
        {
            VisualEffect composed = slot.BaseVisualEffect with
            {
                TranslateX = slot.BaseVisualEffect.TranslateX + slot.OffsetX,
                TranslateY = slot.BaseVisualEffect.TranslateY + slot.OffsetY,
            };
            _ = arena.PatchNodeVisualEffect(nodeIdx, in composed, setActiveMotionNoSnap: true);
        }
        else if (slot.NeedsSettleRestore)
        {
            slot.NeedsSettleRestore = false;
            _ = arena.PatchNodeVisualEffect(nodeIdx, in slot.BaseVisualEffect, setActiveMotionNoSnap: slot.BaseHadNoSnap);
        }
    }
}
