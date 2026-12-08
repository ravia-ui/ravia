namespace Ravia;

internal unsafe partial struct FrameBuilderState
{
    /// <summary>
    /// Appends a non-identity <see cref="VisualEffect"/> entry into the active half-arena's side-table
    /// and packs its 1-based index into <paramref name="style"/>.<see cref="Style.VisualEffectIndex"/> (0 B GC).
    /// </summary>
    internal void AttachVisualEffect(ref Style style, in VisualEffect effect)
    {
        EnsureActive();
        VisualEffect sanitized = effect.Sanitize();
        if (sanitized.IsIdentity)
        {
            style.VisualEffectIndex = 0;
            return;
        }

        if (_visualEffectCount >= FrameArena.MaxVisualEffects)
        {
            _truncated = true;
            style.VisualEffectIndex = 0;
            return;
        }

        _visualEffects[_visualEffectCount] = sanitized;
        _visualEffectCount++;
        style.VisualEffectIndex = _visualEffectCount;
        _arena.SyncVisualEffectCount(_visualEffectCount);
    }

    internal readonly float UseTween(
        ComponentId ownerId,
        uint key,
        float target,
        float durationSeconds,
        in EasingCurve curve,
        out bool isAnimating)
    {
        EnsureActive();
        if (_componentHost is not null && ownerId.IsValid)
        {
            return _componentHost.Animations.UseTween(ownerId, key, target, durationSeconds, in curve, out isAnimating);
        }

        isAnimating = false;
        return float.IsFinite(target) ? target : 0f;
    }

    internal readonly float UseLoop(
        ComponentId ownerId,
        uint key,
        float from,
        float to,
        float durationSeconds,
        in EasingCurve curve,
        LoopMode mode,
        out bool isAnimating,
        bool isDecorative = true)
    {
        EnsureActive();
        if (_componentHost is not null && ownerId.IsValid)
        {
            return _componentHost.Animations.UseLoop(ownerId, key, from, to, durationSeconds, in curve, mode, out isAnimating, isDecorative);
        }

        isAnimating = false;
        return float.IsFinite(from) ? from : 0f;
    }

    internal readonly float UseLoopPhase(
        ComponentId ownerId,
        uint key,
        float durationSeconds,
        LoopMode mode,
        out bool isAnimating,
        bool isDecorative = true)
    {
        EnsureActive();
        if (_componentHost is not null && ownerId.IsValid)
        {
            return _componentHost.Animations.UseLoopPhase(ownerId, key, durationSeconds, mode, out isAnimating, isDecorative);
        }

        isAnimating = false;
        return 0f;
    }

    internal readonly ColorToken UseColorTransition(
        ComponentId ownerId,
        uint key,
        ColorToken target,
        float durationSeconds,
        in EasingCurve curve,
        out bool isAnimating)
    {
        EnsureActive();
        if (_componentHost is not null && ownerId.IsValid)
        {
            return _componentHost.Animations.UseColorTransition(
                ownerId,
                key,
                target,
                in _arena.ActivePalette,
                durationSeconds,
                in curve,
                out isAnimating);
        }

        isAnimating = false;
        return target;
    }

    internal readonly bool ApplyTransition(
        ComponentId ownerId,
        uint stableKey,
        ref Style style,
        ref VisualEffect effect,
        ref bool hasEffect,
        in TransitionSpec spec)
    {
        EnsureActive();
        if (_componentHost is null || !ownerId.IsValid || !spec.IsEnabled)
        {
            return false;
        }

        return _componentHost.Animations.ApplyTransition(
            ownerId,
            stableKey,
            ref style,
            ref effect,
            ref hasEffect,
            in spec,
            in _arena.ActivePalette);
    }

    internal readonly void ApplyPresetAnimation(
        ComponentId ownerId,
        uint stableKey,
        ref Style style,
        ref VisualEffect effect,
        ref bool hasEffect,
        PresetAnimation preset)
    {
        EnsureActive();
        if (_componentHost is null || !ownerId.IsValid || preset == PresetAnimation.None)
        {
            return;
        }

        _componentHost.Animations.ApplyPresetAnimation(
            ownerId,
            stableKey,
            ref style,
            ref effect,
            ref hasEffect,
            preset);
    }
}
