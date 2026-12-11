namespace Ravia;

public sealed partial class AnimationPool
{
    private const byte ChBackground = 1;
    private const byte ChBorderColor = 2;
    private const byte ChTextColor = 3;
    private const byte ChShadowColor = 4;

    private const byte ChOpacity = 10;
    private const byte ChTranslateX = 11;
    private const byte ChTranslateY = 12;
    private const byte ChScaleX = 13;
    private const byte ChScaleY = 14;
    private const byte ChShadowOffsetX = 15;
    private const byte ChShadowOffsetY = 16;
    private const byte ChShadowBlur = 17;
    private const byte ChShadowSpread = 18;
    private const byte ChRadiusTL = 19;
    private const byte ChRadiusTR = 20;
    private const byte ChRadiusBR = 21;
    private const byte ChRadiusBL = 22;
    private const byte ChRotation = 23;

    /// <summary>
    /// Interpolates a <see cref="ColorToken"/> smoothly via perceptual sRGB <see cref="ThemeColorRgba"/>
    /// while in motion, restoring the exact target <see cref="ThemeColorId"/> token once settled so
    /// <c>O(1)</c> Light/Dark theme swaps keep working with zero relayout (0 B GC).
    /// </summary>
    public ColorToken UseColorTransition(
        ComponentId ownerId,
        uint key,
        ColorToken target,
        in ThemePalette palette,
        float durationSeconds,
        in EasingCurve curve,
        out bool isAnimating) =>
        UseColorTransitionCore(
            ownerId,
            AnimationSlotScope.Imperative,
            key,
            channel: 0,
            target,
            in palette,
            durationSeconds,
            in curve,
            pruneOnUnvisited: false,
            out isAnimating);

    /// <summary>Interpolates a <see cref="ColorToken"/> smoothly over <paramref name="durationSeconds"/> (0 B GC).</summary>
    public ColorToken UseColorTransition(
        ComponentId ownerId,
        uint key,
        ColorToken target,
        in ThemePalette palette,
        float durationSeconds,
        in EasingCurve curve) =>
        UseColorTransition(ownerId, key, target, in palette, durationSeconds, in curve, out _);

