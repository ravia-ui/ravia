namespace Ravia.Controls;

internal static partial class ControlRootStyleHelper
{
    /// <summary>
    /// Resolves a control's root <see cref="Style"/> and <see cref="StyleOverride"/> while also
    /// returning the stack-only <see cref="ComponentStyleContext"/> for opt-in <c>@part</c> resolution
    /// without redundant provider or breakpoint reads (0 B GC).
    /// </summary>
    public static Style ResolveRootWithContext(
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
        out StyleOverride resolved,
        out ComponentStyleContext styleContext)
    {
        b.MarkStyledRootConditions(conditions);

        if (suppressGlobalRules || (unstyled && !publicClass.IsValid))
        {
            styleContext = new ComponentStyleContext(
                provider: null,
                target: StyleTargetId.None,
                variant: variant,
                isUnstyled: unstyled,
                activeConditions: conditions,
                breakpoint: StyleBreakpointBucket.None,
                scopes: StyleScopeChain.Empty,
                isRtl: false);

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

        styleContext = b.GetComponentStyle(
            variant: variant,
            unstyled: unstyled,
            conditions: conditions,
            breakpoint: breakpoint);

        resolved = styleContext.ResolveRoot(in visualDefaults, in localOverride, publicClass, out _);
        return attachVisualEffect
            ? b.BuildStyle(in structuralBase, in resolved)
            : resolved.Apply(in structuralBase);
    }

    /// <summary>
    /// Clones <paramref name="rootContext"/> on the stack with part-specific interactive
    /// <paramref name="partConditions"/> while preserving provider, target, variant, unstyled flag,
    /// breakpoint, and scope chain (0 B GC).
    /// </summary>
    public static ComponentStyleContext WithPartConditions(
        in ComponentStyleContext rootContext,
        StyleConditionFlags partConditions) =>
        new(
            rootContext.Provider,
            rootContext.Target,
            rootContext.Variant,
            rootContext.IsUnstyled,
            partConditions,
            rootContext.Breakpoint,
            in rootContext.Scopes,
            rootContext.IsRtl);

    /// <summary>
    /// Resolves an explicitly published composite <paramref name="part"/> against
    /// <paramref name="context"/> and applies it onto <paramref name="structuralBase"/> (0 B GC).
    /// </summary>
    public static Style ResolvePart(
        scoped ref FrameBuilder b,
        in ComponentStyleContext context,
        StylePartId part,
        in Style structuralBase,
        in StyleOverride visualDefaults,
        bool attachVisualEffect,
        out StyleOverride resolved)
    {
        resolved = context.ResolvePart(part, in visualDefaults, StyleOverride.None, out _);
        return attachVisualEffect
            ? b.BuildStyle(in structuralBase, in resolved)
            : resolved.Apply(in structuralBase);
    }

    /// <summary>
    /// Applies all non-<see cref="Style"/> channels carried by <paramref name="resolved"/> onto an
    /// inner composite part <paramref name="nodeIndex"/> with automatic reduced-transparency backdrop
    /// fallback, intentionally omitting <see cref="FrameBuilder.MarkStyledRootNode"/> so diagnostics
    /// keep <c>StyledRootNodeIndex</c> anchored strictly to the control root (0 B GC).
    /// </summary>
    public static void ApplyPartChannels(
        scoped ref FrameBuilder b,
        uint nodeIndex,
        in StyleOverride resolved,
        ThemeColorId glassFallbackColor = ThemeColorId.Surface,
        bool applyFxPatch = true,
        bool clearPerSideBorders = false,
        bool clearGradient = false)
    {
        if (nodeIndex == ElementNode.NoneIndex)
        {
            return;
        }

        if (clearGradient && resolved.HasGradient)
        {
            StyleOverride withoutGradient = resolved.ClearBackground();
            ApplyChannelsCore(ref b, nodeIndex, in withoutGradient, glassFallbackColor, applyFxPatch, clearPerSideBorders);
            return;
        }

        ApplyChannelsCore(ref b, nodeIndex, in resolved, glassFallbackColor, applyFxPatch, clearPerSideBorders);
    }

    private static void ApplyChannelsCore(
        scoped ref FrameBuilder b,
        uint nodeIndex,
        in StyleOverride resolved,
        ThemeColorId glassFallbackColor,
        bool applyFxPatch,
        bool clearPerSideBorders)
    {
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
}
