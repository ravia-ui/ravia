namespace Ravia;

public sealed partial class ScrollStateTable
{
    /// <summary>Default downward pull distance (logical points) required to trigger pull-to-refresh.</summary>
    public const float DefaultPullToRefreshThresholdPx = 64f;

    /// <summary>Held pull indicator offset (logical points) while <c>IsRefreshing</c> is active.</summary>
    public const float RefreshingHoldOffsetPx = 44f;

    /// <summary>Default remaining scroll distance (logical points) from the end that triggers <c>OnEndReached</c>.</summary>
    public const float DefaultEndReachedThresholdPx = 120f;

    private const float PullSpringStiffness = 280f;
    private const float PullSpringDamping = 30f;
    private const float PullPositionEpsilon = 0.25f;
    private const float PullVelocityEpsilon = 2f;
    private const uint RefreshSpinKeySalt = 0x52465348u; // 'RFSH'

    private struct PendingScrollEvent
    {
        public ComponentId OwnerId;
        public ushort EventSlotId;
        public uint NodeIndex;
        public uint StableKey;
        public UiEventKind Kind;
    }

    private PendingScrollEvent[] _pendingEvents = new PendingScrollEvent[16];
    private PendingScrollEvent[] _pendingDrainScratch = new PendingScrollEvent[16];
    private int _pendingEventCount;

    /// <summary>Computes a deterministic animation key for a <c>&lt;ScrollView&gt;</c>'s refresh spinner.</summary>
    internal static uint GetRefreshSpinKey(uint scrollStableKey) =>
        scrollStableKey == 0 ? 0u : RaviaKeys.Combine(scrollStableKey, RefreshSpinKeySalt);

