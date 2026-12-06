namespace Ravia;

public sealed partial class ScrollStateTable
{
    private const float AutoScrollMinVelocityPtPerSec = 0.5f;

    /// <summary>
    /// Sets or clears demand-driven edge auto-scroll velocity (logical points per second) on a
    /// <c>&lt;ScrollView&gt;</c> slot (0 B GC). Automatically disarms at clamped scroll bounds so
    /// idle CPU remains <c>0.0%</c>.
    /// </summary>
    public void SetAutoScrollVelocity(
        ComponentId ownerId,
        uint stableKey,
        float velocityX,
        float velocityY,
        IComponentHost? host = null)
    {
        int idx = Find(ownerId.Value, stableKey);
        if (idx < 0)
        {
            return;
        }

        ref ScrollSlot slot = ref _slots[idx];
        float vx = slot.AllowsX && float.IsFinite(velocityX) ? velocityX : 0f;
        float vy = slot.AllowsY && float.IsFinite(velocityY) ? velocityY : 0f;

        if (MathF.Abs(vx) < AutoScrollMinVelocityPtPerSec)
        {
            vx = 0f;
        }

        if (MathF.Abs(vy) < AutoScrollMinVelocityPtPerSec)
        {
            vy = 0f;
        }

        float maxX = MathF.Max(0f, slot.ContentWidth - slot.ViewportWidth);
        float maxY = MathF.Max(0f, slot.ContentHeight - slot.ViewportHeight);
        if ((vx < 0f && slot.OffsetX <= 0.001f) || (vx > 0f && slot.OffsetX >= maxX - 0.001f))
        {
            vx = 0f;
        }

        if ((vy < 0f && slot.OffsetY <= 0.001f) || (vy > 0f && slot.OffsetY >= maxY - 0.001f))
        {
            vy = 0f;
        }

        if (vx == 0f && vy == 0f)
        {
            ClearAutoScroll(ref slot);
            return;
        }

        slot.AutoScrollVelX = vx;
        slot.AutoScrollVelY = vy;
        slot.IsAutoScrolling = true;
        slot.IsRubberBanding = false;
        slot.IsTouchFling = false;
        slot.VelocityX = 0f;
        slot.VelocityY = 0f;
        SetAnimating(ref slot, true);
        _ = host;
    }

    private void ClearAutoScroll(ref ScrollSlot slot)
    {
        if (!slot.IsAutoScrolling && slot.AutoScrollVelX == 0f && slot.AutoScrollVelY == 0f)
        {
            return;
        }

        slot.AutoScrollVelX = 0f;
        slot.AutoScrollVelY = 0f;
        slot.IsAutoScrolling = false;
        if (!slot.IsPullAnimating &&
            !slot.IsRubberBanding &&
            !slot.IsTouchFling &&
            MathF.Abs(slot.VelocityX) <= VelocityEpsilon &&
            MathF.Abs(slot.VelocityY) <= VelocityEpsilon)
        {
            SetAnimating(ref slot, false);
        }
    }

    private static void StepAutoScrollSubStep(ref ScrollSlot slot, float maxX, float maxY, float subDt)
    {
        float nextX = slot.AllowsX ? Math.Clamp(slot.OffsetX + (slot.AutoScrollVelX * subDt), 0f, maxX) : 0f;
        float nextY = slot.AllowsY ? Math.Clamp(slot.OffsetY + (slot.AutoScrollVelY * subDt), 0f, maxY) : 0f;
        slot.OffsetX = nextX;
        slot.OffsetY = nextY;

        bool canMoveX = slot.AllowsX &&
            ((slot.AutoScrollVelX < 0f && slot.OffsetX > 0.001f) ||
             (slot.AutoScrollVelX > 0f && slot.OffsetX < maxX - 0.001f));
        bool canMoveY = slot.AllowsY &&
            ((slot.AutoScrollVelY < 0f && slot.OffsetY > 0.001f) ||
             (slot.AutoScrollVelY > 0f && slot.OffsetY < maxY - 0.001f));

        if (!canMoveX)
        {
            slot.AutoScrollVelX = 0f;
        }

        if (!canMoveY)
        {
            slot.AutoScrollVelY = 0f;
        }

        if (!canMoveX && !canMoveY)
        {
            slot.IsAutoScrolling = false;
        }
    }
}
