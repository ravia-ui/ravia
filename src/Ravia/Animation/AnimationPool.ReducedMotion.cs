namespace Ravia;

public sealed partial class AnimationPool
{
    private bool _reducedMotion;

    /// <summary>
    /// True when OS <see cref="AccessibilityPreferences.PrefersReducedMotion"/> is active:
    /// non-looping springs, tweens, and color transitions snap immediately to their targets,
    /// decorative loops pause at rest, and functional loops (<c>isDecorative: false</c>, such as
    /// <c>&lt;Spinner&gt;</c>) continue animating cleanly.
    /// </summary>
    public bool ReducedMotion => _reducedMotion;

    /// <summary>
    /// Enables or disables reduced-motion snapping. When transitioning from <c>false</c> to <c>true</c>,
    /// immediately settles all active non-looping scalar and color animations, pauses active decorative
    /// loops, and dirties owning components on <paramref name="host"/> so the host returns to
    /// <c>0.0%</c> idle CPU (0 B GC).
    /// </summary>
    public void SetReducedMotion(bool reducedMotion, IComponentHost? host = null)
    {
        if (_reducedMotion == reducedMotion)
        {
            return;
        }

        _reducedMotion = reducedMotion;
        if (!reducedMotion)
        {
            // Resume any paused decorative loops on next frame when reduced motion turns off.
            for (int i = 0; i < _slots.Length; i++)
            {
                ref AnimationSlot slot = ref _slots[i];
                if (slot.IsAllocated &&
                    slot.Kind == AnimationSlotKind.Loop &&
                    slot.IsDecorative &&
                    slot.LoopMode != LoopMode.Once &&
                    !slot.IsActive)
                {
                    slot.IsActive = true;
                    _activeCount++;
                    host?.MarkComponentDirty(slot.OwnerId);
                }
            }

            return;
        }

        for (int i = 0; i < _slots.Length; i++)
        {
            ref AnimationSlot slot = ref _slots[i];
            if (!slot.IsAllocated || !slot.IsActive)
            {
                continue;
            }

            if (slot.Kind == AnimationSlotKind.Loop)
            {
                if (!slot.IsDecorative)
                {
                    continue;
                }

                slot.IsActive = false;
                _activeCount--;
                host?.MarkComponentDirty(slot.OwnerId);
                continue;
            }

            slot.Value = slot.Target;
            slot.Velocity = 0.0;
            slot.Elapsed = slot.Duration;
            slot.IsActive = false;
            _activeCount--;
            host?.MarkComponentDirty(slot.OwnerId);
        }

        for (int i = 0; i < _colorSlots.Length; i++)
        {
            ref ColorAnimationSlot cSlot = ref _colorSlots[i];
            if (!cSlot.IsAllocated || !cSlot.IsActive)
            {
                continue;
            }

            cSlot.CurrentRgba = cSlot.TargetRgba;
            cSlot.Elapsed = cSlot.Duration;
            cSlot.IsActive = false;
            _activeColorCount--;
            host?.MarkComponentDirty(cSlot.OwnerId);
        }
    }

    /// <summary>
    /// Injects <paramref name="velocity"/> (units/sec) onto an existing imperative spring slot without resetting its position (0 B GC).
    /// Snaps immediately when <see cref="ReducedMotion"/> is active.
    /// </summary>
    public void SetSpringVelocity(ComponentId ownerId, uint key, float velocity)
    {
        if (!ownerId.IsValid || !float.IsFinite(velocity))
        {
            return;
        }

        int idx = FindSlot(ownerId, AnimationSlotScope.Imperative, key, channel: 0);
        if (idx < 0)
        {
            return;
        }

        ref AnimationSlot slot = ref _slots[idx];
        slot.LastAccessSeq = ++_accessSeq;
        slot.VisitedFrame = _currentFrame;
        if (_reducedMotion)
        {
            slot.Value = slot.Target;
            slot.Velocity = 0.0;
            if (slot.IsActive)
            {
                slot.IsActive = false;
                _activeCount--;
            }

            return;
        }

        slot.Velocity = velocity;
        SpringConfig cfg = slot.SpringConfig.Sanitize();
        bool moving = Math.Abs(slot.Value - slot.Target) > cfg.PositionEpsilon ||
                      Math.Abs(slot.Velocity) > cfg.VelocityEpsilon;
        if (moving && !slot.IsActive)
        {
            slot.IsActive = true;
            _activeCount++;
        }
    }

    /// <summary>
    /// Launches or interrupts an imperative spring from <paramref name="fromValue"/> toward <paramref name="target"/>
    /// carrying <paramref name="initialVelocity"/> (gesture-release velocity handoff, 0 B GC).
    /// Snaps immediately to <paramref name="target"/> when <see cref="ReducedMotion"/> is active.
    /// </summary>
    public void KickSpring(
        ComponentId ownerId,
        uint key,
        float fromValue,
        float target,
        float initialVelocity,
        in SpringConfig config)
    {
        if (!ownerId.IsValid || !float.IsFinite(fromValue) || !float.IsFinite(target) || !float.IsFinite(initialVelocity))
        {
            return;
        }

        SpringConfig cfg = config.Sanitize();
        ulong seq = ++_accessSeq;
        int idx = FindSlot(ownerId, AnimationSlotScope.Imperative, key, channel: 0);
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

        bool active = !_reducedMotion &&
                      (Math.Abs((double)fromValue - target) > cfg.PositionEpsilon ||
                       Math.Abs((double)initialVelocity) > cfg.VelocityEpsilon);

        ref AnimationSlot slot = ref _slots[idx];
        slot = default;
        slot.OwnerId = ownerId;
        slot.Scope = AnimationSlotScope.Imperative;
        slot.Kind = AnimationSlotKind.Spring;
        slot.Key = key;
        slot.Value = active ? fromValue : target;
        slot.Target = target;
        slot.Velocity = active ? initialVelocity : 0.0;
        slot.SpringConfig = cfg;
        slot.LastAccessSeq = seq;
        slot.VisitedFrame = _currentFrame;
        slot.IsActive = active;
        slot.IsAllocated = true;
        if (active)
        {
            _activeCount++;
        }
    }
}