    /// <summary>
    /// Applies declarative Tailwind transitions (<see cref="TransitionSpec"/>) to <paramref name="style"/>
    /// and <paramref name="effect"/> using lazy active-slot allocation (0 active slots at rest, 0 B GC).
    /// </summary>
    public bool ApplyTransition(
        ComponentId ownerId,
        uint stableKey,
        ref Style style,
        ref VisualEffect effect,
        ref bool hasEffect,
        in TransitionSpec spec,
        in ThemePalette palette)
    {
        if (!ownerId.IsValid || !spec.IsEnabled)
        {
            return false;
        }

        ulong seq = ++_accessSeq;
        int snapIdx = FindSnapshotSlot(ownerId, stableKey);
        if (snapIdx < 0)
        {
            snapIdx = AcquireSnapshotSlotIndex();
            if (snapIdx < 0)
            {
                return false;
            }

            ref TransitionSnapshotSlot created = ref _snapshotSlots[snapIdx];
            created = default;
            created.OwnerId = ownerId;
            created.StableKey = stableKey;
            created.LastAccessSeq = seq;
            created.VisitedFrame = _currentFrame;
            created.IsAllocated = true;
            WriteSnapshot(ref created, in style, in effect);
            return false;
        }

        ref TransitionSnapshotSlot snap = ref _snapshotSlots[snapIdx];
        snap.LastAccessSeq = seq;
        snap.VisitedFrame = _currentFrame;

        bool anyAnimating = false;
        TransitionProperty props = spec.Properties;

        if ((props & TransitionProperty.Colors) != 0)
        {
            style.Background = StepLazyColorChannel(ownerId, stableKey, ChBackground, snap.Background, style.Background, in palette, in spec, ref anyAnimating);
            style.BorderColor = StepLazyColorChannel(ownerId, stableKey, ChBorderColor, snap.BorderColor, style.BorderColor, in palette, in spec, ref anyAnimating);
            style.TextColor = StepLazyColorChannel(ownerId, stableKey, ChTextColor, snap.TextColor, style.TextColor, in palette, in spec, ref anyAnimating);
            style.ShadowColor = StepLazyColorChannel(ownerId, stableKey, ChShadowColor, snap.ShadowColor, style.ShadowColor, in palette, in spec, ref anyAnimating);
        }

        if ((props & TransitionProperty.Opacity) != 0)
        {
            float op = StepLazyScalarChannel(ownerId, stableKey, ChOpacity, snap.Opacity, effect.Opacity, in spec, ref anyAnimating, out bool channelActive);
            if (channelActive)
            {
                effect.Opacity = Math.Clamp(op, 0f, 1f);
                hasEffect = true;
            }
        }

        if ((props & TransitionProperty.Transform) != 0)
        {
            float tx = StepLazyScalarChannel(ownerId, stableKey, ChTranslateX, snap.TranslateX, effect.TranslateX, in spec, ref anyAnimating, out bool aTx);
            float ty = StepLazyScalarChannel(ownerId, stableKey, ChTranslateY, snap.TranslateY, effect.TranslateY, in spec, ref anyAnimating, out bool aTy);
            float sx = StepLazyScalarChannel(ownerId, stableKey, ChScaleX, snap.ScaleX, effect.ScaleX, in spec, ref anyAnimating, out bool aSx);
            float sy = StepLazyScalarChannel(ownerId, stableKey, ChScaleY, snap.ScaleY, effect.ScaleY, in spec, ref anyAnimating, out bool aSy);
            float rot = StepLazyScalarChannel(ownerId, stableKey, ChRotation, snap.RotationRadians, effect.RotationRadians, in spec, ref anyAnimating, out bool aRot);
            if (aTx || aTy || aSx || aSy || aRot)
            {
                effect.TranslateX = tx;
                effect.TranslateY = ty;
                effect.ScaleX = sx;
                effect.ScaleY = sy;
                effect.RotationRadians = rot;
                hasEffect = true;
            }
        }

        if ((props & TransitionProperty.Shadow) != 0)
        {
            if ((props & TransitionProperty.Colors) == 0)
            {
                style.ShadowColor = StepLazyColorChannel(ownerId, stableKey, ChShadowColor, snap.ShadowColor, style.ShadowColor, in palette, in spec, ref anyAnimating);
            }

            style.ShadowOffsetX = StepLazyScalarChannel(ownerId, stableKey, ChShadowOffsetX, snap.ShadowOffsetX, style.ShadowOffsetX, in spec, ref anyAnimating, out _);
            style.ShadowOffsetY = StepLazyScalarChannel(ownerId, stableKey, ChShadowOffsetY, snap.ShadowOffsetY, style.ShadowOffsetY, in spec, ref anyAnimating, out _);
            style.ShadowBlur = MathF.Max(0f, StepLazyScalarChannel(ownerId, stableKey, ChShadowBlur, snap.ShadowBlur, style.ShadowBlur, in spec, ref anyAnimating, out _));
            style.ShadowSpread = StepLazyScalarChannel(ownerId, stableKey, ChShadowSpread, snap.ShadowSpread, style.ShadowSpread, in spec, ref anyAnimating, out _);
        }

        if ((props & TransitionProperty.BorderRadius) != 0)
        {
            float tl = MathF.Max(0f, StepLazyScalarChannel(ownerId, stableKey, ChRadiusTL, snap.BorderRadius.TopLeft, style.BorderRadius.TopLeft, in spec, ref anyAnimating, out _));
            float tr = MathF.Max(0f, StepLazyScalarChannel(ownerId, stableKey, ChRadiusTR, snap.BorderRadius.TopRight, style.BorderRadius.TopRight, in spec, ref anyAnimating, out _));
            float br = MathF.Max(0f, StepLazyScalarChannel(ownerId, stableKey, ChRadiusBR, snap.BorderRadius.BottomRight, style.BorderRadius.BottomRight, in spec, ref anyAnimating, out _));
            float bl = MathF.Max(0f, StepLazyScalarChannel(ownerId, stableKey, ChRadiusBL, snap.BorderRadius.BottomLeft, style.BorderRadius.BottomLeft, in spec, ref anyAnimating, out _));
            style.BorderRadius = new Corners(tl, tr, br, bl);
        }

        if (anyAnimating)
        {
            style.Flags |= StyleFlags.ActiveMotionNoSnap;
        }

        return anyAnimating;
    }

