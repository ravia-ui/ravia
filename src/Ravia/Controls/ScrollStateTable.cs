namespace Ravia;

/// <summary>
/// Pre-allocated zero-GC scroll state table owned by <see cref="ComponentHost"/> managing scroll offsets,
/// layout-synced viewport/content metrics, nested wheel chaining, macOS rubber-band snap-back, and
/// discrete-wheel smooth deceleration with automatic 0.0% idle sleep on settle.
/// </summary>
public sealed partial class ScrollStateTable
{
    private const int InitialCapacity = 32;
    private const float MaxSubStep = 1f / 240f;
    private const float RubberBandStiffness = 280f;
    private const float RubberBandDamping = 30f;
    private const float DiscreteDecelRate = 8f;
    private const float AppleFlingDecelRate = 2.0f;
    private const float AndroidFlingDecelRate = 3.2f;
    private const float AndroidLinearFriction = 180f;
    private const float MaxDiscreteVelocity = 14_000f;
    private const float PositionEpsilon = 0.25f;
    private const float VelocityEpsilon = 2f;
    private const float BottomPinEpsilon = 1.0f;
    private const float ScrollbarTrackMargin = 2f;
    private const float ScrollbarMinThumbLength = 24f;
    private const uint VerticalThumbKeySalt = 0x5654484Du;
    private const uint HorizontalThumbKeySalt = 0x4854484Du;

    private ScrollSlot[] _slots = new ScrollSlot[InitialCapacity];
    private int _activeAnimationCount;
    private int _draggingSlotIndex = -1;
    private bool _draggingVertical;
    private float _dragStartPointer;
    private float _dragStartOffset;

    /// <summary>
    /// Platform-matched scroll physics profile controlling phased finger drag overscroll and fling deceleration.
    /// Defaults to <see cref="ScrollPhysicsProfile.AppleRubberBand"/> (macOS/iOS); Android hosts set
    /// <see cref="ScrollPhysicsProfile.AndroidSplineFling"/>.
    /// </summary>
    public ScrollPhysicsProfile PhysicsProfile { get; set; } = ScrollPhysicsProfile.AppleRubberBand;

    /// <summary>Computes the deterministic stable key for a <c>&lt;ScrollView&gt;</c>'s vertical scrollbar thumb.</summary>
    internal static uint GetVerticalThumbKey(uint scrollStableKey) =>
        scrollStableKey == 0 ? 0u : RaviaKeys.Combine(scrollStableKey, VerticalThumbKeySalt);

    /// <summary>Computes the deterministic stable key for a <c>&lt;ScrollView&gt;</c>'s horizontal scrollbar thumb.</summary>
    internal static uint GetHorizontalThumbKey(uint scrollStableKey) =>
        scrollStableKey == 0 ? 0u : RaviaKeys.Combine(scrollStableKey, HorizontalThumbKeySalt);

    /// <summary>True while at least one scroll slot has active momentum, rubber-band snap-back, or auto-hide scrollbar fade motion.</summary>
    public bool HasActiveAnimations => _activeAnimationCount > 0 || _activeScrollbarFadeCount > 0;

