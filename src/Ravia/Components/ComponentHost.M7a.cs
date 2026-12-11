namespace Ravia;

public sealed partial class ComponentHost
{
    private TextDirection _directionOverride = TextDirection.Inherit;

    /// <summary>
    /// Optional explicit root reading and layout direction override for this host
    /// (<see cref="TextDirection.Inherit"/> delegates to <see cref="Localization"/> then <see cref="FrameArena.DefaultRtl"/>).
    /// Setting this property marks the mounted root dirty for a single demand-driven redraw (<c>0.0%</c> idle CPU).
    /// </summary>
    public TextDirection DirectionOverride
    {
        get => _directionOverride;
        set
        {
            TextDirection normalized = value is TextDirection.Ltr or TextDirection.Rtl
                ? value
                : TextDirection.Inherit;
            if (_directionOverride == normalized)
            {
                return;
            }

            _directionOverride = normalized;
            if (_rootId.IsValid)
            {
                MarkComponentDirty(_rootId);
            }
        }
    }

    /// <inheritdoc />
    public void NotifyDirectionRead()
    {
        int slot = _currentRenderingSlot;
        if (slot > 0 && slot <= _allocatedSlots && _entries[slot].IsActive)
        {
            _entries[slot].ReadsDirection = true;
        }
    }

    /// <inheritdoc />
    public bool ResolveEffectiveRootRtl(bool arenaDefaultRtl)
    {
        if (_directionOverride == TextDirection.Ltr)
        {
            return false;
        }

        if (_directionOverride == TextDirection.Rtl)
        {
            return true;
        }

        if (_localization is not null)
        {
            return _localization.IsRtl;
        }

        return arenaDefaultRtl;
    }

    private bool ResolveEffectiveRootRtl(FrameArena? arena) =>
        ResolveEffectiveRootRtl(arena is not null && arena.DefaultRtl);
}