    /// <summary>
    /// Composes a built-in looping <see cref="PresetAnimation"/> (<c>animate-spin</c>/<c>pulse</c>/<c>bounce</c>/<c>ping</c>)
    /// onto <paramref name="effect"/> with automatic unvisited pruning and background pause (0 B GC).
    /// </summary>
    public void ApplyPresetAnimation(
        ComponentId ownerId,
        uint stableKey,
        ref Style style,
        ref VisualEffect effect,
        ref bool hasEffect,
        PresetAnimation preset)
    {
        if (!ownerId.IsValid || preset == PresetAnimation.None)
        {
            return;
        }

        switch (preset)
        {
            case PresetAnimation.Spin:
                {
                    float phase = UseLoopPhaseCore(ownerId, AnimationSlotScope.PresetLoop, stableKey, (byte)PresetAnimation.Spin, 1.0f, LoopMode.Repeat, isDecorative: true, out _);
                    effect.RotationRadians += phase * (MathF.PI * 2f);
                    break;
                }

            case PresetAnimation.Pulse:
                {
                    float phase = UseLoopPhaseCore(ownerId, AnimationSlotScope.PresetLoop, stableKey, (byte)PresetAnimation.Pulse, 1.0f, LoopMode.PingPong, isDecorative: true, out _);
                    float eased = EasingCurve.EaseInOut.Evaluate(phase);
                    effect.Opacity = Math.Clamp(effect.Opacity * (1f - (0.5f * eased)), 0f, 1f);
                    break;
                }

            case PresetAnimation.Bounce:
                {
                    float phase = UseLoopPhaseCore(ownerId, AnimationSlotScope.PresetLoop, stableKey, (byte)PresetAnimation.Bounce, 0.5f, LoopMode.PingPong, isDecorative: true, out _);
                    float eased = EasingCurve.EaseInOut.Evaluate(phase);
                    effect.TranslateY += -6f * eased;
                    break;
                }

            case PresetAnimation.Ping:
                {
                    float phase = UseLoopPhaseCore(ownerId, AnimationSlotScope.PresetLoop, stableKey, (byte)PresetAnimation.Ping, 1.0f, LoopMode.Repeat, isDecorative: true, out _);
                    float eased = EasingCurve.EaseOut.Evaluate(phase);
                    float scale = 1f + (0.75f * eased);
                    effect.ScaleX *= scale;
                    effect.ScaleY *= scale;
                    effect.Opacity = Math.Clamp(effect.Opacity * (1f - eased), 0f, 1f);
                    break;
                }

            default:
                return;
        }

        hasEffect = true;
        style.Flags |= StyleFlags.ActiveMotionNoSnap;
    }

