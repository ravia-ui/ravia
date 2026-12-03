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
        SetAnimating(ref slot, true);
        host.MarkComponentDirty(slot.OwnerId);
        return true;
    }

    /// <summary>Advances active scroll deceleration, fling, and rubber-band snap-back springs, returning <c>true</c> if any slot stepped.</summary>
    public bool Step(float deltaTimeSeconds, IComponentHost host)
    {
        if (_activeAnimationCount == 0 || !float.IsFinite(deltaTimeSeconds) || deltaTimeSeconds <= 0f)
        {
            return false;
        }

        float dt = Math.Clamp(deltaTimeSeconds, 0f, 0.05f);
        bool anyStepped = false;
        bool appleProfile = PhysicsProfile == ScrollPhysicsProfile.AppleRubberBand;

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

                if (slot.IsRubberBanding)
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

            if (settledX && settledY && !slot.IsPullAnimating)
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

        if (anyStepped)
        {
            _ = DrainPendingEvents(host);
        }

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
