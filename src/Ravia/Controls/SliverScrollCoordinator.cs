namespace Ravia;

/// <summary>
/// Pooled zero-GC per-<c>&lt;CustomScrollView&gt;</c> section registry tracking mounted <c>&lt;SliverSection&gt;</c>
/// bounds, predicting and resolving the active sticky section header gated strictly on
/// <c>VisitedFrame == currentFrame</c> (preventing stale fragment invocation when <c>@if</c>-guarded sections unmount),
/// and maintaining a Frame-0 estimated layout cursor for off-screen lazy sliver virtualization.
/// </summary>
public sealed class SliverScrollCoordinator
{
    private const int InitialCapacity = 16;

    private SliverSectionSlot[] _slots = new SliverSectionSlot[InitialCapacity];
    private int _count;
    private uint _currentFrame;
    private float _estimatedCursorY;
    private uint _lastActiveStickyKey;
    private float _lastVisibleStickyHeight;
    private float _lastPinTop;

    /// <summary>Current frame number passed into <see cref="BeginFrame"/>.</summary>
    public uint CurrentFrame => _currentFrame;

    /// <summary>Current Frame-0 estimated vertical cursor in <c>contentNode</c> space.</summary>
    public float EstimatedCursorY => _estimatedCursorY;

    /// <summary>Number of currently registered sections in this coordinator.</summary>
    public int SectionCount => _count;

    /// <summary>Resets per-frame cursor state at the start of <c>&lt;CustomScrollView&gt;</c>'s render pass.</summary>
    public void BeginFrame(uint currentFrame)
    {
        _currentFrame = currentFrame;
        _estimatedCursorY = 0f;
    }

    /// <summary>Advances the Frame-0 estimated vertical cursor in <c>contentNode</c> space (0 B GC).</summary>
    public float AdvanceEstimatedCursor(float extent)
    {
        float start = _estimatedCursorY;
        if (float.IsFinite(extent) && extent > 0f)
        {
            _estimatedCursorY += extent;
        }

        return start;
    }

    /// <summary>
    /// Predicts the active sticky header key, visible sticky band height, and vertical push-out offset
    /// from previous-frame settled section bounds before <c>ChildContent</c> executes.
    /// </summary>
    public void PredictActiveSticky(
        float bodyScrollY,
        out uint activeKey,
        out float visibleStickyHeight,
        out float pinTop)
    {
        ResolveCore(
            requireCurrentFrame: false,
            currentFrame: _currentFrame,
            bodyScrollY: bodyScrollY,
            out activeKey,
            out visibleStickyHeight,
            out pinTop,
            out _,
            out _);
    }

    /// <summary>
    /// Registers or updates a mounted <c>&lt;SliverSection&gt;</c> for the active frame, stamping
    /// <c>VisitedFrame = currentFrame</c> and returning whether this section is currently hoisted into the sticky band.
    /// </summary>
    public bool RegisterSection(in SliverSectionRegistration registration, uint predictedActiveStickyKey)
    {
        int idx = FindOrAddSlot(registration.SectionKey);
        ref SliverSectionSlot slot = ref _slots[idx];
        slot.SectionKey = registration.SectionKey;
        slot.OwnerId = registration.OwnerId;
        slot.HeaderFragment = registration.HeaderFragment;
        slot.HeaderHeight = float.IsFinite(registration.HeaderHeight) && registration.HeaderHeight > 0f
            ? registration.HeaderHeight
            : 0f;
        slot.Sticky = registration.Sticky;
        slot.VisitedFrame = _currentFrame;

        if (float.IsFinite(registration.MeasuredStartY) &&
            float.IsFinite(registration.MeasuredEndY) &&
            registration.MeasuredEndY >= registration.MeasuredStartY)
        {
            slot.HasMeasuredBounds = true;
            slot.MeasuredStartY = registration.MeasuredStartY;
            slot.MeasuredEndY = registration.MeasuredEndY;
        }
        else if (!slot.HasMeasuredBounds)
        {
            slot.MeasuredStartY = _estimatedCursorY;
            slot.MeasuredEndY = _estimatedCursorY + slot.HeaderHeight;
        }

        return slot.Sticky &&
            slot.HeaderHeight > 0f &&
            slot.HeaderFragment.HasValue &&
            predictedActiveStickyKey == slot.SectionKey;
    }

    /// <summary>Updates a section's measured content-space bounds after layout settles.</summary>
    public void UpdateMeasuredBounds(uint sectionKey, float startY, float endY)
    {
        int idx = FindSlot(sectionKey);
        if (idx < 0 || !float.IsFinite(startY) || !float.IsFinite(endY) || endY < startY)
        {
            return;
        }

        ref SliverSectionSlot slot = ref _slots[idx];
        slot.HasMeasuredBounds = true;
        slot.MeasuredStartY = startY;
        slot.MeasuredEndY = endY;
    }

    /// <summary>
    /// Resolves the active sticky section strictly from sections whose <c>VisitedFrame == currentFrame</c>
    /// (invoked after <c>ChildContent</c> executes inside the <c>ColumnReverse</c> body area so conditionally
    /// unmounted <c>@if</c> sections are never invoked with stale fragments). Also prunes unvisited slots.
    /// </summary>
    public bool ResolveActiveStickyForCurrentFrame(
        uint currentFrame,
        float bodyScrollY,
        out uint activeKey,
        out float visibleStickyHeight,
        out float pinTop,
        out RenderFragment headerFragment,
        out ComponentId headerOwnerId,
        out bool stickySelectionChanged)
    {
        PruneUnvisited(currentFrame);

        bool found = ResolveCore(
            requireCurrentFrame: true,
            currentFrame: currentFrame,
            bodyScrollY: bodyScrollY,
            out activeKey,
            out visibleStickyHeight,
            out pinTop,
            out headerFragment,
            out headerOwnerId);

        stickySelectionChanged =
            activeKey != _lastActiveStickyKey ||
            MathF.Abs(visibleStickyHeight - _lastVisibleStickyHeight) > 0.25f ||
            MathF.Abs(pinTop - _lastPinTop) > 0.25f;

        _lastActiveStickyKey = activeKey;
        _lastVisibleStickyHeight = visibleStickyHeight;
        _lastPinTop = pinTop;
        return found;
    }