    private float StepLazyScalarChannel(
        ComponentId ownerId,
        uint stableKey,
        byte channel,
        float previousTarget,
        float currentTarget,
        in TransitionSpec spec,
        ref bool anyAnimating,
        out bool channelActive)
    {
        int existingIdx = FindSlot(ownerId, AnimationSlotScope.Transition, stableKey, channel);
        bool targetChanged = MathF.Abs(currentTarget - previousTarget) > 1e-5f;

        if (existingIdx < 0 && !targetChanged)
        {
            channelActive = false;
            return currentTarget;
        }

        if (existingIdx < 0)
        {
            // Seed child slot at previousTarget first so retargeting animates smoothly from previousTarget -> currentTarget.
            if (spec.UseSpring)
            {
                SpringConfig springCfg = SpringConfig.Default;
                _ = UseSpringCore(ownerId, AnimationSlotScope.Transition, stableKey, channel, previousTarget, in springCfg, pruneOnUnvisited: true, out _);
            }
            else
            {
                _ = UseTweenCore(ownerId, AnimationSlotScope.Transition, stableKey, channel, previousTarget, spec.DurationSeconds, in spec.Curve, pruneOnUnvisited: true, out _);
            }
        }

        // Update snapshot slot's stored target before returning the interpolated value.
        int snapIdx = FindSnapshotSlot(ownerId, stableKey);
        if (snapIdx >= 0)
        {
            UpdateSnapshotScalar(ref _snapshotSlots[snapIdx], channel, currentTarget);
        }

        float value;
        bool active;
        if (spec.UseSpring)
        {
            SpringConfig springCfg = SpringConfig.Default;
            value = UseSpringCore(ownerId, AnimationSlotScope.Transition, stableKey, channel, currentTarget, in springCfg, pruneOnUnvisited: true, out active);
        }
        else
        {
            value = UseTweenCore(ownerId, AnimationSlotScope.Transition, stableKey, channel, currentTarget, spec.DurationSeconds, in spec.Curve, pruneOnUnvisited: true, out active);
        }

        if (!active)
        {
            // Settled: free child slot immediately so resting elements occupy 0 scalar slots.
            int settledIdx = FindSlot(ownerId, AnimationSlotScope.Transition, stableKey, channel);
            if (settledIdx >= 0)
            {
                ReleaseSlotAt(settledIdx);
            }

            channelActive = false;
            return currentTarget;
        }

        anyAnimating = true;
        channelActive = true;
        return value;
    }

    private ColorToken StepLazyColorChannel(
        ComponentId ownerId,
        uint stableKey,
        byte channel,
        ColorToken previousTarget,
        ColorToken currentTarget,
        in ThemePalette palette,
        in TransitionSpec spec,
        ref bool anyAnimating)
    {
        int existingIdx = FindColorSlot(ownerId, AnimationSlotScope.Transition, stableKey, channel);
        bool targetChanged = currentTarget != previousTarget;

        if (existingIdx < 0 && !targetChanged)
        {
            return currentTarget;
        }

        if (existingIdx < 0)
        {
            _ = UseColorTransitionCore(
                ownerId,
                AnimationSlotScope.Transition,
                stableKey,
                channel,
                previousTarget,
                in palette,
                spec.DurationSeconds,
                in spec.Curve,
                pruneOnUnvisited: true,
                out _);
        }

        int snapIdx = FindSnapshotSlot(ownerId, stableKey);
        if (snapIdx >= 0)
        {
            UpdateSnapshotColor(ref _snapshotSlots[snapIdx], channel, currentTarget);
        }

        ColorToken result = UseColorTransitionCore(
            ownerId,
            AnimationSlotScope.Transition,
            stableKey,
            channel,
            currentTarget,
            in palette,
            spec.DurationSeconds,
            in spec.Curve,
            pruneOnUnvisited: true,
            out bool active);

        if (!active)
        {
            int settledIdx = FindColorSlot(ownerId, AnimationSlotScope.Transition, stableKey, channel);
            if (settledIdx >= 0)
            {
                ReleaseColorSlotAt(settledIdx);
            }

            return currentTarget;
        }

        anyAnimating = true;
        return result;
    }

