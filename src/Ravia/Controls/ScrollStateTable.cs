namespace Ravia;

/// <summary>Scroll axis configuration for <c>&lt;ScrollView&gt;</c>.</summary>
public enum ScrollDirection : byte
{
    /// <summary>Vertical scrolling only (default).</summary>
    Vertical = 0,

    /// <summary>Horizontal scrolling only.</summary>
    Horizontal = 1,

    /// <summary>Both vertical and horizontal scrolling.</summary>
    Both = 2,
}

/// <summary>Trackpad/touch gesture phase decoded from native OS scroll events.</summary>
public enum ScrollPhase : byte
{
    /// <summary>Non-phased / discrete mouse-wheel scroll delta.</summary>
    None = 0,

    /// <summary>Gesture touch began (cancels any active rubber-band snap-back).</summary>
    Began = 1,

    /// <summary>Active gesture movement.</summary>
    Changed = 2,

    /// <summary>Gesture finger lifted (arms snap-back if overscrolled).</summary>
    Ended = 3,

    /// <summary>Gesture cancelled (arms snap-back if overscrolled).</summary>
    Cancelled = 4,

    /// <summary>OS-driven momentum continuation.</summary>
    MomentumChanged = 5,

    /// <summary>OS-driven momentum completed (arms snap-back if overscrolled).</summary>
    MomentumEnded = 6,
}

/// <summary>
/// Pre-allocated zero-GC scroll state table owned by <see cref="ComponentHost"/> managing scroll offsets,
/// layout-synced viewport/content metrics, nested wheel chaining, macOS rubber-band snap-back, and
/// discrete-wheel smooth deceleration with automatic 0.0% idle sleep on settle.
/// </summary>
public sealed class ScrollStateTable
{
    private const int InitialCapacity = 32;
    private const float MaxSubStep = 1f / 240f;
    private const float RubberBandStiffness = 280f;
    private const float RubberBandDamping = 30f;
    private const float DiscreteDecelRate = 8f;
    private const float MaxDiscreteVelocity = 14_000f;
    private const float PositionEpsilon = 0.25f;
    private const float VelocityEpsilon = 2f;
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

    /// <summary>Computes the deterministic stable key for a <c>&lt;ScrollView&gt;</c>'s vertical scrollbar thumb.</summary>
    internal static uint GetVerticalThumbKey(uint scrollStableKey) =>
        scrollStableKey == 0 ? 0u : RaviaKeys.Combine(scrollStableKey, VerticalThumbKeySalt);

    /// <summary>Computes the deterministic stable key for a <c>&lt;ScrollView&gt;</c>'s horizontal scrollbar thumb.</summary>
    internal static uint GetHorizontalThumbKey(uint scrollStableKey) =>
        scrollStableKey == 0 ? 0u : RaviaKeys.Combine(scrollStableKey, HorizontalThumbKeySalt);

