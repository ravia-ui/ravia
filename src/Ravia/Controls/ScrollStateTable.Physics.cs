namespace Ravia;

/// <summary>Platform-matched mobile and desktop scroll inertia physics profile.</summary>
public enum ScrollPhysicsProfile : byte
{
    /// <summary>Apple iOS/macOS rubber-band overscroll resistance, exponential coasting, and harmonic snap-back spring.</summary>
    AppleRubberBand = 0,

    /// <summary>Android clamped scrolling with spline/friction fling deceleration (never overscrolls past <c>[0, max]</c>).</summary>
    AndroidSplineFling = 1,
}

public sealed partial class ScrollStateTable
{
    /// <summary>
    /// Returns <c>true</c> when (<paramref name="componentId"/>, <paramref name="stableKey"/>) can scroll
    /// along the X and/or Y axis in the direction of (<paramref name="deltaX"/>, <paramref name="deltaY"/>)
    /// (sign convention: positive delta pulls content down/right, decreasing offset).
    /// </summary>
    public void QueryAxisScrollCapacity(
        uint componentId,
        uint stableKey,
        float deltaX,
        float deltaY,
        out bool canScrollX,
        out bool canScrollY)
    {
        canScrollX = false;
        canScrollY = false;
        int idx = Find(componentId, stableKey);
        if (idx < 0)
        {
            return;
        }

        ref readonly ScrollSlot slot = ref _slots[idx];
        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
        if (slot.AllowsX && maxX > 0.01f && float.IsFinite(deltaX) && MathF.Abs(deltaX) > 0.0001f)
        {
            float stepX = -deltaX;
            canScrollX = (stepX > 0f && slot.OffsetX < maxX - 0.01f) || (stepX < 0f && slot.OffsetX > 0.01f);
        }

        if (slot.AllowsY && maxY > 0.01f && float.IsFinite(deltaY) && MathF.Abs(deltaY) > 0.0001f)
        {
            float stepY = -deltaY;
            canScrollY = (stepY > 0f && slot.OffsetY < maxY - 0.01f) || (stepY < 0f && slot.OffsetY > 0.01f);
        }
    }

    /// <summary>
    /// Applies a scroll delta with nested boundary handoff: when an enclosing outer <c>&lt;ScrollView&gt;</c>
    /// still has remaining travel along an axis, inner rubber-banding is suppressed on that axis and any
    /// unconsumed delta past <c>[0, max]</c> is returned in (<paramref name="residualX"/>, <paramref name="residualY"/>)
    /// for seamless handoff to the outer scrollable (0 B GC).
    /// </summary>
    public bool ApplyWheelDeltaWithResidual(
        uint componentId,
        uint stableKey,
        float deltaX,
        float deltaY,
        ScrollPhase phase,
        bool precise,
        bool hasOuterScrollableX,
        bool hasOuterScrollableY,
        IComponentHost host,
        out float residualX,
        out float residualY,
        out bool consumed)
    {
        residualX = deltaX;
        residualY = deltaY;
        consumed = false;

        if (!hasOuterScrollableX && !hasOuterScrollableY)
        {
            bool moved = ApplyWheelDelta(componentId, stableKey, deltaX, deltaY, phase, precise, host, out consumed);
            if (consumed)
            {
                residualX = 0f;
                residualY = 0f;
            }

            return moved;
        }

        int idx = Find(componentId, stableKey);
        if (idx < 0)
        {
            return false;
        }

        ref ScrollSlot slot = ref _slots[idx];
        float safeDx = slot.AllowsX && float.IsFinite(deltaX) ? deltaX : 0f;
        ClearAutoScroll(ref slot);
        float safeDy = slot.AllowsY && float.IsFinite(deltaY) ? deltaY : 0f;
        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);

        if (precise && phase != ScrollPhase.None && !hasOuterScrollableY &&
            TryApplyPullToRefreshGesture(ref slot, safeDy, phase, host, out bool pullConsumed))
        {
            consumed = pullConsumed;
            if (pullConsumed)
            {
                residualY = 0f;
            }

            return true;
        }

        bool movedAny = false;
        bool allowRubberX = precise && phase != ScrollPhase.None && PhysicsProfile == ScrollPhysicsProfile.AppleRubberBand && !hasOuterScrollableX;
        bool allowRubberY = precise && phase != ScrollPhase.None && PhysicsProfile == ScrollPhysicsProfile.AppleRubberBand && !hasOuterScrollableY;