    private ColorToken UseColorTransitionCore(
        ComponentId ownerId,
        AnimationSlotScope scope,
        uint key,
        byte channel,
        ColorToken target,
        in ThemePalette palette,
        float durationSeconds,
        in EasingCurve curve,
        bool pruneOnUnvisited,
        out bool isAnimating)
    {
        if (!ownerId.IsValid)
        {
            isAnimating = false;
            return target;
        }

        float dur = _reducedMotion ? 0f : (float.IsFinite(durationSeconds) && durationSeconds > 0f ? durationSeconds : 0f);
        ulong seq = ++_accessSeq;
        int idx = FindColorSlot(ownerId, scope, key, channel);
        if (idx >= 0)
        {
            ref ColorAnimationSlot slot = ref _colorSlots[idx];
            slot.LastAccessSeq = seq;
            slot.VisitedFrame = _currentFrame;
            slot.Curve = curve;
            slot.PruneOnUnvisited = pruneOnUnvisited;

            if (target != slot.TargetToken)
            {
                ThemeColorRgba fromRgba = slot.IsActive ? slot.CurrentRgba : palette.Resolve(slot.TargetToken);
                ThemeColorRgba toRgba = palette.Resolve(target);
                slot.TargetToken = target;
                if (dur <= 0f || fromRgba == toRgba)
                {
                    slot.StartRgba = toRgba;
                    slot.CurrentRgba = toRgba;
                    slot.TargetRgba = toRgba;
                    slot.Elapsed = 0f;
                    slot.Duration = 0f;
                    if (slot.IsActive)
                    {
                        slot.IsActive = false;
                        _activeColorCount--;
                    }
                }
                else
                {
                    slot.StartRgba = fromRgba;
                    slot.CurrentRgba = fromRgba;
                    slot.TargetRgba = toRgba;
                    slot.Elapsed = 0f;
                    slot.Duration = dur;
                    if (!slot.IsActive)
                    {
                        slot.IsActive = true;
                        _activeColorCount++;
                    }
                }
            }
            else if (slot.IsActive && !target.IsLiteral)
            {
                // Mid-flight Light/Dark theme swap: smoothly redirect endpoint toward the new palette's color.
                ThemeColorRgba resolved = palette.Resolve(target);
                if (resolved != slot.TargetRgba)
                {
                    slot.TargetRgba = resolved;
                    float t = slot.Duration > 0f ? Math.Clamp(slot.Elapsed / slot.Duration, 0f, 1f) : 1f;
                    slot.CurrentRgba = ThemeColorRgba.Lerp(in slot.StartRgba, in slot.TargetRgba, slot.Curve.Evaluate(t));
                }
            }

            isAnimating = slot.IsActive;
            return slot.IsActive
                ? ColorToken.FromHexRgba(slot.CurrentRgba.ToHexRgba())
                : slot.TargetToken;
        }

        int freeIdx = AcquireColorSlotIndex();
        if (freeIdx < 0)
        {
            isAnimating = false;
            return target;
        }

        ThemeColorRgba initialRgba = palette.Resolve(target);
        ref ColorAnimationSlot created = ref _colorSlots[freeIdx];
        created = default;
        created.OwnerId = ownerId;
        created.Scope = scope;
        created.Channel = channel;
        created.Key = key;
        created.TargetToken = target;
        created.StartRgba = initialRgba;
        created.CurrentRgba = initialRgba;
        created.TargetRgba = initialRgba;
        created.Duration = dur;
        created.Curve = curve;
        created.LastAccessSeq = seq;
        created.VisitedFrame = _currentFrame;
        created.PruneOnUnvisited = pruneOnUnvisited;
        created.IsAllocated = true;

        isAnimating = false;
        return target;
    }

    /// <summary>
    /// Marks every component currently owning an active <see cref="ColorToken"/> transition dirty on
    /// <paramref name="host"/> so memoized children re-resolve target palette colors on a Light/Dark theme swap (0 B GC).
    /// </summary>
    public void MarkActiveColorOwnersDirty(IComponentHost host)
    {
        ArgumentNullException.ThrowIfNull(host);
        if (_activeColorCount <= 0)
        {
            return;
        }

        for (int i = 0; i < _colorSlots.Length; i++)
        {
            ref readonly ColorAnimationSlot slot = ref _colorSlots[i];
            if (slot.IsAllocated && slot.IsActive && slot.OwnerId.IsValid)
            {
                host.MarkComponentDirty(slot.OwnerId);
            }
        }
    }