    /// <summary>True while at least one scroll slot has active momentum or rubber-band snap-back motion.</summary>
    public bool HasActiveAnimations => _activeAnimationCount > 0;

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
        out bool isAnimating)
    {
        int idx = FindOrAllocate(ownerId, stableKey);
        ref ScrollSlot slot = ref _slots[idx];
        slot.Direction = direction;
        slot.VisitedFrame = currentFrame;
        if (!slot.HasMeasuredLayout)
        {
            slot.ViewportWidth = float.IsFinite(arenaLogicalWidth) && arenaLogicalWidth > 0f ? arenaLogicalWidth : 0f;
            slot.ViewportHeight = float.IsFinite(arenaLogicalHeight) && arenaLogicalHeight > 0f ? arenaLogicalHeight : 0f;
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
            SetAnimating(ref slot, false);
            host?.MarkComponentDirty(slot.OwnerId);
        }
    }

    /// <summary>Adjusts vertical scroll offset directly for <c>&lt;Virtualize&gt;</c> above-viewport anchor compensation.</summary>
    internal void CompensateOffsetY(int slotIndex, float deltaY)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse || !float.IsFinite(deltaY))
        {
            return;
        }

        ref ScrollSlot slot = ref _slots[slotIndex];
        if (!slot.AllowsY)
        {
            return;
        }

        slot.OffsetY = MathF.Max(0f, slot.OffsetY + deltaY);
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
        float safeDx = slot.AllowsX && float.IsFinite(deltaX) ? deltaX : 0f;
        float safeDy = slot.AllowsY && float.IsFinite(deltaY) ? deltaY : 0f;
        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);

        if (precise && phase != ScrollPhase.None)
        {
            if (phase == ScrollPhase.Began)
            {
                slot.IsGestureActive = true;
                slot.IsRubberBanding = false;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                SetAnimating(ref slot, false);
            }
            else if (phase is ScrollPhase.Changed or ScrollPhase.MomentumChanged)
            {
                slot.IsGestureActive = true;
                slot.IsRubberBanding = false;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                SetAnimating(ref slot, false);
            }

            bool moved = false;
            if (MathF.Abs(safeDx) > 0.0001f && maxX > 0f)
            {
                float nextX = ApplyRubberBandDelta(slot.OffsetX, -safeDx, maxX, slot.ViewportWidth);
                if (MathF.Abs(nextX - slot.OffsetX) > 0.0001f)
                {
                    slot.OffsetX = nextX;
                    moved = true;
                }
            }

            if (MathF.Abs(safeDy) > 0.0001f && maxY > 0f)
            {
                float nextY = ApplyRubberBandDelta(slot.OffsetY, -safeDy, maxY, slot.ViewportHeight);
                if (MathF.Abs(nextY - slot.OffsetY) > 0.0001f)
                {
                    slot.OffsetY = nextY;
                    moved = true;
                }
            }

            if (phase is ScrollPhase.Ended or ScrollPhase.Cancelled or ScrollPhase.MomentumEnded)
            {
                slot.IsGestureActive = false;
                if (IsOutOfBounds(in slot, maxX, maxY))
                {
                    slot.IsRubberBanding = true;
                    SetAnimating(ref slot, true);
                    moved = true;
                }
            }

            if (moved)
            {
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
            SetAnimating(ref slot, false);
            if (!movedX && !movedY)
            {
                return false;
            }

            slot.OffsetX = nextX;
            slot.OffsetY = nextY;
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
            SetAnimating(ref slot, false);
            return false;
        }

        slot.OffsetX = targetX;
        slot.OffsetY = targetY;
        slot.VelocityX = canMoveX && targetX > 0.01f && targetX < maxX - 0.01f
            ? AccumulateDiscreteVelocity(slot.VelocityX, stepX)
            : 0f;
        slot.VelocityY = canMoveY && targetY > 0.01f && targetY < maxY - 0.01f
            ? AccumulateDiscreteVelocity(slot.VelocityY, stepY)
            : 0f;
        slot.IsGestureActive = false;
        slot.IsRubberBanding = false;
        SetAnimating(ref slot, MathF.Abs(slot.VelocityX) > VelocityEpsilon || MathF.Abs(slot.VelocityY) > VelocityEpsilon);
        consumed = true;
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }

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
                SetAnimating(ref slot, false);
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
                SetAnimating(ref slot, false);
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
                host.MarkComponentDirty(slot.OwnerId);
            }

            return true;
        }
    }

    /// <summary>Ends any active scrollbar thumb drag.</summary>
    public void EndThumbDrag()
    {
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
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }

    /// <summary>
    /// Synchronizes measured viewport and content dimensions from <see cref="FrameArena.ActiveLayoutBoxes"/>
    /// after layout completes, clamping offsets only when no gesture or rubber-band animation is active.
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

            float border = float.IsFinite(vpNode.Style.BorderWidth) && vpNode.Style.BorderWidth > 0f
                ? vpNode.Style.BorderWidth
                : 0f;
            float vpW = MathF.Max(0f, vpBox.Width - (border * 2f));
            float vpH = MathF.Max(0f, vpBox.Height - (border * 2f));
            float contentW = MathF.Max(vpW, contentBox.Width);
            float contentH = MathF.Max(vpH, contentBox.Height);

            bool wasMeasured = slot.HasMeasuredLayout;
            slot.ViewportWidth = vpW;
            slot.ViewportHeight = vpH;
            slot.ContentWidth = contentW;
            slot.ContentHeight = contentH;
            slot.HasMeasuredLayout = true;

            if (!wasMeasured &&
                ((slot.AllowsY && contentH > vpH + 0.5f) ||
                 (slot.AllowsX && contentW > vpW + 0.5f)))
            {
                // First layout revealed scrollable overflow: dirty owner once so Frame-1 settle emits scrollbar thumb.
                host.MarkComponentDirty(slot.OwnerId);
            }

            if (!slot.IsGestureActive && !slot.IsAnimating)
            {
                float maxX = MathF.Max(0f, contentW - vpW);
                float maxY = MathF.Max(0f, contentH - vpH);
                float clampedX = slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f;
                float clampedY = slot.AllowsY ? Math.Clamp(slot.OffsetY, 0f, maxY) : 0f;
                if (MathF.Abs(clampedX - slot.OffsetX) > 0.01f || MathF.Abs(clampedY - slot.OffsetY) > 0.01f)
                {
                    slot.OffsetX = clampedX;
                    slot.OffsetY = clampedY;
                    host.MarkComponentDirty(slot.OwnerId);
                }
            }
        }
    }

    /// <summary>Advances active scroll deceleration and rubber-band snap-back springs, returning <c>true</c> if any slot stepped.</summary>
    public bool Step(float deltaTimeSeconds, IComponentHost host)
    {
        if (_activeAnimationCount == 0 || !float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return false;
        }

        float dt = Math.Clamp(deltaTimeSeconds, 0f, 0.05f);
        bool anyStepped = false;

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (!slot.InUse || !slot.IsAnimating)
            {
                continue;
            }

            float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
            float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
            float remaining = dt;

            while (remaining > 0f)
            {
                float subDt = MathF.Min(remaining, MaxSubStep);
                remaining -= subDt;

                if (slot.IsRubberBanding)
                {
                    StepRubberAxis(ref slot.OffsetX, ref slot.VelocityX, 0f, maxX, subDt);
                    StepRubberAxis(ref slot.OffsetY, ref slot.VelocityY, 0f, maxY, subDt);
                }
                else
                {
                    float decay = MathF.Exp(-DiscreteDecelRate * subDt);
                    slot.OffsetX = Math.Clamp(slot.OffsetX + (slot.VelocityX * subDt), 0f, maxX);
                    slot.OffsetY = Math.Clamp(slot.OffsetY + (slot.VelocityY * subDt), 0f, maxY);
                    slot.VelocityX *= decay;
                    slot.VelocityY *= decay;
                    if (slot.OffsetX <= 0f || slot.OffsetX >= maxX)
                    {
                        slot.VelocityX = 0f;
                    }

                    if (slot.OffsetY <= 0f || slot.OffsetY >= maxY)
                    {
                        slot.VelocityY = 0f;
                    }
                }
            }

            bool settledX = !slot.AllowsX || (
                slot.OffsetX >= -PositionEpsilon &&
                slot.OffsetX <= maxX + PositionEpsilon &&
                MathF.Abs(slot.VelocityX) <= VelocityEpsilon);
            bool settledY = !slot.AllowsY || (
                slot.OffsetY >= -PositionEpsilon &&
                slot.OffsetY <= maxY + PositionEpsilon &&
                MathF.Abs(slot.VelocityY) <= VelocityEpsilon);

            if (settledX && settledY)
            {
                slot.OffsetX = slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f;
                slot.OffsetY = slot.AllowsY ? Math.Clamp(slot.OffsetY, 0f, maxY) : 0f;
                slot.VelocityX = 0f;
                slot.VelocityY = 0f;
                slot.IsRubberBanding = false;
                SetAnimating(ref slot, false);
            }

            host.MarkComponentDirty(slot.OwnerId);
            anyStepped = true;
        }

        return anyStepped;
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
                SetAnimating(ref slot, false);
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
                SetAnimating(ref slot, false);
                slot = default;
            }
        }
    }

    /// <summary>Clears all scroll state.</summary>
    public void Clear()
    {
        Array.Clear(_slots);
        _activeAnimationCount = 0;
        _draggingSlotIndex = -1;
    }

    private static float AccumulateDiscreteVelocity(float currentVelocity, float stepPx)
    {
        float impulse = stepPx * 10f;
        float combined = currentVelocity != 0f && MathF.Sign(currentVelocity) == MathF.Sign(stepPx)
            ? (currentVelocity * 1.3f) + impulse
            : impulse;
        return Math.Clamp(combined, -MaxDiscreteVelocity, MaxDiscreteVelocity);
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

    private static float ApplyRubberBandDelta(float current, float delta, float maxScroll, float viewport)
    {
        float next = current + delta;
        if (next >= 0f && next <= maxScroll)
        {
            return next;
        }

        float overscroll = next < 0f ? -next : next - maxScroll;
        float vp = MathF.Max(1f, viewport);
        float damped = delta * (0.55f / (1f + (overscroll / vp)));
        return current + damped;
    }

    private static bool IsOutOfBounds(in ScrollSlot slot, float maxX, float maxY) =>
        (slot.AllowsX && (slot.OffsetX < -0.01f || slot.OffsetX > maxX + 0.01f)) ||
        (slot.AllowsY && (slot.OffsetY < -0.01f || slot.OffsetY > maxY + 0.01f));

    private static void StepRubberAxis(ref float offset, ref float velocity, float min, float max, float subDt)
    {
        float target = Math.Clamp(offset, min, max);
        float displacement = offset - target;
        float acc = (-RubberBandStiffness * displacement) - (RubberBandDamping * velocity);
        velocity += acc * subDt;
        offset += velocity * subDt;
        if (!float.IsFinite(offset) || !float.IsFinite(velocity))
        {
            offset = target;
            velocity = 0f;
        }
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
        public bool HasMeasuredLayout;
        public bool IsGestureActive;
        public bool IsRubberBanding;
        public bool IsAnimating;

        public readonly bool AllowsX => Direction is ScrollDirection.Horizontal or ScrollDirection.Both;
        public readonly bool AllowsY => Direction is ScrollDirection.Vertical or ScrollDirection.Both;
    }
}