    /// <summary>True when at least one <c>&lt;ScrollView&gt;</c> slot is mounted in this table.</summary>
    public bool HasAnySlots
    {
        get
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].InUse)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>True when at least one <c>&lt;ScrollView&gt;</c> slot has a pending programmatic scroll-to-end request awaiting layout.</summary>
    public bool HasPendingScrollToEnd
    {
        get
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                if (_slots[i].InUse && _slots[i].PendingScrollToEnd)
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// True when at least one <c>&lt;ScrollView&gt;</c> slot requires a bounded pre-present layout-settle pass
    /// (pending programmatic scroll-to-end or an idle bottom-anchored <c>flex-col-reverse</c> scroll container).
    /// </summary>
    public bool HasPendingPostLayoutSettle
    {
        get
        {
            for (int i = 0; i < _slots.Length; i++)
            {
                ref readonly ScrollSlot slot = ref _slots[i];
                if (!slot.InUse)
                {
                    continue;
                }

                if (slot.PendingScrollToEnd ||
                    HasPendingControllerCommand(in slot) ||
                    (slot.AnchorBottom && !slot.IsGestureActive && !slot.IsAnimating && _draggingSlotIndex != i))
                {
                    return true;
                }
            }

            return false;
        }
    }

    /// <summary>
    /// Acquires or looks up the scroll slot for (<paramref name="ownerId"/>, <paramref name="stableKey"/>),
    /// seeding initial viewport metrics from the active arena before the first layout writeback.
    /// </summary>
    public int UseScrollState(
        ComponentId ownerId,
        uint stableKey,
        ScrollDirection direction,
        float arenaLogicalWidth,
        float arenaLogicalHeight,
        uint currentFrame,
        out float offsetX,
        out float offsetY,
        out bool isAnimating,
        int scrollToEndKey = 0,
        bool anchorBottom = false)
    {
        int idx = FindOrAllocate(ownerId, stableKey);
        ref ScrollSlot slot = ref _slots[idx];
        slot.Direction = direction;
        slot.VisitedFrame = currentFrame;
        bool effectiveAnchorBottom = anchorBottom && slot.AllowsY;
        if (effectiveAnchorBottom && !slot.AnchorBottom && slot.HasMeasuredLayout)
        {
            slot.PendingScrollToEnd = true;
        }

        slot.AnchorBottom = effectiveAnchorBottom;
        if (!effectiveAnchorBottom)
        {
            slot.IsPinnedToBottom = false;
        }

        if (!slot.HasMeasuredLayout)
        {
            slot.ViewportWidth = float.IsFinite(arenaLogicalWidth) && arenaLogicalWidth > 0f ? arenaLogicalWidth : 0f;
            slot.ViewportHeight = float.IsFinite(arenaLogicalHeight) && arenaLogicalHeight > 0f ? arenaLogicalHeight : 0f;
        }

        if (scrollToEndKey != slot.LastScrollToEndKey)
        {
            slot.LastScrollToEndKey = scrollToEndKey;
            if (scrollToEndKey != 0)
            {
                slot.PendingScrollToEnd = true;
            }
        }

        offsetX = slot.OffsetX;
        offsetY = slot.OffsetY;
        isAnimating = slot.IsAnimating;
        return idx;
    }

    /// <summary>Records the active-frame outer viewport and inner content node indices for a scroll slot.</summary>
    public void BindNodes(int slotIndex, uint viewportNodeIndex, uint contentNodeIndex)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            return;
        }

        _slots[slotIndex].ViewportNodeIndex = viewportNodeIndex;
        _slots[slotIndex].ContentNodeIndex = contentNodeIndex;
    }

    /// <summary>Reads current viewport/content metrics for a scroll slot (used by scrollbar and <c>&lt;Virtualize&gt;</c>).</summary>
    public bool TryGetMetrics(
        int slotIndex,
        out float offsetX,
        out float offsetY,
        out float viewportWidth,
        out float viewportHeight,
        out float contentWidth,
        out float contentHeight)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            offsetX = offsetY = viewportWidth = viewportHeight = contentWidth = contentHeight = 0f;
            return false;
        }

        ref readonly ScrollSlot s = ref _slots[slotIndex];
        offsetX = s.OffsetX;
        offsetY = s.OffsetY;
        viewportWidth = s.ViewportWidth;
        viewportHeight = s.ViewportHeight;
        contentWidth = s.ContentWidth;
        contentHeight = s.ContentHeight;
        return true;
    }

    /// <summary>Reads current viewport/content metrics for (<paramref name="ownerId"/>, <paramref name="stableKey"/>) without mutating slot state.</summary>
    public bool TryGetMetrics(
        ComponentId ownerId,
        uint stableKey,
        out float offsetX,
        out float offsetY,
        out float viewportWidth,
        out float viewportHeight,
        out float contentWidth,
        out float contentHeight)
    {
        int idx = Find(ownerId.Value, stableKey);
        return TryGetMetrics(idx, out offsetX, out offsetY, out viewportWidth, out viewportHeight, out contentWidth, out contentHeight);
    }

    /// <summary>Directly sets a scroll slot's clamped offset (used by tests or programmatic scroll-to).</summary>
    public void SetScrollOffset(ComponentId ownerId, uint stableKey, float x, float y, IComponentHost? host = null)
    {
        int idx = Find(ownerId.Value, stableKey);
        if (idx < 0)
        {
            return;
        }

        ref ScrollSlot slot = ref _slots[idx];
        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
        float nextX = slot.AllowsX && float.IsFinite(x) ? Math.Clamp(x, 0f, maxX) : 0f;
        float nextY = slot.AllowsY && float.IsFinite(y) ? Math.Clamp(y, 0f, maxY) : 0f;

        if (MathF.Abs(nextX - slot.OffsetX) > 0.001f || MathF.Abs(nextY - slot.OffsetY) > 0.001f)
        {
            slot.OffsetX = nextX;
            slot.OffsetY = nextY;
            slot.VelocityX = 0f;
            slot.VelocityY = 0f;
            slot.IsGestureActive = false;
            slot.IsRubberBanding = false;
            ClearAutoScroll(ref slot);
            if (!slot.IsPullAnimating)
            {
                SetAnimating(ref slot, false);
            }

            UpdatePinnedToBottom(ref slot, maxY);
            NotifyScrollbarActivity(ref slot, host);
            SyncControllerMetrics(in slot);
            CheckEndReached(ref slot);
            host?.MarkComponentDirty(slot.OwnerId);
            if (host is not null)
            {
                _ = DrainPendingEvents(host);
            }
        }
    }

    /// <summary>Adjusts vertical scroll offset directly for <c>&lt;Virtualize&gt;</c> above-viewport anchor compensation.</summary>
    internal void CompensateOffsetY(int slotIndex, float deltaY) =>
        CompensateOffsetCore(slotIndex, deltaY, horizontal: false);

    /// <summary>Adjusts horizontal scroll offset directly for <c>&lt;Virtualize Orientation="Horizontal"&gt;</c> pre-viewport anchor compensation.</summary>
    internal void CompensateOffsetX(int slotIndex, float deltaX) =>
        CompensateOffsetCore(slotIndex, deltaX, horizontal: true);

    private void CompensateOffsetCore(int slotIndex, float delta, bool horizontal)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse || !float.IsFinite(delta))
        {
            return;
        }

        ref ScrollSlot slot = ref _slots[slotIndex];
        if (horizontal)
        {
            if (!slot.AllowsX)
            {
                return;
            }

            slot.OffsetX = MathF.Max(0f, slot.OffsetX + delta);
            return;
        }

        if (!slot.AllowsY)
        {
            return;
        }

        slot.OffsetY = MathF.Max(0f, slot.OffsetY + delta);
        UpdatePinnedToBottom(ref slot, MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight));
    }

    /// <summary>
    /// Applies a native wheel or trackpad delta to (<paramref name="componentId"/>, <paramref name="stableKey"/>).
    /// Sign convention: positive <paramref name="deltaY"/> pulls content down (<c>offsetY -= deltaY</c>).
    /// </summary>
    public bool ApplyWheelDelta(
        uint componentId,
        uint stableKey,
        float deltaX,
        float deltaY,
        ScrollPhase phase,
        bool precise,
        IComponentHost host,
        out bool consumed)
    {
        consumed = false;
        int idx = Find(componentId, stableKey);
        if (idx < 0)
        {
            return false;
        }

        ref ScrollSlot slot = ref _slots[idx];
        ClearAutoScroll(ref slot);
        float safeDx = slot.AllowsX && float.IsFinite(deltaX) ? deltaX : 0f;
        float safeDy = slot.AllowsY && float.IsFinite(deltaY) ? deltaY : 0f;
        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);

        if (precise && phase != ScrollPhase.None)
        {
            if (TryApplyPullToRefreshGesture(ref slot, safeDy, phase, host, out bool pullConsumed))
            {
                consumed = pullConsumed;
                return true;
            }

            if (phase == ScrollPhase.Began)
            {
                slot.IsGestureActive = true;
                slot.IsRubberBanding = false;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                if (!slot.IsPullAnimating)
                {
                    SetAnimating(ref slot, false);
                }
            }
            else if (phase is ScrollPhase.Changed or ScrollPhase.MomentumChanged)
            {
                slot.IsGestureActive = true;
                slot.IsRubberBanding = false;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                if (!slot.IsPullAnimating)
                {
                    SetAnimating(ref slot, false);
                }
            }

            bool moved = false;
            bool allowRubberBand = PhysicsProfile == ScrollPhysicsProfile.AppleRubberBand;
            if (MathF.Abs(safeDx) > 0.0001f && maxX > 0f)
            {
                float nextX = allowRubberBand
                    ? ApplyRubberBandDelta(slot.OffsetX, -safeDx, maxX, slot.ViewportWidth)
                    : Math.Clamp(slot.OffsetX - safeDx, 0f, maxX);
                if (MathF.Abs(nextX - slot.OffsetX) > 0.0001f)
                {
                    slot.OffsetX = nextX;
                    moved = true;
                }
            }

            if (MathF.Abs(safeDy) > 0.0001f && maxY > 0f)
            {
                float nextY = allowRubberBand
                    ? ApplyRubberBandDelta(slot.OffsetY, -safeDy, maxY, slot.ViewportHeight)
                    : Math.Clamp(slot.OffsetY - safeDy, 0f, maxY);
                if (MathF.Abs(nextY - slot.OffsetY) > 0.0001f)
                {
                    slot.OffsetY = nextY;
                    moved = true;
                }
            }

            if (phase is ScrollPhase.Ended or ScrollPhase.Cancelled or ScrollPhase.MomentumEnded)
            {
                slot.IsGestureActive = false;
                if (allowRubberBand && IsOutOfBounds(in slot, maxX, maxY))
                {
                    slot.IsRubberBanding = true;
                    slot.IsTouchFling = false;
                    SetAnimating(ref slot, true);
                    moved = true;
                }
            }

            if (moved)
            {
                UpdatePinnedToBottom(ref slot, maxY);
                NotifyScrollbarActivity(ref slot, host);
                SyncControllerMetrics(in slot);
                CheckEndReached(ref slot);
                consumed = true;
                host.MarkComponentDirty(slot.OwnerId);
            }

            return moved;
        }

        // Non-phased precise smooth wheel (e.g., smooth-scroll mice without touch phases):
        // strictly clamp to [0, max] so spinning at top/bottom never overscrolls or flickers.
        if (precise)
        {
            float nextX = Math.Clamp(slot.OffsetX - safeDx, 0f, maxX);
            float nextY = Math.Clamp(slot.OffsetY - safeDy, 0f, maxY);
            bool movedX = MathF.Abs(nextX - slot.OffsetX) > 0.01f;
            bool movedY = MathF.Abs(nextY - slot.OffsetY) > 0.01f;
            slot.IsGestureActive = false;
            slot.IsRubberBanding = false;
            slot.VelocityX = 0f;
            slot.VelocityY = 0f;
            if (!slot.IsPullAnimating)
            {
                SetAnimating(ref slot, false);
            }

            if (!movedX && !movedY)
            {
                return false;
            }

            slot.OffsetX = nextX;
            slot.OffsetY = nextY;
            UpdatePinnedToBottom(ref slot, maxY);
            NotifyScrollbarActivity(ref slot, host);
            SyncControllerMetrics(in slot);
            CheckEndReached(ref slot);
            consumed = true;
            host.MarkComponentDirty(slot.OwnerId);
            return true;
        }

        // Non-precise discrete wheel: strictly clamp to [0, max] (zero top/bottom flicker, enables chaining)
        // and accumulate velocity when spinning rapidly in the same direction for fast long-list traversal.
        float stepX = -safeDx;
        float stepY = -safeDy;
        float targetX = Math.Clamp(slot.OffsetX + stepX, 0f, maxX);
        float targetY = Math.Clamp(slot.OffsetY + stepY, 0f, maxY);
        bool canMoveX = MathF.Abs(targetX - slot.OffsetX) > 0.01f;
        bool canMoveY = MathF.Abs(targetY - slot.OffsetY) > 0.01f;
        if (!canMoveX && !canMoveY)
        {
            slot.VelocityX = 0f;
            slot.VelocityY = 0f;
            slot.IsGestureActive = false;
            slot.IsRubberBanding = false;
            ClearAutoScroll(ref slot);
            if (!slot.IsPullAnimating)
            {
                SetAnimating(ref slot, false);
            }

            return false;
        }

        slot.OffsetX = targetX;
        slot.OffsetY = targetY;
        UpdatePinnedToBottom(ref slot, maxY);
        CheckEndReached(ref slot);
        slot.VelocityX = canMoveX && targetX > 0.01f && targetX < maxX - 0.01f
            ? AccumulateDiscreteVelocity(slot.VelocityX, stepX)
            : 0f;
        slot.VelocityY = canMoveY && targetY > 0.01f && targetY < maxY - 0.01f
            ? AccumulateDiscreteVelocity(slot.VelocityY, stepY)
            : 0f;
        slot.IsGestureActive = false;
        slot.IsRubberBanding = false;
        slot.IsTouchFling = false;
        SetAnimating(
            ref slot,
            slot.IsPullAnimating ||
            MathF.Abs(slot.VelocityX) > VelocityEpsilon ||
            MathF.Abs(slot.VelocityY) > VelocityEpsilon);
        NotifyScrollbarActivity(ref slot, host);
        consumed = true;
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }

    /// <summary>True while an overlay scrollbar thumb is actively being dragged.</summary>
    public bool IsDraggingThumb => _draggingSlotIndex >= 0;

    /// <summary>Begins dragging a scrollbar thumb if (<paramref name="componentId"/>, <paramref name="thumbStableKey"/>) matches an active scroll slot.</summary>
    public bool TryBeginThumbDrag(uint componentId, uint thumbStableKey, float pointerX, float pointerY)
    {
        if (componentId == 0 || thumbStableKey == 0)
        {
            return false;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (!slot.InUse || slot.OwnerId.Value != componentId)
            {
                continue;
            }

            if (GetVerticalThumbKey(slot.StableKey) == thumbStableKey)
            {
                _draggingSlotIndex = i;
                _draggingVertical = true;
                _dragStartPointer = pointerY;
                _dragStartOffset = slot.OffsetY;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                slot.IsGestureActive = false;
                slot.IsRubberBanding = false;
                ClearAutoScroll(ref slot);
                SetAnimating(ref slot, false);
                NotifyScrollbarActivity(ref slot, null);
                return true;
            }

            if (GetHorizontalThumbKey(slot.StableKey) == thumbStableKey)
            {
                _draggingSlotIndex = i;
                _draggingVertical = false;
                _dragStartPointer = pointerX;
                _dragStartOffset = slot.OffsetX;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                slot.IsGestureActive = false;
                slot.IsRubberBanding = false;
                ClearAutoScroll(ref slot);
                SetAnimating(ref slot, false);
                NotifyScrollbarActivity(ref slot, null);
                return true;
            }
        }

        return false;
    }

    /// <summary>Updates scroll offset during an active scrollbar thumb drag with 0 B GC.</summary>
    public bool TryUpdateThumbDrag(float pointerX, float pointerY, IComponentHost host)
    {
        if ((uint)_draggingSlotIndex >= (uint)_slots.Length || !_slots[_draggingSlotIndex].InUse)
        {
            _draggingSlotIndex = -1;
            return false;
        }

        ref ScrollSlot slot = ref _slots[_draggingSlotIndex];
        if (_draggingVertical)
        {
            float maxScroll = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
            float trackLen = MathF.Max(1f, slot.ViewportHeight - (ScrollbarTrackMargin * 2f));
            float ratio = slot.ContentHeight > 0f ? Math.Clamp(slot.ViewportHeight / slot.ContentHeight, 0f, 1f) : 1f;
            float thumbLen = Math.Clamp(trackLen * ratio, MathF.Min(ScrollbarMinThumbLength, trackLen), trackLen);
            float travel = MathF.Max(1f, trackLen - thumbLen);
            float deltaPx = pointerY - _dragStartPointer;
            float nextY = Math.Clamp(_dragStartOffset + ((deltaPx / travel) * maxScroll), 0f, maxScroll);
            if (MathF.Abs(nextY - slot.OffsetY) > 0.01f)
            {
                slot.OffsetY = nextY;
                UpdatePinnedToBottom(ref slot, maxScroll);
                NotifyScrollbarActivity(ref slot, host);
                host.MarkComponentDirty(slot.OwnerId);
            }

            return true;
        }
        else
        {
            float maxScroll = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
            float trackLen = MathF.Max(1f, slot.ViewportWidth - (ScrollbarTrackMargin * 2f));
            float ratio = slot.ContentWidth > 0f ? Math.Clamp(slot.ViewportWidth / slot.ContentWidth, 0f, 1f) : 1f;
            float thumbLen = Math.Clamp(trackLen * ratio, MathF.Min(ScrollbarMinThumbLength, trackLen), trackLen);
            float travel = MathF.Max(1f, trackLen - thumbLen);
            float deltaPx = pointerX - _dragStartPointer;
            float nextX = Math.Clamp(_dragStartOffset + ((deltaPx / travel) * maxScroll), 0f, maxScroll);
            if (MathF.Abs(nextX - slot.OffsetX) > 0.01f)
            {
                slot.OffsetX = nextX;
                NotifyScrollbarActivity(ref slot, host);
                host.MarkComponentDirty(slot.OwnerId);
            }

            return true;
        }
    }

    /// <summary>Ends any active scrollbar thumb drag.</summary>
    public void EndThumbDrag()
    {
        if ((uint)_draggingSlotIndex < (uint)_slots.Length && _slots[_draggingSlotIndex].InUse)
        {
            NotifyScrollbarActivity(ref _slots[_draggingSlotIndex], null);
        }

        _draggingSlotIndex = -1;
    }

    /// <summary>Scrolls the specified slot vertically by <c>directionSign * 0.85 * ViewportHeight</c> (<c>PageUp</c>/<c>PageDown</c>).</summary>
    public bool ScrollByPage(uint componentId, uint stableKey, float directionSign, IComponentHost host)
    {
        int idx = Find(componentId, stableKey);
        if (idx < 0)
        {
            return false;
        }

        ref ScrollSlot slot = ref _slots[idx];
        if (!slot.AllowsY || slot.ViewportHeight <= 0f)
        {
            return false;
        }

        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
        float pageDelta = directionSign * slot.ViewportHeight * 0.85f;
        float nextY = Math.Clamp(slot.OffsetY + pageDelta, 0f, maxY);
        if (MathF.Abs(nextY - slot.OffsetY) <= 0.01f)
        {
            return false;
        }

        slot.OffsetY = nextY;
        slot.VelocityY = 0f;
        slot.IsGestureActive = false;
        slot.IsRubberBanding = false;
        SetAnimating(ref slot, false);
        UpdatePinnedToBottom(ref slot, maxY);
        NotifyScrollbarActivity(ref slot, host);
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }

    /// <summary>
    /// Synchronizes measured viewport and content dimensions from <see cref="FrameArena.ActiveLayoutBoxes"/>
    /// after layout completes, anchoring <c>flex-col-reverse</c> scroll containers at the bottom and
    /// clamping offsets only when no gesture or rubber-band animation is active.
    /// </summary>
    public void SyncFromLayout(FrameArena arena, IComponentHost host, uint currentFrame = 0)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ReadOnlySpan<LayoutBox> boxes = arena.ActiveLayoutBoxes;
        int nodeCount = nodes.Length;

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (!slot.InUse ||
                (currentFrame != 0 && slot.VisitedFrame != currentFrame) ||
                slot.ViewportNodeIndex >= (uint)nodeCount ||
                slot.ContentNodeIndex >= (uint)nodeCount)
            {
                continue;
            }

            ref readonly ElementNode vpNode = ref nodes[(int)slot.ViewportNodeIndex];
            ref readonly LayoutBox vpBox = ref boxes[(int)slot.ViewportNodeIndex];
            ref readonly LayoutBox contentBox = ref boxes[(int)slot.ContentNodeIndex];

            // Preserve measured metrics & scroll offsets when the scroll container sits inside a
            // DisplayNone subtree (e.g., occluded <NavHost> routes or compact <SplitView> master pane).
            if (slot.HasMeasuredLayout &&
                ((vpNode.Style.Flags & StyleFlags.DisplayNone) != 0 ||
                 (vpBox.Width <= 0f && vpBox.Height <= 0f)))
            {
                continue;
            }

            float border = float.IsFinite(vpNode.Style.BorderWidth) && vpNode.Style.BorderWidth > 0f
                ? vpNode.Style.BorderWidth
                : 0f;
            float vpW = MathF.Max(0f, vpBox.Width - (border * 2f));
            float vpH = MathF.Max(0f, vpBox.Height - (border * 2f));
            float contentW = MathF.Max(vpW, contentBox.Width);
            float contentH = MathF.Max(vpH, contentBox.Height);

            float prevVpH = slot.ViewportHeight;
            float prevContentH = slot.ContentHeight;
            bool wasMeasured = slot.HasMeasuredLayout;
            float prevMaxY = wasMeasured ? MathF.Max(0f, prevContentH - prevVpH) : 0f;

            slot.ViewportWidth = vpW;
            slot.ViewportHeight = vpH;
            slot.ContentWidth = contentW;
            slot.ContentHeight = contentH;
            slot.HasMeasuredLayout = true;

            float maxX = MathF.Max(0f, contentW - vpW);
            float maxY = MathF.Max(0f, contentH - vpH);

            if (!wasMeasured &&
                slot.ScrollbarMode == ScrollbarVisibility.Always &&
                ((slot.AllowsY && contentH > vpH + 0.5f) ||
                 (slot.AllowsX && contentW > vpW + 0.5f)))
            {
                // First layout revealed scrollable overflow: dirty owner once so Frame-1 settle emits scrollbar thumb.
                host.MarkComponentDirty(slot.OwnerId);
            }

            if (slot.PendingScrollToEnd)
            {
                slot.PendingScrollToEnd = false;
                float targetX = slot.AllowsX && !slot.AllowsY ? maxX : (slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f);
                float targetY = slot.AllowsY ? maxY : 0f;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                slot.IsRubberBanding = false;
                slot.IsTouchFling = false;
                SetAnimating(ref slot, false);
                if (MathF.Abs(targetX - slot.OffsetX) > 0.01f || MathF.Abs(targetY - slot.OffsetY) > 0.01f)
                {
                    slot.OffsetX = targetX;
                    slot.OffsetY = targetY;
                    NotifyScrollbarActivity(ref slot, host);
                    host.MarkComponentDirty(slot.OwnerId);
                }

                UpdatePinnedToBottom(ref slot, maxY);
            }
            else if (TryApplyPendingControllerCommand(i, ref slot, nodes, boxes, in nodes[(int)slot.ContentNodeIndex], in contentBox, maxX, maxY, host))
            {
            }
            else if (!wasMeasured && slot.AnchorBottom)
            {
                float clampedX = slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f;
                if (MathF.Abs(clampedX - slot.OffsetX) > 0.01f || MathF.Abs(maxY - slot.OffsetY) > 0.01f)
                {
                    slot.OffsetX = clampedX;
                    slot.OffsetY = maxY;
                    host.MarkComponentDirty(slot.OwnerId);
                }

                slot.IsPinnedToBottom = true;
            }
            else if (!slot.IsGestureActive && !slot.IsAnimating && _draggingSlotIndex != i)
            {
                float clampedX = slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f;
                float targetY;
                if (slot.AnchorBottom)
                {
                    float deltaVpH = prevVpH - vpH;
                    bool metricsChanged =
                        MathF.Abs(contentH - prevContentH) > 0.01f ||
                        MathF.Abs(deltaVpH) > 0.01f;
                    if (metricsChanged)
                    {
                        bool wasPinned = slot.OffsetY >= prevMaxY - BottomPinEpsilon;
                        targetY = wasPinned
                            ? maxY
                            : Math.Clamp(slot.OffsetY + deltaVpH, 0f, maxY);
                    }
                    else
                    {
                        targetY = Math.Clamp(slot.OffsetY, 0f, maxY);
                    }
                }
                else
                {
                    targetY = slot.AllowsY ? Math.Clamp(slot.OffsetY, 0f, maxY) : 0f;
                }

                if (MathF.Abs(clampedX - slot.OffsetX) > 0.01f || MathF.Abs(targetY - slot.OffsetY) > 0.01f)
                {
                    slot.OffsetX = clampedX;
                    slot.OffsetY = targetY;
                    host.MarkComponentDirty(slot.OwnerId);
                }

                UpdatePinnedToBottom(ref slot, maxY);
            }

            SyncControllerMetrics(in slot);
            CheckEndReached(ref slot);
        }

        _ = DrainPendingEvents(host);
    }

    /// <summary>Rebases node indices and refreshes visited frames for a memoized component subtree.</summary>
    public void RebaseForComponent(ComponentId ownerId, long nodeDelta, uint currentFrame)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (!slot.InUse || slot.OwnerId.Value != ownerId.Value)
            {
                continue;
            }

            slot.VisitedFrame = currentFrame;
            if (slot.ViewportNodeIndex != ElementNode.NoneIndex)
            {
                slot.ViewportNodeIndex = (uint)((long)slot.ViewportNodeIndex + nodeDelta);
            }

            if (slot.ContentNodeIndex != ElementNode.NoneIndex)
            {
                slot.ContentNodeIndex = (uint)((long)slot.ContentNodeIndex + nodeDelta);
            }
        }
    }

    /// <summary>Prunes conditionally unrendered scroll slots whose <c>VisitedFrame</c> differs from <paramref name="currentFrame"/>.</summary>
    public void PruneUnvisited(uint currentFrame)
    {
        if (currentFrame == 0)
        {
            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (slot.InUse && slot.VisitedFrame != currentFrame)
            {
                DetachController(ref slot);
                SetAnimating(ref slot, false);
                SetScrollbarAnimating(ref slot, false);
                slot = default;
            }
        }
    }

    /// <summary>Releases all scroll slots owned by an unmounted component.</summary>
    public void ReleaseForComponent(ComponentId ownerId)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (slot.InUse && slot.OwnerId.Value == ownerId.Value)
            {
                DetachController(ref slot);
                SetAnimating(ref slot, false);
                SetScrollbarAnimating(ref slot, false);
                slot = default;
            }
        }
    }

    /// <summary>Clears all scroll state.</summary>
    public void Clear()
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].InUse)
            {
                DetachController(ref _slots[i]);
            }
        }

        Array.Clear(_slots);
        Array.Clear(_pendingEvents);
        _pendingEventCount = 0;
        _activeAnimationCount = 0;
        _activeScrollbarFadeCount = 0;
        _draggingSlotIndex = -1;
    }

    private int Find(uint ownerRawId, uint stableKey)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            if (_slots[i].InUse && _slots[i].OwnerId.Value == ownerRawId && _slots[i].StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindOrAllocate(ComponentId ownerId, uint stableKey)
    {
        int existing = Find(ownerId.Value, stableKey);
        if (existing >= 0)
        {
            return existing;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            if (!_slots[i].InUse)
            {
                _slots[i] = CreateSlot(ownerId, stableKey);
                return i;
            }
        }

        int oldLen = _slots.Length;
        Array.Resize(ref _slots, oldLen * 2);
        _slots[oldLen] = CreateSlot(ownerId, stableKey);
        return oldLen;
    }

    private static ScrollSlot CreateSlot(ComponentId ownerId, uint stableKey) => new()
    {
        InUse = true,
        OwnerId = ownerId,
        StableKey = stableKey,
        ViewportNodeIndex = ElementNode.NoneIndex,
        ContentNodeIndex = ElementNode.NoneIndex,
        PullThresholdPx = DefaultPullToRefreshThresholdPx,
        EndReachedThresholdPx = DefaultEndReachedThresholdPx,
        EndReachedArmed = true,
    };

    private void SetAnimating(ref ScrollSlot slot, bool animating)
    {
        if (slot.IsAnimating == animating)
        {
            return;
        }

        slot.IsAnimating = animating;
        _activeAnimationCount += animating ? 1 : -1;
        if (_activeAnimationCount < 0)
        {
            _activeAnimationCount = 0;
        }
    }

    private static void UpdatePinnedToBottom(ref ScrollSlot slot, float maxY)
    {
        slot.IsPinnedToBottom = slot.AnchorBottom && slot.OffsetY >= maxY - BottomPinEpsilon;
    }

    private struct ScrollSlot
    {
        public bool InUse;
        public ComponentId OwnerId;
        public uint StableKey;
        public uint ViewportNodeIndex;
        public uint ContentNodeIndex;
        public ScrollDirection Direction;
        public float OffsetX;
        public float OffsetY;
        public float VelocityX;
        public float VelocityY;
        public float ViewportWidth;
        public float ViewportHeight;
        public float ContentWidth;
        public float ContentHeight;
        public uint VisitedFrame;
        public int LastScrollToEndKey;
        public bool PendingScrollToEnd;
        public bool AnchorBottom;
        public bool IsPinnedToBottom;
        public bool HasMeasuredLayout;
        public bool IsGestureActive;
        public bool IsRubberBanding;
        public bool IsTouchFling;
        public bool IsAutoScrolling;
        public float AutoScrollVelX;
        public float AutoScrollVelY;
        public bool IsAnimating;
        public ushort EventSlotId;
        public bool EnablePullToRefresh;
        public bool IsRefreshing;
        public float PullThresholdPx;
        public float PullOffsetPx;
        public float PullVelocity;
        public bool IsPullAnimating;
        public bool HasEndReachedHandler;
        public float EndReachedThresholdPx;
        public bool EndReachedArmed;
        public float LastEndReachedContentExtent;
        public RaviaScrollController? Controller;
        public uint LastAppliedControllerVersion;
        public ScrollbarVisibility ScrollbarMode;
        public float ScrollbarOpacity;
        public float ScrollbarHoldRemaining;
        public bool IsScrollbarAnimating;
        public bool IsThumbHovered;

        public readonly bool AllowsX => Direction is ScrollDirection.Horizontal or ScrollDirection.Both;
        public readonly bool AllowsY => Direction is ScrollDirection.Vertical or ScrollDirection.Both;
    }
}