    private bool StepColorSlots(float dt, IComponentHost? host)
    {
        bool anyStepped = false;
        for (int i = 0; i < _colorSlots.Length; i++)
        {
            ref ColorAnimationSlot slot = ref _colorSlots[i];
            if (!slot.IsAllocated || !slot.IsActive)
            {
                continue;
            }

            anyStepped = true;
            slot.Elapsed += dt;
            if (slot.Duration <= 0f || slot.Elapsed >= slot.Duration)
            {
                slot.Elapsed = slot.Duration;
                slot.CurrentRgba = slot.TargetRgba;
                slot.IsActive = false;
                _activeColorCount--;
            }
            else
            {
                float t = Math.Clamp(slot.Elapsed / slot.Duration, 0f, 1f);
                float eased = slot.Curve.Evaluate(t);
                slot.CurrentRgba = ThemeColorRgba.Lerp(in slot.StartRgba, in slot.TargetRgba, eased);
            }

            host?.MarkComponentDirty(slot.OwnerId);
        }

        return anyStepped;
    }

    private void RollbackColorAndSnapshotFromAccessSeq(ulong accessSeqBefore, uint currentFrame)
    {
        if (_allocatedColorCount > 0)
        {
            for (int i = 0; i < _colorSlots.Length; i++)
            {
                if (_colorSlots[i].IsAllocated &&
                    _colorSlots[i].VisitedFrame == currentFrame &&
                    _colorSlots[i].LastAccessSeq > accessSeqBefore)
                {
                    ReleaseColorSlotAt(i);
                }
            }
        }

        if (_allocatedSnapshotCount > 0)
        {
            for (int i = 0; i < _snapshotSlots.Length; i++)
            {
                if (_snapshotSlots[i].IsAllocated &&
                    _snapshotSlots[i].VisitedFrame == currentFrame &&
                    _snapshotSlots[i].LastAccessSeq > accessSeqBefore)
                {
                    _snapshotSlots[i] = default;
                    _allocatedSnapshotCount--;
                }
            }
        }
    }

    private void TouchColorAndSnapshotSlots(ComponentId ownerId, uint currentFrame)
    {
        if (_allocatedColorCount > 0)
        {
            for (int i = 0; i < _colorSlots.Length; i++)
            {
                if (_colorSlots[i].IsAllocated && _colorSlots[i].OwnerId == ownerId)
                {
                    _colorSlots[i].VisitedFrame = currentFrame;
                }
            }
        }

        if (_allocatedSnapshotCount > 0)
        {
            for (int i = 0; i < _snapshotSlots.Length; i++)
            {
                if (_snapshotSlots[i].IsAllocated && _snapshotSlots[i].OwnerId == ownerId)
                {
                    _snapshotSlots[i].VisitedFrame = currentFrame;
                }
            }
        }
    }

    private int PruneUnvisitedColorAndSnapshotSlots(uint currentFrame)
    {
        int pruned = 0;
        if (_allocatedColorCount > 0)
        {
            for (int i = 0; i < _colorSlots.Length; i++)
            {
                ref ColorAnimationSlot slot = ref _colorSlots[i];
                if (!slot.IsAllocated || !slot.PruneOnUnvisited || slot.VisitedFrame == currentFrame)
                {
                    continue;
                }

                if (slot.IsActive)
                {
                    _activeColorCount--;
                }

                slot = default;
                _allocatedColorCount--;
                pruned++;
            }
        }

        if (_allocatedSnapshotCount > 0)
        {
            for (int i = 0; i < _snapshotSlots.Length; i++)
            {
                ref TransitionSnapshotSlot snap = ref _snapshotSlots[i];
                if (!snap.IsAllocated || snap.VisitedFrame == currentFrame)
                {
                    continue;
                }

                snap = default;
                _allocatedSnapshotCount--;
                pruned++;
            }
        }

        return pruned;
    }

