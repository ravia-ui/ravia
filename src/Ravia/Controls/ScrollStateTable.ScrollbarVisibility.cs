namespace Ravia;

public sealed partial class ScrollStateTable
{
    /// <summary>Default delay in seconds that an <see cref="ScrollbarVisibility.Auto"/> scrollbar stays visible after scrolling settles.</summary>
    public const float DefaultScrollbarHoldSeconds = 0.85f;

    /// <summary>Default fade-out duration in seconds for an <see cref="ScrollbarVisibility.Auto"/> scrollbar after its hold period expires.</summary>
    public const float DefaultScrollbarFadeSeconds = 0.25f;

    private int _activeScrollbarFadeCount;

    /// <summary>
    /// Configures the overlay scrollbar visibility policy for <paramref name="slotIndex"/> and outputs
    /// its effective thumb opacity (<c>[0, 1]</c>) for the current frame with 0 B GC.
    /// </summary>
    internal void ConfigureScrollbarVisibility(int slotIndex, ScrollbarVisibility visibility, out float opacity)
    {
        if ((uint)slotIndex >= (uint)_slots.Length || !_slots[slotIndex].InUse)
        {
            opacity = visibility == ScrollbarVisibility.Always ? 1f : 0f;
            return;
        }

        ref ScrollSlot slot = ref _slots[slotIndex];
        ScrollbarVisibility previous = slot.ScrollbarMode;
        slot.ScrollbarMode = visibility;

        switch (visibility)
        {
            case ScrollbarVisibility.Always:
                slot.ScrollbarOpacity = 1f;
                slot.ScrollbarHoldRemaining = 0f;
                SetScrollbarAnimating(ref slot, false);
                opacity = 1f;
                return;

            case ScrollbarVisibility.Never:
                slot.ScrollbarOpacity = 0f;
                slot.ScrollbarHoldRemaining = 0f;
                SetScrollbarAnimating(ref slot, false);
                opacity = 0f;
                return;

            default:
                if (previous != ScrollbarVisibility.Auto)
                {
                    // Entering Auto at rest starts cleanly hidden so idle views consume 0.0% CPU.
                    bool activelyScrolling = slot.IsGestureActive || slot.IsAnimating || _draggingSlotIndex == slotIndex || slot.IsThumbHovered;
                    if (activelyScrolling)
                    {
                        slot.ScrollbarOpacity = 1f;
                        slot.ScrollbarHoldRemaining = DefaultScrollbarHoldSeconds;
                        SetScrollbarAnimating(ref slot, true);
                    }
                    else
                    {
                        slot.ScrollbarOpacity = 0f;
                        slot.ScrollbarHoldRemaining = 0f;
                        SetScrollbarAnimating(ref slot, false);
                    }
                }

                opacity = slot.ScrollbarOpacity;
                return;
        }
    }

    /// <summary>Reads the current overlay scrollbar opacity (<c>[0, 1]</c>) for (<paramref name="ownerId"/>, <paramref name="stableKey"/>).</summary>
    public float GetScrollbarOpacity(ComponentId ownerId, uint stableKey)
    {
        int idx = Find(ownerId.Value, stableKey);
        return idx >= 0 ? _slots[idx].ScrollbarOpacity : 0f;
    }

