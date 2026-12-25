namespace Ravia.Controls;

/// <summary>
/// Internal zero-GC root style resolution helper shared across all 55 concrete <c>Ravia.Controls</c>
/// components, enforcing the frozen <c>M16</c> precedence chain
/// (<c>visualDefaults -&gt; globalBase -&gt; scopes -&gt; variant -&gt; publicClass -&gt; local Style</c>),
/// provider-free fast paths for unstyled/private controls, single-slot <see cref="VisualEffect"/>
/// composition, zero-copy multi-channel application with reduced-transparency backdrop fallbacks,
/// post-merge accessibility / focus-ring / touch-target safety invariants, and strictly-masked label
/// typography propagation.
/// </summary>
internal static class ControlRootStyleHelper
{
    /// <summary>
    /// Resolves a control's root <see cref="Style"/> and <see cref="StyleOverride"/> through the
    /// public <see cref="FrameBuilder"/> styling contract (0 B GC).
    /// </summary>
    public static Style ResolveRoot(
        scoped ref FrameBuilder b,
        in Style structuralBase,
        in StyleOverride visualDefaults,
        in StyleOverride localOverride,
        StyleVariantId variant,
        StyleClassId publicClass,
        bool unstyled,
        StyleConditionFlags conditions,
        bool suppressGlobalRules,
        bool attachVisualEffect,
        out StyleOverride resolved)
    {
        b.MarkStyledRootConditions(conditions);

        if (suppressGlobalRules || (unstyled && !publicClass.IsValid))
        {
            StyleOverride acc = unstyled ? StyleOverride.None : visualDefaults;
            resolved = localOverride.HasAny ? StyleOverride.Merge(in acc, in localOverride) : acc;
            return attachVisualEffect
                ? b.BuildStyle(in structuralBase, in resolved)
                : resolved.Apply(in structuralBase);
        }

        IStyleProvider? provider = b.ActiveStyleProvider;
        StyleBreakpointBucket breakpoint = provider is not null &&
            ((!unstyled && b.CurrentStyleTarget.IsValid && provider.HasTarget(b.CurrentStyleTarget)) ||
             (publicClass.IsValid && provider.HasPublicClass(publicClass)))
            ? b.GetActiveBreakpointBucket()
            : StyleBreakpointBucket.None;

        ComponentStyleContext ctx = b.GetComponentStyle(
            variant: variant,
            unstyled: unstyled,
            conditions: conditions,
            breakpoint: breakpoint);

        resolved = ctx.ResolveRoot(in visualDefaults, in localOverride, publicClass, out _);
        return attachVisualEffect
            ? b.BuildStyle(in structuralBase, in resolved)
            : resolved.Apply(in structuralBase);
    }

    /// <summary>
    /// Applies all non-<see cref="Style"/> channels carried by <paramref name="resolved"/>
    /// (<see cref="NodeExt"/>, <see cref="GradientSpec"/>, <see cref="NodeEffectPatch"/>,
    /// <see cref="NodeLayoutPatch"/>, and optional <see cref="NodeFxPatch"/>) onto
    /// <paramref name="nodeIndex"/> without copying <see cref="StyleOverride"/> (0 B GC).
    /// </summary>
    public static void ApplyChannels(
        scoped ref FrameBuilder b,
        uint nodeIndex,
        in StyleOverride resolved,
        ThemeColorId glassFallbackColor = ThemeColorId.Surface,
        bool applyFxPatch = true,
        bool clearPerSideBorders = false)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        b.MarkStyledRootNode(nodeIndex);

        bool hasNonStyle =
            resolved.HasNodeExt ||
            resolved.HasGradient ||
            resolved.HasEffects ||
            resolved.HasLayoutPatch ||
            (applyFxPatch && resolved.HasFxPatch) ||
            (resolved.Mask & StyleOverrideMask.BorderWidth) != 0;

        if (hasNonStyle)
        {
            b.ApplyStyleChannels(nodeIndex, in resolved, applyFxPatch);

            bool hasActiveBackdropGlass = applyFxPatch &&
                (resolved.FxPatch.Mask & NodeFxPatchMask.BackdropGlass) != 0 &&
                resolved.FxPatch.BackdropFxKind != GpuFxKind.None;
            bool hasActiveBackdropBlur =
                (resolved.Effects.Mask & NodeEffectPatchMask.BackdropBlur) != 0 &&
                resolved.Effects.BackdropBlurPx > 0f;

            if ((hasActiveBackdropGlass || hasActiveBackdropBlur) &&
                (resolved.Effects.Mask & NodeEffectPatchMask.BackdropFallbackColor) == 0)
            {
                var fallbackPatch = new NodeEffectPatch(
                    NodeEffectPatchMask.BackdropFallbackColor,
                    backdropFallbackColor: ColorToken.FromTheme(glassFallbackColor),
                    backdropFallbackSolid: false);
                b.ApplyNodeEffectPatch(nodeIndex, in fallbackPatch);
            }
        }