    private int ReleaseColorAndSnapshotSlotsForComponent(ComponentId ownerId)
    {
        int released = 0;
        if (_allocatedColorCount > 0)
        {
            for (int i = 0; i < _colorSlots.Length; i++)
            {
                ref ColorAnimationSlot slot = ref _colorSlots[i];
                if (!slot.IsAllocated || slot.OwnerId != ownerId)
                {
                    continue;
                }

                if (slot.IsActive)
                {
                    _activeColorCount--;
                }

                slot = default;
                _allocatedColorCount--;
                released++;
            }
        }

        if (_allocatedSnapshotCount > 0)
        {
            for (int i = 0; i < _snapshotSlots.Length; i++)
            {
                ref TransitionSnapshotSlot snap = ref _snapshotSlots[i];
                if (!snap.IsAllocated || snap.OwnerId != ownerId)
                {
                    continue;
                }

                snap = default;
                _allocatedSnapshotCount--;
                released++;
            }
        }

        return released;
    }

    private int FindColorSlot(ComponentId ownerId, AnimationSlotScope scope, uint key, byte channel)
    {
        for (int i = 0; i < _colorSlots.Length; i++)
        {
            ref readonly ColorAnimationSlot slot = ref _colorSlots[i];
            if (slot.IsAllocated &&
                slot.OwnerId == ownerId &&
                slot.Scope == scope &&
                slot.Key == key &&
                slot.Channel == channel)
            {
                return i;
            }
        }

        return -1;
    }

    private void ReleaseColorSlotAt(int idx)
    {
        if (idx < 0 || idx >= _colorSlots.Length || !_colorSlots[idx].IsAllocated)
        {
            return;
        }

        if (_colorSlots[idx].IsActive)
        {
            _activeColorCount--;
        }

        _colorSlots[idx] = default;
        _allocatedColorCount--;
    }

    private int AcquireColorSlotIndex()
    {
        if (_allocatedColorCount < _colorSlots.Length)
        {
            for (int i = 0; i < _colorSlots.Length; i++)
            {
                if (!_colorSlots[i].IsAllocated)
                {
                    _allocatedColorCount++;
                    return i;
                }
            }
        }

        int victim = -1;
        ulong oldestSeq = ulong.MaxValue;
        for (int i = 0; i < _colorSlots.Length; i++)
        {
            ref readonly ColorAnimationSlot slot = ref _colorSlots[i];
            if (slot.IsAllocated && !slot.IsActive && slot.LastAccessSeq < oldestSeq)
            {
                oldestSeq = slot.LastAccessSeq;
                victim = i;
            }
        }

        return victim;
    }

    private int FindSnapshotSlot(ComponentId ownerId, uint stableKey)
    {
        for (int i = 0; i < _snapshotSlots.Length; i++)
        {
            ref readonly TransitionSnapshotSlot s = ref _snapshotSlots[i];
            if (s.IsAllocated && s.OwnerId == ownerId && s.StableKey == stableKey)
            {
                return i;
            }
        }

        return -1;
    }

    private int AcquireSnapshotSlotIndex()
    {
        if (_allocatedSnapshotCount < _snapshotSlots.Length)
        {
            for (int i = 0; i < _snapshotSlots.Length; i++)
            {
                if (!_snapshotSlots[i].IsAllocated)
                {
                    _allocatedSnapshotCount++;
                    return i;
                }
            }
        }

        int victim = -1;
        ulong oldestSeq = ulong.MaxValue;
        for (int i = 0; i < _snapshotSlots.Length; i++)
        {
            if (_snapshotSlots[i].IsAllocated && _snapshotSlots[i].LastAccessSeq < oldestSeq)
            {
                oldestSeq = _snapshotSlots[i].LastAccessSeq;
                victim = i;
            }
        }

        return victim;
    }