    /// <summary>Removes a section slot immediately when its owning <c>&lt;SliverSection&gt;</c> unmounts.</summary>
    public void UnregisterSection(uint sectionKey)
    {
        int idx = FindSlot(sectionKey);
        if (idx < 0)
        {
            return;
        }

        RemoveAtSwapOrShift(idx);
    }

    /// <summary>Clears all registered section state.</summary>
    public void Clear()
    {
        Array.Clear(_slots, 0, _count);
        _count = 0;
        _estimatedCursorY = 0f;
        _lastActiveStickyKey = 0u;
        _lastVisibleStickyHeight = 0f;
        _lastPinTop = 0f;
    }

    private bool ResolveCore(
        bool requireCurrentFrame,
        uint currentFrame,
        float bodyScrollY,
        out uint activeKey,
        out float visibleStickyHeight,
        out float pinTop,
        out RenderFragment headerFragment,
        out ComponentId headerOwnerId)
    {
        activeKey = 0u;
        visibleStickyHeight = 0f;
        pinTop = 0f;
        headerFragment = default;
        headerOwnerId = default;

        if (!float.IsFinite(bodyScrollY) || bodyScrollY <= 0.01f || _count == 0)
        {
            return false;
        }

        // Find the last sticky section whose start <= bodyScrollY and whose bottom still extends past bodyScrollY.
        int activeIdx = -1;
        float activeStart = float.NegativeInfinity;

        for (int i = 0; i < _count; i++)
        {
            ref readonly SliverSectionSlot s = ref _slots[i];
            if (!s.Sticky || s.HeaderHeight <= 0f || !s.HeaderFragment.HasValue || !s.HasMeasuredBounds)
            {
                continue;
            }

            if (requireCurrentFrame && currentFrame != 0u && s.VisitedFrame != currentFrame)
            {
                continue;
            }

            if (s.MeasuredStartY <= bodyScrollY + 0.01f && s.MeasuredEndY > bodyScrollY + 0.01f)
            {
                if (s.MeasuredStartY >= activeStart)
                {
                    activeStart = s.MeasuredStartY;
                    activeIdx = i;
                }
            }
        }

        if (activeIdx < 0)
        {
            return false;
        }

        ref readonly SliverSectionSlot active = ref _slots[activeIdx];
        float headerH = active.HeaderHeight;
        float remainingInSection = active.MeasuredEndY - bodyScrollY;

        // Also check whether the next section begins before active.MeasuredEndY to guarantee smooth push-out.
        float nextBoundary = active.MeasuredEndY;
        for (int i = 0; i < _count; i++)
        {
            if (i == activeIdx)
            {
                continue;
            }

            ref readonly SliverSectionSlot candidate = ref _slots[i];
            if (!candidate.HasMeasuredBounds)
            {
                continue;
            }

            if (requireCurrentFrame && currentFrame != 0u && candidate.VisitedFrame != currentFrame)
            {
                continue;
            }

            if (candidate.MeasuredStartY > active.MeasuredStartY &&
                candidate.MeasuredStartY < nextBoundary)
            {
                nextBoundary = candidate.MeasuredStartY;
            }
        }

        float effectiveRemaining = MathF.Min(remainingInSection, nextBoundary - bodyScrollY);
        if (effectiveRemaining <= 0.01f)
        {
            return false;
        }

        activeKey = active.SectionKey;
        headerFragment = active.HeaderFragment;
        headerOwnerId = active.OwnerId;

        if (effectiveRemaining < headerH)
        {
            visibleStickyHeight = MathF.Max(0f, effectiveRemaining);
            pinTop = visibleStickyHeight - headerH; // negative upward push-out translation
        }
        else
        {
            visibleStickyHeight = headerH;
            pinTop = 0f;
        }

        return true;
    }

    private void PruneUnvisited(uint currentFrame)
    {
        if (currentFrame == 0u)
        {
            return;
        }

        for (int i = _count - 1; i >= 0; i--)
        {
            if (_slots[i].VisitedFrame != currentFrame)
            {
                RemoveAtSwapOrShift(i);
            }
        }
    }

    private int FindSlot(uint sectionKey)
    {
        for (int i = 0; i < _count; i++)
        {
            if (_slots[i].SectionKey == sectionKey)
            {
                return i;
            }
        }

        return -1;
    }

    private int FindOrAddSlot(uint sectionKey)
    {
        int existing = FindSlot(sectionKey);
        if (existing >= 0)
        {
            return existing;
        }

        if (_count == _slots.Length)
        {
            Array.Resize(ref _slots, _slots.Length * 2);
        }

        return _count++;
    }

    private void RemoveAtSwapOrShift(int idx)
    {
        int last = _count - 1;
        for (int j = idx; j < last; j++)
        {
            _slots[j] = _slots[j + 1];
        }

        _slots[last] = default;
        _count = last;
    }

    private struct SliverSectionSlot
    {
        public uint SectionKey;
        public ComponentId OwnerId;
        public RenderFragment HeaderFragment;
        public float HeaderHeight;
        public bool Sticky;
        public bool HasMeasuredBounds;
        public float MeasuredStartY;
        public float MeasuredEndY;
        public uint VisitedFrame;
    }
}