        if (clearPerSideBorders)
        {
            b.ClearNodePerSideBorders(nodeIndex);
        }
    }

    /// <summary>
    /// Safety-layer touch target floor applied after <see cref="ResolveRoot"/> without shrinking
    /// larger explicit pixel or percentage dimensions (0 B GC).
    /// </summary>
    public static void EnforceTouchMinSize(
        ref Style style,
        InputModality modality,
        bool enforceMinHeight = true,
        bool enforceMinWidth = false,
        float minTouchPt = ControlMetrics.MinTouchTargetPt)
    {
        if (modality != InputModality.Touch)
        {
            return;
        }

        if (enforceMinHeight &&
            (style.MinHeight.Unit == DimensionUnit.Auto ||
             (style.MinHeight.Unit == DimensionUnit.Pixels && !(style.MinHeight.Value >= minTouchPt))))
        {
            style.MinHeight = Dimension.Px(minTouchPt);
        }

        if (enforceMinWidth &&
            (style.MinWidth.Unit == DimensionUnit.Auto ||
             (style.MinWidth.Unit == DimensionUnit.Pixels && !(style.MinWidth.Value >= minTouchPt))))
        {
            style.MinWidth = Dimension.Px(minTouchPt);
        }
    }

    /// <summary>
    /// Safety-layer keyboard focus ring enforcement applied after <see cref="ResolveRoot"/> so local
    /// <c>border-0</c> or <c>Unstyled="true"</c> cannot hide keyboard focus visibility (0 B GC).
    /// </summary>
    public static void ApplyFocusRingBorder(ref Style style, float minWidth = 1.5f)
    {
        style.BorderWidth = MathF.Max(style.BorderWidth, minWidth);
        style.BorderColor = ColorToken.FromTheme(ThemeColorId.FocusRing);
    }

    /// <summary>
    /// Attaches a single composed <see cref="VisualEffect"/> multiplying any resolved opacity by
    /// <paramref name="dimOpacity"/> while preserving resolved translate/scale/rotation channels (0 B GC).
    /// Callers must pass <c>attachVisualEffect: false</c> to <see cref="ResolveRoot"/> when calling this.
    /// </summary>
    public static void AttachDisabledDim(
        scoped ref FrameBuilder b,
        ref Style style,
        in StyleOverride resolved,
        float dimOpacity = 0.55f)
    {
        VisualEffect fx = VisualEffect.Identity;
        resolved.ApplyVisualEffectTo(ref fx);
        fx.Opacity = Math.Clamp(fx.Opacity * dimOpacity, 0f, 1f);
        b.AttachVisualEffect(ref style, in fx);
    }

    /// <summary>
    /// Attaches a single composed <see cref="VisualEffect"/> combining resolved transforms/opacity
    /// with structural control motion (drawer slide, sheet translate, spinner rotation, or idle dim; 0 B GC).
    /// Callers must pass <c>attachVisualEffect: false</c> to <see cref="ResolveRoot"/> when calling this.
    /// </summary>
    public static void AttachComposedVisualEffect(
        scoped ref FrameBuilder b,
        ref Style style,
        in StyleOverride resolved,
        float addTranslateX = 0f,
        float addTranslateY = 0f,
        float addRotationRadians = 0f,
        float? overrideOriginX = null,
        float? overrideOriginY = null,
        float? multiplyOpacity = null)
    {
        VisualEffect fx = VisualEffect.Identity;
        resolved.ApplyVisualEffectTo(ref fx);
        fx.TranslateX += addTranslateX;
        fx.TranslateY += addTranslateY;
        fx.RotationRadians += addRotationRadians;
        if (overrideOriginX.HasValue)
        {
            fx.OriginX = overrideOriginX.Value;
        }

        if (overrideOriginY.HasValue)
        {
            fx.OriginY = overrideOriginY.Value;
        }

        if (multiplyOpacity.HasValue)
        {
            fx.Opacity = Math.Clamp(fx.Opacity * multiplyOpacity.Value, 0f, 1f);
        }

        b.AttachVisualEffect(ref style, in fx);
    }

    /// <summary>
    /// Propagates strictly-masked root typography overrides (<see cref="StyleOverrideMask.FontSize"/>,
    /// <see cref="StyleOverrideMask.FontWeight"/>, <see cref="StyleOverrideMask.LineHeight"/>,
    /// <see cref="StyleOverrideMask.TextColor"/>) onto <paramref name="labelStyle"/> without altering
    /// unmasked control-specific label defaults (0 B GC).
    /// </summary>
    public static void ApplyTextTypography(
        ref Style labelStyle,
        in Style rootStyle,
        in StyleOverride resolved)
    {
        StyleOverrideMask m = resolved.Mask;
        if ((m & StyleOverrideMask.FontSize) != 0 && rootStyle.FontSize > 0f)
        {
            labelStyle.FontSize = rootStyle.FontSize;
        }

        if ((m & StyleOverrideMask.FontWeight) != 0 && rootStyle.FontWeight > 0)
        {
            labelStyle.FontWeight = rootStyle.FontWeight;
        }

        if ((m & StyleOverrideMask.LineHeight) != 0)
        {
            labelStyle.LineHeight = rootStyle.LineHeight;
        }

        if ((m & StyleOverrideMask.TextColor) != 0)
        {
            labelStyle.TextColor = rootStyle.TextColor;
        }
    }

    /// <summary>
    /// Propagates typography-only <see cref="NodeExtPatch"/> channels (font-family, italic/underline,
    /// letter-spacing) from <paramref name="resolved"/> onto <paramref name="labelIndex"/> (0 B GC).
    /// </summary>
    public static void ApplyLabelNodeExt(
        scoped ref FrameBuilder b,
        uint labelIndex,
        in StyleOverride resolved) =>
        b.ApplyTypographyNodeExt(labelIndex, in resolved);

    /// <summary>
    /// Strips default visual chrome from an inner composite trigger box when <paramref name="unstyled"/>
    /// is <c>true</c>, preserving focus ring visibility and touch sizing (0 B GC).
    /// </summary>
    public static void StripUnstyledTriggerChrome(ref Style triggerStyle, bool unstyled, bool showFocusRing)
    {
        if (!unstyled)
        {
            return;
        }

        triggerStyle.Background = ColorToken.Transparent;
        triggerStyle.BorderRadius = Corners.Zero;
        if (!showFocusRing)
        {
            triggerStyle.BorderWidth = 0f;
            triggerStyle.BorderColor = ColorToken.Transparent;
        }
    }
}