    private static void WriteSnapshot(ref TransitionSnapshotSlot snap, in Style style, in VisualEffect effect)
    {
        snap.Background = style.Background;
        snap.BorderColor = style.BorderColor;
        snap.TextColor = style.TextColor;
        snap.ShadowColor = style.ShadowColor;
        snap.ShadowOffsetX = style.ShadowOffsetX;
        snap.ShadowOffsetY = style.ShadowOffsetY;
        snap.ShadowBlur = style.ShadowBlur;
        snap.ShadowSpread = style.ShadowSpread;
        snap.BorderRadius = style.BorderRadius;
        snap.Opacity = effect.Opacity;
        snap.TranslateX = effect.TranslateX;
        snap.TranslateY = effect.TranslateY;
        snap.ScaleX = effect.ScaleX;
        snap.ScaleY = effect.ScaleY;
        snap.RotationRadians = effect.RotationRadians;
    }

    private static void UpdateSnapshotScalar(ref TransitionSnapshotSlot snap, byte channel, float value)
    {
        switch (channel)
        {
            case ChOpacity: snap.Opacity = value; break;
            case ChTranslateX: snap.TranslateX = value; break;
            case ChTranslateY: snap.TranslateY = value; break;
            case ChScaleX: snap.ScaleX = value; break;
            case ChScaleY: snap.ScaleY = value; break;
            case ChRotation: snap.RotationRadians = value; break;
            case ChShadowOffsetX: snap.ShadowOffsetX = value; break;
            case ChShadowOffsetY: snap.ShadowOffsetY = value; break;
            case ChShadowBlur: snap.ShadowBlur = value; break;
            case ChShadowSpread: snap.ShadowSpread = value; break;
            case ChRadiusTL: snap.BorderRadius = new Corners(value, snap.BorderRadius.TopRight, snap.BorderRadius.BottomRight, snap.BorderRadius.BottomLeft); break;
            case ChRadiusTR: snap.BorderRadius = new Corners(snap.BorderRadius.TopLeft, value, snap.BorderRadius.BottomRight, snap.BorderRadius.BottomLeft); break;
            case ChRadiusBR: snap.BorderRadius = new Corners(snap.BorderRadius.TopLeft, snap.BorderRadius.TopRight, value, snap.BorderRadius.BottomLeft); break;
            case ChRadiusBL: snap.BorderRadius = new Corners(snap.BorderRadius.TopLeft, snap.BorderRadius.TopRight, snap.BorderRadius.BottomRight, value); break;
        }
    }

    private static void UpdateSnapshotColor(ref TransitionSnapshotSlot snap, byte channel, ColorToken value)
    {
        switch (channel)
        {
            case ChBackground: snap.Background = value; break;
            case ChBorderColor: snap.BorderColor = value; break;
            case ChTextColor: snap.TextColor = value; break;
            case ChShadowColor: snap.ShadowColor = value; break;
        }
    }

    private struct ColorAnimationSlot
    {
        public ComponentId OwnerId;
        public AnimationSlotScope Scope;
        public byte Channel;
        public uint Key;
        public ColorToken TargetToken;
        public ThemeColorRgba StartRgba;
        public ThemeColorRgba CurrentRgba;
        public ThemeColorRgba TargetRgba;
        public float Elapsed;
        public float Duration;
        public EasingCurve Curve;
        public ulong LastAccessSeq;
        public uint VisitedFrame;
        public bool PruneOnUnvisited;
        public bool IsActive;
        public bool IsAllocated;
    }

    private struct TransitionSnapshotSlot
    {
        public ComponentId OwnerId;
        public uint StableKey;
        public ColorToken Background;
        public ColorToken BorderColor;
        public ColorToken TextColor;
        public ColorToken ShadowColor;
        public float ShadowOffsetX;
        public float ShadowOffsetY;
        public float ShadowBlur;
        public float ShadowSpread;
        public Corners BorderRadius;
        public float Opacity;
        public float TranslateX;
        public float TranslateY;
        public float ScaleX;
        public float ScaleY;
        public float RotationRadians;
        public ulong LastAccessSeq;
        public uint VisitedFrame;
        public bool IsAllocated;
    }
}
