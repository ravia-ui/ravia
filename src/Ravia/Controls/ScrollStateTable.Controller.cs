namespace Ravia;

public sealed partial class ScrollStateTable
{
    /// <summary>
    /// Computes the minimal scroll offset keeping <c>[itemStart - margin, itemEnd + margin]</c>
    /// visible inside <c>[currentOffset, currentOffset + viewportExtent]</c>, clamped to <c>[0, maxOffset]</c>.
    /// Returns <paramref name="currentOffset"/> unchanged when the padded item already fits in view.
    /// </summary>
    internal static float ComputeEnsureVisibleOffset(
        float currentOffset,
        float viewportExtent,
        float itemStart,
        float itemEnd,
        float margin,
        float maxOffset)
    {
        if (!float.IsFinite(viewportExtent) || viewportExtent <= 0f)
        {
            return Math.Clamp(currentOffset, 0f, MathF.Max(0f, maxOffset));
        }

        float safeMax = MathF.Max(0f, float.IsFinite(maxOffset) ? maxOffset : 0f);
        float safeCurrent = Math.Clamp(float.IsFinite(currentOffset) ? currentOffset : 0f, 0f, safeMax);
        float safeMargin = MathF.Max(0f, float.IsFinite(margin) ? margin : 0f);
        float paddedStart = itemStart - safeMargin;
        float paddedEnd = itemEnd + safeMargin;
        float target = safeCurrent;

        if (paddedStart < safeCurrent)
        {
            target = paddedStart;
        }
        else if (paddedEnd > safeCurrent + viewportExtent)
        {
            target = paddedEnd - viewportExtent;
            if (paddedStart < target)
            {
                target = paddedStart;
            }
        }

        return Math.Clamp(target, 0f, safeMax);
    }