        if (precise && phase is ScrollPhase.Began or ScrollPhase.Changed or ScrollPhase.MomentumChanged)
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

        if (MathF.Abs(safeDx) > 0.0001f && maxX > 0f)
        {
            if (allowRubberX)
            {
                float nextX = ApplyRubberBandDelta(slot.OffsetX, -safeDx, maxX, slot.ViewportWidth);
                if (MathF.Abs(nextX - slot.OffsetX) > 0.0001f)
                {
                    slot.OffsetX = nextX;
                    residualX = 0f;
                    movedAny = true;
                }
            }
            else
            {
                float clampedX = Math.Clamp(slot.OffsetX - safeDx, 0f, maxX);
                float appliedOffsetDelta = clampedX - slot.OffsetX;
                if (MathF.Abs(appliedOffsetDelta) > 0.0001f)
                {
                    slot.OffsetX = clampedX;
                    float consumedDx = -appliedOffsetDelta;
                    residualX = safeDx - consumedDx;
                    if (MathF.Abs(residualX) <= 0.01f)
                    {
                        residualX = 0f;
                    }

                    movedAny = true;
                }
            }
        }

        if (MathF.Abs(safeDy) > 0.0001f && maxY > 0f)
        {
            if (allowRubberY)
            {
                float nextY = ApplyRubberBandDelta(slot.OffsetY, -safeDy, maxY, slot.ViewportHeight);
                if (MathF.Abs(nextY - slot.OffsetY) > 0.0001f)
                {
                    slot.OffsetY = nextY;
                    residualY = 0f;
                    movedAny = true;
                }
            }
            else
            {
                float clampedY = Math.Clamp(slot.OffsetY - safeDy, 0f, maxY);
                float appliedOffsetDelta = clampedY - slot.OffsetY;
                if (MathF.Abs(appliedOffsetDelta) > 0.0001f)
                {
                    slot.OffsetY = clampedY;
                    float consumedDy = -appliedOffsetDelta;
                    residualY = safeDy - consumedDy;
                    if (MathF.Abs(residualY) <= 0.01f)
                    {
                        residualY = 0f;
                    }

                    movedAny = true;
                }
            }
        }

        if (precise && phase is ScrollPhase.Ended or ScrollPhase.Cancelled or ScrollPhase.MomentumEnded)
        {
            slot.IsGestureActive = false;
            if ((allowRubberX || allowRubberY) && IsOutOfBounds(in slot, maxX, maxY))
            {
                slot.IsRubberBanding = true;
                slot.IsTouchFling = false;
                SetAnimating(ref slot, true);
                movedAny = true;
            }
        }

        if (movedAny)
        {
            UpdatePinnedToBottom(ref slot, maxY);
            NotifyScrollbarActivity(ref slot, host);
            CheckEndReached(ref slot);
            host.MarkComponentDirty(slot.OwnerId);
        }