    /// <summary>
    /// Configures pull-to-refresh and infinite-scroll (<c>OnEndReached</c>) parameters on <paramref name="slotIndex"/>
    /// with zero GC allocation and returns current pull offset/progress for rendering the refresh indicator.
    /// </summary>
    internal void ConfigureRefreshAndPaging(
        int slotIndex,
        ushort eventSlotId,
        bool enablePullToRefresh,
        bool isRefreshing,
        float pullThresholdPx,
        bool hasEndReachedHandler,
        float endReachedThresholdPx,
        out float pullOffsetPx,
        out float pullThresholdOut)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            pullOffsetPx = 0f;
            pullThresholdOut = DefaultPullToRefreshThresholdPx;
            return;
        }

        ref ScrollSlot slot = ref _slots[slotIndex];
        slot.EventSlotId = eventSlotId;

        float safePullThresh = float.IsFinite(pullThresholdPx) && pullThresholdPx > 8f
            ? pullThresholdPx
            : DefaultPullToRefreshThresholdPx;
        float safeEndThresh = float.IsFinite(endReachedThresholdPx) && endReachedThresholdPx >= 0f
            ? endReachedThresholdPx
            : DefaultEndReachedThresholdPx;

        bool wasRefreshing = slot.IsRefreshing;
        bool effectivePull = enablePullToRefresh && slot.AllowsY && !slot.AnchorBottom;
        slot.EnablePullToRefresh = effectivePull;
        slot.PullThresholdPx = safePullThresh;
        slot.IsRefreshing = effectivePull && isRefreshing;
        slot.HasEndReachedHandler = hasEndReachedHandler && eventSlotId != ElementNode.NoEventSlot;
        slot.EndReachedThresholdPx = safeEndThresh;

        if (!effectivePull)
        {
            slot.PullOffsetPx = 0f;
            slot.PullVelocity = 0f;
            slot.IsPullAnimating = false;
        }
        else if (slot.IsRefreshing && !wasRefreshing && !slot.IsGestureActive)
        {
            // Programmatic IsRefreshing = true smoothly opens to the held offset.
            if (MathF.Abs(slot.PullOffsetPx - RefreshingHoldOffsetPx) > PullPositionEpsilon)
            {
                slot.IsPullAnimating = true;
                SetAnimating(ref slot, true);
            }
        }
        else if (wasRefreshing && !slot.IsRefreshing)
        {
            // Refresh completed: spring back cleanly to 0 pt.
            if (slot.PullOffsetPx > PullPositionEpsilon)
            {
                slot.IsPullAnimating = true;
                SetAnimating(ref slot, true);
            }
            else
            {
                slot.PullOffsetPx = 0f;
                slot.PullVelocity = 0f;
                slot.IsPullAnimating = false;
            }
        }

        pullOffsetPx = slot.PullOffsetPx;
        pullThresholdOut = slot.PullThresholdPx;
    }

    /// <summary>
    /// Reads current pull-to-refresh offset and refreshing state for (<paramref name="ownerId"/>, <paramref name="stableKey"/>).
    /// </summary>
    public bool TryGetPullState(ComponentId ownerId, uint stableKey, out float pullOffsetPx, out bool isRefreshing)
    {
        int idx = Find(ownerId.Value, stableKey);
        if (idx < 0)
        {
            pullOffsetPx = 0f;
            isRefreshing = false;
            return false;
        }

        pullOffsetPx = _slots[idx].PullOffsetPx;
        isRefreshing = _slots[idx].IsRefreshing;
        return true;
    }

    /// <summary>
    /// Drains all queued <see cref="UiEventKind.ScrollRefresh"/> and <see cref="UiEventKind.ScrollEndReached"/>
    /// events into <paramref name="host"/> with zero steady-state GC allocation.
    /// </summary>
    public bool DrainPendingEvents(IComponentHost host)
    {
        int count = _pendingEventCount;
        if (count == 0)
        {
            return false;
        }

        if (_pendingDrainScratch.Length < count)
        {
            _pendingDrainScratch = new PendingScrollEvent[_pendingEvents.Length];
        }

        _pendingEvents.AsSpan(0, count).CopyTo(_pendingDrainScratch);
        Array.Clear(_pendingEvents, 0, count);
        _pendingEventCount = 0;

        bool anyDispatched = false;
        try
        {
            for (int i = 0; i < count; i++)
            {
                ref readonly PendingScrollEvent ev = ref _pendingDrainScratch[i];
                if (ev.OwnerId.IsValid && ev.EventSlotId != ElementNode.NoEventSlot)
                {
                    anyDispatched |= host.DispatchEvent(
                        ev.OwnerId,
                        ev.EventSlotId,
                        new UiEvent(ev.Kind, nodeIndex: ev.NodeIndex, stableKey: ev.StableKey));
                }
            }
        }
        finally
        {
            Array.Clear(_pendingDrainScratch, 0, count);
        }

        return anyDispatched;
    }

    private bool TryApplyPullToRefreshGesture(
        ref ScrollSlot slot,
        float safeDy,
        ScrollPhase phase,
        IComponentHost host,
        out bool consumed)
    {
        consumed = false;
        if (!slot.EnablePullToRefresh)
        {
            return false;
        }

        if (phase is ScrollPhase.Ended or ScrollPhase.Cancelled or ScrollPhase.MomentumEnded)
        {
            if (slot.PullOffsetPx <= 0.01f && !slot.IsPullAnimating)
            {
                return false;
            }

            slot.IsGestureActive = false;
            if (phase == ScrollPhase.Ended &&
                !slot.IsRefreshing &&
                slot.PullOffsetPx >= slot.PullThresholdPx)
            {
                slot.IsRefreshing = true;
                EnqueuePendingEvent(slot.OwnerId, slot.EventSlotId, slot.ViewportNodeIndex, slot.StableKey, UiEventKind.ScrollRefresh);
            }

            slot.IsPullAnimating = true;
            SetAnimating(ref slot, true);
            host.MarkComponentDirty(slot.OwnerId);
            consumed = true;
            return true;
        }

        // Only engage pull-to-refresh during active finger/trackpad drags at the top of the scroll container.
        if (phase is ScrollPhase.MomentumChanged)
        {
            return false;
        }

        bool pullingDownAtTop = slot.OffsetY <= 0.01f && safeDy > 0.0001f;
        bool retractingActivePull = slot.PullOffsetPx > 0.01f && safeDy < -0.0001f;
        if (!pullingDownAtTop && !retractingActivePull)
        {
            return false;
        }

        slot.IsGestureActive = true;
        slot.IsPullAnimating = false;
        slot.PullVelocity = 0f;
        slot.OffsetY = 0f;

        float maxPull = slot.PullThresholdPx * 2.2f;
        float nextPull;
        if (safeDy > 0f)
        {
            float ratio = Math.Clamp(slot.PullOffsetPx / MathF.Max(1f, maxPull), 0f, 1f);
            float resistance = 0.55f * (1f - (ratio * 0.65f));
            nextPull = Math.Clamp(slot.PullOffsetPx + (safeDy * resistance), 0f, maxPull);
        }
        else
        {
            nextPull = MathF.Max(0f, slot.PullOffsetPx + safeDy);
        }

        if (MathF.Abs(nextPull - slot.PullOffsetPx) > 0.0001f)
        {
            slot.PullOffsetPx = nextPull;
            host.MarkComponentDirty(slot.OwnerId);
        }

        consumed = true;
        return true;
    }

    private static bool StepPullToRefreshSpring(ref ScrollSlot slot, float subDt)
    {
        if (!slot.IsPullAnimating)
        {
            return false;
        }

        float target = slot.IsRefreshing ? RefreshingHoldOffsetPx : 0f;
        float displacement = slot.PullOffsetPx - target;
        float accel = (-PullSpringStiffness * displacement) - (PullSpringDamping * slot.PullVelocity);
        slot.PullVelocity += accel * subDt;
        slot.PullOffsetPx = MathF.Max(0f, slot.PullOffsetPx + (slot.PullVelocity * subDt));

        if (MathF.Abs(slot.PullOffsetPx - target) <= PullPositionEpsilon &&
            MathF.Abs(slot.PullVelocity) <= PullVelocityEpsilon)
        {
            slot.PullOffsetPx = target;
            slot.PullVelocity = 0f;
            slot.IsPullAnimating = false;
        }

        return true;
    }

    private void CheckEndReached(ref ScrollSlot slot)
    {
        if (!slot.HasEndReachedHandler || !slot.HasMeasuredLayout || slot.EventSlotId == ElementNode.NoEventSlot)
        {
            return;
        }

        bool useVertical = slot.AllowsY;
        float contentExtent = useVertical ? slot.ContentHeight : slot.ContentWidth;
        float viewportExtent = useVertical ? slot.ViewportHeight : slot.ViewportWidth;
        float offset = useVertical ? slot.OffsetY : slot.OffsetX;
        float maxScroll = contentExtent - viewportExtent;
        if (maxScroll <= 0.5f)
        {
            return;
        }

        float remaining = maxScroll - offset;
        float threshold = slot.EndReachedThresholdPx;

        if (!slot.EndReachedArmed)
        {
            if (contentExtent > slot.LastEndReachedContentExtent + 1f ||
                remaining > MathF.Max(threshold * 1.5f, threshold + 16f))
            {
                slot.EndReachedArmed = true;
            }
            else
            {
                return;
            }
        }

        if (remaining <= threshold)
        {
            slot.EndReachedArmed = false;
            slot.LastEndReachedContentExtent = contentExtent;
            EnqueuePendingEvent(
                slot.OwnerId,
                slot.EventSlotId,
                slot.ViewportNodeIndex,
                slot.StableKey,
                UiEventKind.ScrollEndReached);
        }
    }

    private void EnqueuePendingEvent(
        ComponentId ownerId,
        ushort eventSlotId,
        uint nodeIndex,
        uint stableKey,
        UiEventKind kind)
    {
        if (!ownerId.IsValid || eventSlotId == ElementNode.NoEventSlot)
        {
            return;
        }

        for (int i = 0; i < _pendingEventCount; i++)
        {
            ref readonly PendingScrollEvent existing = ref _pendingEvents[i];
            if (existing.OwnerId.Value == ownerId.Value &&
                existing.StableKey == stableKey &&
                existing.Kind == kind)
            {
                return;
            }
        }

        if (_pendingEventCount == _pendingEvents.Length)
        {
            Array.Resize(ref _pendingEvents, _pendingEvents.Length * 2);
        }

        _pendingEvents[_pendingEventCount++] = new PendingScrollEvent
        {
            OwnerId = ownerId,
            EventSlotId = eventSlotId,
            NodeIndex = nodeIndex,
            StableKey = stableKey,
            Kind = kind,
        };
    }
}