    /// <summary>
    /// Tracks whether the pointer currently hovers an overlay scrollbar thumb so an
    /// <see cref="ScrollbarVisibility.Auto"/> thumb stays visible while the user aims to drag it.
    /// </summary>
    internal void UpdateHoveredThumb(uint hoveredComponentId, uint hoveredStableKey, IComponentHost? host)
    {
        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (!slot.InUse)
            {
                continue;
            }

            bool isThumb = hoveredComponentId != 0 &&
                hoveredStableKey != 0 &&
                slot.OwnerId.Value == hoveredComponentId &&
                (GetVerticalThumbKey(slot.StableKey) == hoveredStableKey ||
                 GetHorizontalThumbKey(slot.StableKey) == hoveredStableKey);

            if (slot.IsThumbHovered == isThumb)
            {
                continue;
            }

            slot.IsThumbHovered = isThumb;
            if (slot.ScrollbarMode != ScrollbarVisibility.Auto)
            {
                continue;
            }

            if (isThumb)
            {
                bool changed = slot.ScrollbarOpacity < 0.999f;
                slot.ScrollbarOpacity = 1f;
                slot.ScrollbarHoldRemaining = DefaultScrollbarHoldSeconds;
                SetScrollbarAnimating(ref slot, true);
                if (changed)
                {
                    host?.MarkComponentDirty(slot.OwnerId);
                }
            }
            else if (slot.ScrollbarOpacity > 0.001f)
            {
                slot.ScrollbarHoldRemaining = DefaultScrollbarHoldSeconds;
                SetScrollbarAnimating(ref slot, true);
            }
        }
    }

    private void NotifyScrollbarActivity(ref ScrollSlot slot, IComponentHost? host)
    {
        if (slot.ScrollbarMode != ScrollbarVisibility.Auto)
        {
            return;
        }

        bool hasOverflow =
            (slot.AllowsY && slot.ContentHeight > slot.ViewportHeight + 0.5f) ||
            (slot.AllowsX && slot.ContentWidth > slot.ViewportWidth + 0.5f);
        if (!hasOverflow)
        {
            return;
        }

        bool becameVisible = slot.ScrollbarOpacity < 0.999f;
        slot.ScrollbarOpacity = 1f;
        slot.ScrollbarHoldRemaining = DefaultScrollbarHoldSeconds;
        SetScrollbarAnimating(ref slot, true);
        if (becameVisible)
        {
            host?.MarkComponentDirty(slot.OwnerId);
        }
    }

    private bool StepScrollbarFades(float dt, IComponentHost host)
    {
        if (_activeScrollbarFadeCount == 0)
        {
            return false;
        }

        bool reducedMotion = host.AccessibilityPreferences.PrefersReducedMotion;
        bool anyStepped = false;

        for (int i = 0; i < _slots.Length; i++)
        {
            ref ScrollSlot slot = ref _slots[i];
            if (!slot.InUse || !slot.IsScrollbarAnimating)
            {
                continue;
            }

            if (slot.ScrollbarMode != ScrollbarVisibility.Auto)
            {
                SetScrollbarAnimating(ref slot, false);
                continue;
            }

            // Stay fully visible while actively scrolling, coasting, dragging, or hovering the thumb.
            if (slot.IsGestureActive || slot.IsAnimating || _draggingSlotIndex == i || slot.IsThumbHovered)
            {
                bool restored = slot.ScrollbarOpacity < 0.999f;
                slot.ScrollbarOpacity = 1f;
                slot.ScrollbarHoldRemaining = DefaultScrollbarHoldSeconds;
                if (restored)
                {
                    host.MarkComponentDirty(slot.OwnerId);
                    anyStepped = true;
                }

                continue;
            }

            if (slot.ScrollbarHoldRemaining > 0f)
            {
                slot.ScrollbarHoldRemaining = MathF.Max(0f, slot.ScrollbarHoldRemaining - dt);
                continue;
            }

            float nextOpacity = reducedMotion
                ? 0f
                : MathF.Max(0f, slot.ScrollbarOpacity - (dt / DefaultScrollbarFadeSeconds));

            if (nextOpacity <= 0.001f)
            {
                nextOpacity = 0f;
                SetScrollbarAnimating(ref slot, false);
            }

            if (MathF.Abs(nextOpacity - slot.ScrollbarOpacity) > 0.0001f)
            {
                slot.ScrollbarOpacity = nextOpacity;
                host.MarkComponentDirty(slot.OwnerId);
                anyStepped = true;
            }
            else if (nextOpacity == 0f)
            {
                SetScrollbarAnimating(ref slot, false);
            }
        }

        return anyStepped;
    }

    private void SetScrollbarAnimating(ref ScrollSlot slot, bool animating)
    {
        if (slot.IsScrollbarAnimating == animating)
        {
            return;
        }

        slot.IsScrollbarAnimating = animating;
        _activeScrollbarFadeCount += animating ? 1 : -1;
        if (_activeScrollbarFadeCount < 0)
        {
            _activeScrollbarFadeCount = 0;
        }
    }
}