        consumed = MathF.Abs(residualX) <= 0.01f && MathF.Abs(residualY) <= 0.01f;
        return movedAny;
    }

    /// <summary>
    /// Launches a mobile touch fling gesture on (<paramref name="componentId"/>, <paramref name="stableKey"/>)
    /// with scroll-offset velocity in logical points per second (positive increases scroll offset).
    /// </summary>
    public bool ApplyTouchFling(
        uint componentId,
        uint stableKey,
        float velocityX,
        float velocityY,
        IComponentHost host)
    {
        int idx = Find(componentId, stableKey);
        if (idx < 0)
        {
            return false;
        }

        ref ScrollSlot slot = ref _slots[idx];
        if (slot.IsPullAnimating || (slot.EnablePullToRefresh && slot.PullOffsetPx > 0.01f && velocityY <= 0f))
        {
            slot.IsGestureActive = false;
            return slot.IsPullAnimating;
        }

        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
        float vx = slot.AllowsX && maxX > 0f && float.IsFinite(velocityX)
            ? Math.Clamp(velocityX, -MaxDiscreteVelocity, MaxDiscreteVelocity)
            : 0f;
        float vy = slot.AllowsY && maxY > 0f && float.IsFinite(velocityY)
            ? Math.Clamp(velocityY, -MaxDiscreteVelocity, MaxDiscreteVelocity)
            : 0f;

        slot.IsGestureActive = false;
        bool allowRubberBand = PhysicsProfile == ScrollPhysicsProfile.AppleRubberBand;
        if (allowRubberBand && IsOutOfBounds(in slot, maxX, maxY))
        {
            slot.VelocityX = vx * 0.25f;
            slot.VelocityY = vy * 0.25f;
            slot.IsRubberBanding = true;
            slot.IsTouchFling = false;
            SetAnimating(ref slot, true);
            host.MarkComponentDirty(slot.OwnerId);
            return true;
        }

        if (!allowRubberBand)
        {
            slot.OffsetX = slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f;
            slot.OffsetY = slot.AllowsY ? Math.Clamp(slot.OffsetY, 0f, maxY) : 0f;
            if ((slot.OffsetX <= 0f && vx < 0f) || (slot.OffsetX >= maxX && vx > 0f))
            {
                vx = 0f;
            }

            if ((slot.OffsetY <= 0f && vy < 0f) || (slot.OffsetY >= maxY && vy > 0f))
            {
                vy = 0f;
            }
        }

        if (MathF.Abs(vx) <= VelocityEpsilon && MathF.Abs(vy) <= VelocityEpsilon)
        {
            slot.VelocityX = 0f;
            slot.VelocityY = 0f;
            slot.IsRubberBanding = false;
            slot.IsTouchFling = false;
            ClearAutoScroll(ref slot);
            if (!slot.IsPullAnimating)
            {
                SetAnimating(ref slot, false);
            }

            return slot.IsPullAnimating;
        }

        slot.VelocityX = vx;
        slot.VelocityY = vy;
        slot.IsRubberBanding = false;
        slot.IsTouchFling = true;
        ClearAutoScroll(ref slot);
        SetAnimating(ref slot, true);
        NotifyScrollbarActivity(ref slot, host);
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }

    /// <summary>
    /// Immediately arrests active scroll fling, deceleration, auto-scroll, or rubber-band momentum on
    /// (<paramref name="componentId"/>, <paramref name="stableKey"/>) when a user touches down on a
    /// moving scroll container (0 B GC). Returns <c>true</c> iff active momentum was stopped.
    /// </summary>
    public bool TryStopMomentum(uint componentId, uint stableKey, IComponentHost host)
    {
        int idx = Find(componentId, stableKey);
        if (idx < 0)
        {
            return false;
        }

        ref ScrollSlot slot = ref _slots[idx];
        if (!slot.IsAnimating || slot.IsPullAnimating)
        {
            return false;
        }

        bool hasMomentum =
            slot.IsTouchFling ||
            slot.IsRubberBanding ||
            slot.IsAutoScrolling ||
            MathF.Abs(slot.VelocityX) > VelocityEpsilon ||
            MathF.Abs(slot.VelocityY) > VelocityEpsilon;
        if (!hasMomentum)
        {
            return false;
        }

        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
        slot.VelocityX = 0f;
        slot.VelocityY = 0f;
        slot.IsTouchFling = false;
        slot.IsRubberBanding = false;
        ClearAutoScroll(ref slot);
        slot.IsGestureActive = IsOutOfBounds(in slot, maxX, maxY);
        SetAnimating(ref slot, false);
        NotifyScrollbarActivity(ref slot, host);
        SyncControllerMetrics(in slot);
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }

    /// <summary>Advances active scroll deceleration, fling, rubber-band snap-back, and auto-hide scrollbar fade animations, returning <c>true</c> if any slot stepped.</summary>
    public bool Step(float deltaTimeSeconds, IComponentHost host)
    {
        if ((_activeAnimationCount == 0 && _activeScrollbarFadeCount == 0) ||
            !float.IsFinite(deltaTimeSeconds) ||
            deltaTimeSeconds <= 0f)
        {
            return false;
        }

        float dt = Math.Clamp(deltaTimeSeconds, 0f, 0.05f);
        bool anyStepped = false;
        bool appleProfile = PhysicsProfile == ScrollPhysicsProfile.AppleRubberBand;

        if (_activeAnimationCount > 0)
        {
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
                    _ = StepPullToRefreshSpring(ref slot, subDt);

                    if (slot.IsAutoScrolling)
                    {
                        StepAutoScrollSubStep(ref slot, maxX, maxY, subDt);
                    }
                    else if (slot.IsRubberBanding)
                    {
                        if (appleProfile)
                        {
                            StepRubberAxis(ref slot.OffsetX, ref slot.VelocityX, 0f, maxX, subDt);
                            StepRubberAxis(ref slot.OffsetY, ref slot.VelocityY, 0f, maxY, subDt);
                        }
                        else
                        {
                            slot.OffsetX = Math.Clamp(slot.OffsetX, 0f, maxX);
                            slot.OffsetY = Math.Clamp(slot.OffsetY, 0f, maxY);
                            slot.VelocityX = 0f;
                            slot.VelocityY = 0f;
                            slot.IsRubberBanding = false;
                        }
                    }
                    else if (slot.IsTouchFling && appleProfile)
                    {
                        StepAppleFlingAxis(ref slot.OffsetX, ref slot.VelocityX, maxX, slot.ViewportWidth, subDt, out bool hitX);
                        StepAppleFlingAxis(ref slot.OffsetY, ref slot.VelocityY, maxY, slot.ViewportHeight, subDt, out bool hitY);
                        if (hitX || hitY)
                        {
                            slot.IsRubberBanding = true;
                            slot.IsTouchFling = false;
                        }
                    }
                    else if (slot.IsTouchFling)
                    {
                        StepAndroidSplineAxis(ref slot.OffsetX, ref slot.VelocityX, maxX, subDt);
                        StepAndroidSplineAxis(ref slot.OffsetY, ref slot.VelocityY, maxY, subDt);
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

                if (settledX && settledY && !slot.IsPullAnimating && !slot.IsAutoScrolling)
                {
                    slot.OffsetX = slot.AllowsX ? Math.Clamp(slot.OffsetX, 0f, maxX) : 0f;
                    slot.OffsetY = slot.AllowsY ? Math.Clamp(slot.OffsetY, 0f, maxY) : 0f;
                    slot.VelocityX = 0f;
                    slot.VelocityY = 0f;
                    slot.IsRubberBanding = false;
                    slot.IsTouchFling = false;
                    SetAnimating(ref slot, false);
                }

                UpdatePinnedToBottom(ref slot, maxY);
                CheckEndReached(ref slot);
                host.MarkComponentDirty(slot.OwnerId);
                anyStepped = true;
            }
        }

        if (anyStepped)
        {
            _ = DrainPendingEvents(host);
        }

        anyStepped |= StepScrollbarFades(dt, host);
        return anyStepped;
    }

    private static void StepAppleFlingAxis(
        ref float offset,
        ref float velocity,
        float maxScroll,
        float viewport,
        float subDt,
        out bool enteredOverscroll)
    {
        enteredOverscroll = false;
        if (MathF.Abs(velocity) <= 0.001f)
        {
            velocity = 0f;
            return;
        }

        float decay = MathF.Exp(-AppleFlingDecelRate * subDt);
        float delta = velocity * subDt;
        float next = offset + delta;
        if (next < 0f || next > maxScroll)
        {
            offset = ApplyRubberBandDelta(offset, delta, maxScroll, viewport);
            velocity *= 0.45f;
            enteredOverscroll = true;
            return;
        }

        offset = next;
        velocity *= decay;
    }

    private static void StepAndroidSplineAxis(
        ref float offset,
        ref float velocity,
        float maxScroll,
        float subDt)
    {
        if (MathF.Abs(velocity) <= 0.001f)
        {
            velocity = 0f;
            return;
        }

        float next = offset + (velocity * subDt);
        if (next <= 0f)
        {
            offset = 0f;
            velocity = 0f;
            return;
        }

        if (next >= maxScroll)
        {
            offset = maxScroll;
            velocity = 0f;
            return;
        }

        offset = next;
        float decayed = velocity * MathF.Exp(-AndroidFlingDecelRate * subDt);
        float frictionStep = AndroidLinearFriction * subDt;
        if (MathF.Abs(decayed) <= frictionStep)
        {
            velocity = 0f;
        }
        else
        {
            velocity = decayed - (MathF.Sign(decayed) * frictionStep);
        }
    }

    private static float AccumulateDiscreteVelocity(float currentVelocity, float stepPx)
    {
        float impulse = stepPx * 10f;
        float combined = currentVelocity != 0f && MathF.Sign(currentVelocity) == MathF.Sign(stepPx)
            ? (currentVelocity * 1.3f) + impulse
            : impulse;
        return Math.Clamp(combined, -MaxDiscreteVelocity, MaxDiscreteVelocity);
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
}