    /// <summary>
    /// Attaches <paramref name="controller"/> to <paramref name="slotIndex"/> (detaching any previous
    /// binding so one controller can never remain bound to stale or duplicate slots).
    /// </summary>
    internal void AttachController(int slotIndex, RaviaScrollController? controller, IComponentHost host)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            return;
        }

        ref ScrollSlot slot = ref _slots[slotIndex];
        if (!ReferenceEquals(slot.Controller, controller))
        {
            slot.Controller?.Detach(host, slot.OwnerId);
            slot.Controller = controller;
            slot.LastAppliedControllerVersion = 0u;
        }

        if (controller is not null)
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (i != slotIndex && _slots[i].InUse && ReferenceEquals(_slots[i].Controller, controller))
                {
                    _slots[i].Controller = null;
                    _slots[i].LastAppliedControllerVersion = 0u;
                }
            }

            controller.Attach(
                host,
                slot.OwnerId,
                slot.OffsetX,
                slot.OffsetY,
                slot.ViewportWidth,
                slot.ViewportHeight,
                slot.ContentWidth,
                slot.ContentHeight);
        }
    }

    private static void DetachController(ref ScrollSlot slot, IComponentHost? host = null)
    {
        if (slot.Controller is not null)
        {
            slot.Controller.Detach(host, slot.OwnerId);
            slot.Controller = null;
            slot.LastAppliedControllerVersion = 0u;
        }
    }

    private static bool HasPendingControllerCommand(in ScrollSlot slot) =>
        slot.Controller is { } ctrl &&
        ctrl.CurrentCommandVersion is var version &&
        version != 0u &&
        version != slot.LastAppliedControllerVersion;

    private static void SyncControllerMetrics(in ScrollSlot slot)
    {
        slot.Controller?.SyncMetrics(
            slot.OffsetX,
            slot.OffsetY,
            slot.ViewportWidth,
            slot.ViewportHeight,
            slot.ContentWidth,
            slot.ContentHeight);
    }

    /// <summary>
    /// Immediately updates a scroll slot's offset during render (used by <c>&lt;Virtualize EnsureVisibleIndex&gt;</c>),
    /// honoring an optional Fenwick <paramref name="minContentWidth"/>/<paramref name="minContentHeight"/> floor
    /// when items grew on the same frame before layout ran.
    /// </summary>
    internal bool TrySetOffsetImmediate(
        int slotIndex,
        float? targetX,
        float? targetY,
        float minContentWidth,
        float minContentHeight,
        out float appliedX,
        out float appliedY)
    {
        appliedX = 0f;
        appliedY = 0f;
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            return false;
        }

        ref ScrollSlot slot = ref _slots[slotIndex];
        float effContentW = MathF.Max(slot.ContentWidth, float.IsFinite(minContentWidth) ? minContentWidth : 0f);
        float effContentH = MathF.Max(slot.ContentHeight, float.IsFinite(minContentHeight) ? minContentHeight : 0f);
        float maxX = MathF.Max(0f, effContentW - slot.ViewportWidth);
        float maxY = MathF.Max(0f, effContentH - slot.ViewportHeight);

        float nextX = slot.AllowsX && targetX.HasValue && float.IsFinite(targetX.Value)
            ? Math.Clamp(targetX.Value, 0f, maxX)
            : slot.OffsetX;
        float nextY = slot.AllowsY && targetY.HasValue && float.IsFinite(targetY.Value)
            ? Math.Clamp(targetY.Value, 0f, maxY)
            : slot.OffsetY;

        appliedX = nextX;
        appliedY = nextY;

        if (MathF.Abs(nextX - slot.OffsetX) <= 0.01f && MathF.Abs(nextY - slot.OffsetY) <= 0.01f)
        {
            return false;
        }

        slot.OffsetX = nextX;
        slot.OffsetY = nextY;
        slot.VelocityX = 0f;
        slot.VelocityY = 0f;
        slot.IsGestureActive = false;
        slot.IsRubberBanding = false;
        slot.IsTouchFling = false;
        ClearAutoScroll(ref slot);
        if (!slot.IsPullAnimating)
        {
            SetAnimating(ref slot, false);
        }

        UpdatePinnedToBottom(ref slot, maxY);
        NotifyScrollbarActivity(ref slot, null);
        SyncControllerMetrics(in slot);
        return true;
    }

    internal bool TryGetSlotLayoutInfo(
        int slotIndex,
        out uint viewportNodeIndex,
        out uint contentNodeIndex,
        out bool hasMeasuredLayout,
        out bool allowsX,
        out bool allowsY)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            viewportNodeIndex = ElementNode.NoneIndex;
            contentNodeIndex = ElementNode.NoneIndex;
            hasMeasuredLayout = false;
            allowsX = false;
            allowsY = false;
            return false;
        }

        ref readonly ScrollSlot slot = ref _slots[slotIndex];
        viewportNodeIndex = slot.ViewportNodeIndex;
        contentNodeIndex = slot.ContentNodeIndex;
        hasMeasuredLayout = slot.HasMeasuredLayout;
        allowsX = slot.AllowsX;
        allowsY = slot.AllowsY;
        return true;
    }

    private bool TryApplyPendingControllerCommand(
        int slotIndex,
        ref ScrollSlot slot,
        ReadOnlySpan<ElementNode> nodes,
        ReadOnlySpan<LayoutBox> boxes,
        in ElementNode contentNode,
        in LayoutBox contentBox,
        float maxX,
        float maxY,
        IComponentHost host)
    {
        RaviaScrollController? ctrl = slot.Controller;
        if (ctrl is null)
        {
            return false;
        }

        ScrollPendingCommand cmd = ctrl.PeekPendingCommand();
        if (cmd.Version == 0u || cmd.Version == slot.LastAppliedControllerVersion)
        {
            return false;
        }

        slot.LastAppliedControllerVersion = cmd.Version;
        ctrl.ConsumeCommand(cmd.Version);
        float targetX = slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f;
        float targetY = slot.AllowsY ? Math.Clamp(slot.OffsetY, 0f, maxY) : 0f;

        switch (cmd.Kind)
        {
            case ScrollCommandKind.ScrollTo:
                if (cmd.HasX && slot.AllowsX && float.IsFinite(cmd.X))
                {
                    targetX = Math.Clamp(cmd.X, 0f, maxX);
                }

                if (cmd.HasY && slot.AllowsY && float.IsFinite(cmd.Y))
                {
                    targetY = Math.Clamp(cmd.Y, 0f, maxY);
                }

                break;

            case ScrollCommandKind.ScrollBy:
                if (slot.AllowsX && float.IsFinite(cmd.X))
                {
                    targetX = Math.Clamp(slot.OffsetX + cmd.X, 0f, maxX);
                }

                if (slot.AllowsY && float.IsFinite(cmd.Y))
                {
                    targetY = Math.Clamp(slot.OffsetY + cmd.Y, 0f, maxY);
                }

                break;

            case ScrollCommandKind.ScrollToStart:
                if (slot.AllowsX)
                {
                    targetX = 0f;
                }

                if (slot.AllowsY)
                {
                    targetY = 0f;
                }

                break;

            case ScrollCommandKind.ScrollToEnd:
                if (slot.AllowsX)
                {
                    targetX = maxX;
                }

                if (slot.AllowsY)
                {
                    targetY = maxY;
                }

                break;

            case ScrollCommandKind.EnsureRectVisible:
                if (slot.AllowsX && float.IsFinite(cmd.X))
                {
                    targetX = ComputeEnsureVisibleOffset(slot.OffsetX, slot.ViewportWidth, cmd.X, cmd.X + cmd.Width, cmd.Margin, maxX);
                }

                if (slot.AllowsY && float.IsFinite(cmd.Y))
                {
                    targetY = ComputeEnsureVisibleOffsetForSlot(slotIndex, isHorizontal: false, cmd.Y, cmd.Y + cmd.Height, cmd.Margin, maxY);
                }

                break;

            case ScrollCommandKind.EnsureTestIdVisible:
                if (cmd.TargetTestId is not null &&
                    TryFindDescendantByTestId(nodes, slot.ContentNodeIndex, host.AccessibilityMetadata, cmd.TargetTestId, out uint testNodeIdx) &&
                    testNodeIdx < (uint)boxes.Length)
                {
                    ComputeContentSpaceBounds(in boxes[(int)testNodeIdx], in contentBox, in contentNode, out float cx, out float cy, out float cw, out float ch);
                    if (slot.AllowsX)
                    {
                        targetX = ComputeEnsureVisibleOffset(slot.OffsetX, slot.ViewportWidth, cx, cx + cw, cmd.Margin, maxX);
                    }

                    if (slot.AllowsY)
                    {
                        targetY = ComputeEnsureVisibleOffsetForSlot(slotIndex, isHorizontal: false, cy, cy + ch, cmd.Margin, maxY);
                    }
                }

                break;

            case ScrollCommandKind.EnsureKeyVisible:
                if (cmd.TargetStableKey != 0u &&
                    TryFindDescendantByStableKey(nodes, slot.ContentNodeIndex, slot.OwnerId.Value, cmd.TargetStableKey, out uint keyNodeIdx) &&
                    keyNodeIdx < (uint)boxes.Length)
                {
                    ComputeContentSpaceBounds(in boxes[(int)keyNodeIdx], in contentBox, in contentNode, out float cx, out float cy, out float cw, out float ch);
                    if (slot.AllowsX)
                    {
                        targetX = ComputeEnsureVisibleOffset(slot.OffsetX, slot.ViewportWidth, cx, cx + cw, cmd.Margin, maxX);
                    }

                    if (slot.AllowsY)
                    {
                        targetY = ComputeEnsureVisibleOffsetForSlot(slotIndex, isHorizontal: false, cy, cy + ch, cmd.Margin, maxY);
                    }
                }

                break;

            default:
                return false;
        }

        if (!slot.AllowsX)
        {
            targetX = 0f;
        }

        if (!slot.AllowsY)
        {
            targetY = 0f;
        }

        slot.VelocityX = 0f;
        slot.VelocityY = 0f;
        slot.IsGestureActive = false;
        slot.IsRubberBanding = false;
        slot.IsTouchFling = false;
        ClearAutoScroll(ref slot);
        if (!slot.IsPullAnimating)
        {
            SetAnimating(ref slot, false);
        }

        if (MathF.Abs(targetX - slot.OffsetX) > 0.01f || MathF.Abs(targetY - slot.OffsetY) > 0.01f)
        {
            slot.OffsetX = targetX;
            slot.OffsetY = targetY;
            NotifyScrollbarActivity(ref slot, host);
            host.MarkComponentDirty(slot.OwnerId);
            host.VirtualizeStates.MarkScrollSlotDirty(slotIndex, host);
        }

        UpdatePinnedToBottom(ref slot, maxY);
        return true;
    }

    /// <summary>
    /// Computes the true scroll-content-space bounding box of <paramref name="childBox"/> inside
    /// <paramref name="contentBox"/> by adding back <paramref name="contentNode"/>'s applied scroll offsets (0 B GC).
    /// </summary>
    public static void ComputeContentSpaceBounds(
        in LayoutBox childBox,
        in LayoutBox contentBox,
        in ElementNode contentNode,
        out float contentX,
        out float contentY,
        out float width,
        out float height)
    {
        // `layout.rs` writes `contentBox` before subtracting `contentNode.ScrollOffset`, while
        // every descendant `LayoutBox` already has `scroll_offset` subtracted. Adding back
        // `contentNode.ScrollOffsetX/Y` recovers true content-space coordinates (including pull offset).
        contentX = (childBox.X - contentBox.X) + contentNode.ScrollOffsetX;
        contentY = (childBox.Y - contentBox.Y) + contentNode.ScrollOffsetY;
        width = MathF.Max(0f, childBox.Width);
        height = MathF.Max(0f, childBox.Height);
    }

    private static bool TryFindDescendantByTestId(
        ReadOnlySpan<ElementNode> nodes,
        uint rootContentIdx,
        AccessibilityMetadataTable metadata,
        string testId,
        out uint foundNodeIdx)
    {
        foundNodeIdx = ElementNode.NoneIndex;
        int nodeCount = nodes.Length;
        if (rootContentIdx >= (uint)nodeCount)
        {
            return false;
        }

        Span<uint> stack = stackalloc uint[128];
        int top = 0;
        uint firstChild = nodes[(int)rootContentIdx].FirstChildIndex;
        if (firstChild != ElementNode.NoneIndex)
        {
            stack[top++] = firstChild;
        }

        while (top > 0)
        {
            uint idx = stack[--top];
            if (idx >= (uint)nodeCount)
            {
                continue;
            }

            if (metadata.TryGetTestIdForNode(idx, out string? nodeTestId) &&
                string.Equals(nodeTestId, testId, StringComparison.Ordinal))
            {
                foundNodeIdx = idx;
                return true;
            }

            ref readonly ElementNode n = ref nodes[(int)idx];
            if (n.NextSiblingIndex != ElementNode.NoneIndex && top < stack.Length)
            {
                stack[top++] = n.NextSiblingIndex;
            }

            if (n.FirstChildIndex != ElementNode.NoneIndex && top < stack.Length)
            {
                stack[top++] = n.FirstChildIndex;
            }
        }

        return false;
    }

    private static bool TryFindDescendantByStableKey(
        ReadOnlySpan<ElementNode> nodes,
        uint rootContentIdx,
        uint preferredOwnerId,
        uint stableKey,
        out uint foundNodeIdx)
    {
        foundNodeIdx = ElementNode.NoneIndex;
        int nodeCount = nodes.Length;
        if (rootContentIdx >= (uint)nodeCount)
        {
            return false;
        }

        uint fallbackMatch = ElementNode.NoneIndex;
        Span<uint> stack = stackalloc uint[128];
        int top = 0;
        uint firstChild = nodes[(int)rootContentIdx].FirstChildIndex;
        if (firstChild != ElementNode.NoneIndex)
        {
            stack[top++] = firstChild;
        }

        while (top > 0)
        {
            uint idx = stack[--top];
            if (idx >= (uint)nodeCount)
            {
                continue;
            }

            ref readonly ElementNode n = ref nodes[(int)idx];
            if (n.StableKey == stableKey)
            {
                if (n.ComponentId == preferredOwnerId)
                {
                    foundNodeIdx = idx;
                    return true;
                }

                if (fallbackMatch == ElementNode.NoneIndex)
                {
                    fallbackMatch = idx;
                }
            }

            if (n.NextSiblingIndex != ElementNode.NoneIndex && top < stack.Length)
            {
                stack[top++] = n.NextSiblingIndex;
            }

            if (n.FirstChildIndex != ElementNode.NoneIndex && top < stack.Length)
            {
                stack[top++] = n.FirstChildIndex;
            }
        }

        if (fallbackMatch != ElementNode.NoneIndex)
        {
            foundNodeIdx = fallbackMatch;
            return true;
        }

        return false;
    }
}
