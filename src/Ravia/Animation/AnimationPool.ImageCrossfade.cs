namespace Ravia;

public sealed partial class AnimationPool
{
    private const double ImageCrossfadeSettleThreshold = 0.9995;

    /// <summary>
    /// Starts or restarts a first-load <c>&lt;Image&gt;</c> GPU cross-fade tween (<c>0 → 1</c>,
    /// <see cref="EasingCurve.EaseOut"/>) for (<paramref name="ownerId"/>, <paramref name="stableKey"/>)
    /// with <c>PruneOnUnvisited = true</c> and 0 B GC.
    /// No-ops (allocating <c>0</c> slots) when <see cref="ReducedMotion"/> is active,
    /// <paramref name="durationSeconds"/> is non-positive, or all fixed pool slots are active.
    /// </summary>
    internal void StartImageCrossfade(ComponentId ownerId, uint stableKey, float durationSeconds)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        if (_reducedMotion || !float.IsFinite(durationSeconds) || durationSeconds <= 0f)
        {
            CancelImageCrossfade(ownerId, stableKey);
            return;
        }

        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, AnimationSlotScope.ImageCrossfade, stableKey, channel: 0);
        if (idx < 0)
        {
            idx = AcquireSlotIndex();
            if (idx < 0)
            {
                return;
            }
        }
        else if (_slots[idx].IsActive)
        {
            _slots[idx].IsActive = false;
            _activeCount--;
        }

        ref AnimationSlot slot = ref _slots[idx];
        slot = default;
        slot.OwnerId = ownerId;
        slot.Scope = AnimationSlotScope.ImageCrossfade;
        slot.Kind = AnimationSlotKind.Tween;
        slot.Channel = 0;
        slot.Key = stableKey;
        slot.StartValue = 0.0;
        slot.Value = 0.0;
        slot.Target = 1.0;
        slot.Elapsed = 0f;
        slot.Duration = durationSeconds;
        slot.Curve = EasingCurve.EaseOut;
        slot.LastAccessSeq = seq;
        slot.VisitedFrame = _currentFrame;
        slot.IsDecorative = false;
        slot.PruneOnUnvisited = true;
        slot.IsActive = true;
        slot.IsAllocated = true;
        _activeCount++;
    }

    /// <summary>
    /// Samples the current cross-fade alpha (<c>[0, 1]</c>) for (<paramref name="ownerId"/>,
    /// <paramref name="stableKey"/>), releasing the slot immediately upon settle, reduced-motion snap,
    /// or missing slot so <see cref="ActiveCount"/> returns to <c>0</c> (<c>0.0%</c> idle CPU, 0 B GC).
    /// </summary>
    internal float SampleImageCrossfade(ComponentId ownerId, uint stableKey, out bool isAnimating)
    {
        if (!ownerId.IsValid)
        {
            isAnimating = false;
            return 1f;
        }

        int idx = FindSlot(ownerId, AnimationSlotScope.ImageCrossfade, stableKey, channel: 0);
        if (idx < 0)
        {
            isAnimating = false;
            return 1f;
        }

        ref AnimationSlot slot = ref _slots[idx];
        if (!slot.IsActive || _reducedMotion || slot.Value >= ImageCrossfadeSettleThreshold)
        {
            ReleaseSlotAt(idx);
            isAnimating = false;
            return 1f;
        }

        slot.LastAccessSeq = ++_accessSeq;
        slot.VisitedFrame = _currentFrame;
        isAnimating = true;
        return Math.Clamp((float)slot.Value, 0f, 1f);
    }

    /// <summary>
    /// Immediately cancels and releases any active <c>&lt;Image&gt;</c> cross-fade slot for
    /// (<paramref name="ownerId"/>, <paramref name="stableKey"/>) (e.g., on <c>Src</c> change; 0 B GC).
    /// </summary>
    internal void CancelImageCrossfade(ComponentId ownerId, uint stableKey)
    {
        if (!ownerId.IsValid)
        {
            return;
        }

        int idx = FindSlot(ownerId, AnimationSlotScope.ImageCrossfade, stableKey, channel: 0);
        if (idx >= 0)
        {
            ReleaseSlotAt(idx);
        }
    }
}
