namespace Ravia;

public readonly partial struct StyleOverride
{
    /// <summary>True when this override specifies any <see cref="NodeEffectPatch"/> channel.</summary>
    public bool HasEffects => (Mask & StyleOverrideMask.Effects) != 0 && Effects.HasAny;

    /// <summary>Returns a copy setting <c>BackdropFilter</c> logical blur sigma in points (<c>0</c> clears backdrop).</summary>
    public StyleOverride WithBackdropBlur(float blurPx)
    {
        NodeEffectPatch delta = blurPx > 0f && float.IsFinite(blurPx)
            ? new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: blurPx)
            : new NodeEffectPatch(NodeEffectPatchMask.ClearBackdrop);
        return WithEffectPatch(in delta);
    }

    /// <summary>Returns a copy setting <c>BackdropFilter</c> CSS Rec. 709 saturation multiplier (<c>0</c> = grayscale, <c>1.5</c> = vivid).</summary>
    public StyleOverride WithBackdropSaturation(float saturation)
    {
        var delta = new NodeEffectPatch(NodeEffectPatchMask.BackdropSaturation, backdropSaturation: saturation);
        return WithEffectPatch(in delta);
    }

    /// <summary>Returns a copy setting the fallback fill color used when <c>BackdropFilter</c> degrades under reduced transparency.</summary>
    public StyleOverride WithBackdropFallbackColor(ColorToken fallbackColor, bool forceSolid = false)
    {
        NodeEffectPatchMask m = NodeEffectPatchMask.BackdropFallbackColor;
        if (forceSolid)
        {
            m |= NodeEffectPatchMask.BackdropFallbackSolid;
        }

        var delta = new NodeEffectPatch(m, backdropFallbackColor: fallbackColor, backdropFallbackSolid: forceSolid);
        return WithEffectPatch(in delta);
    }

    /// <summary>Returns a copy setting foreground subtree blur sigma in points (<c>0</c> clears foreground blur).</summary>
    public StyleOverride WithBlur(float blurPx)
    {
        NodeEffectPatch delta = blurPx > 0f && float.IsFinite(blurPx)
            ? new NodeEffectPatch(NodeEffectPatchMask.ForegroundBlur, foregroundBlurPx: blurPx)
            : new NodeEffectPatch(NodeEffectPatchMask.ClearForegroundBlur);
        return WithEffectPatch(in delta);
    }

    /// <summary>
    /// Returns a copy configuring up to <c>4</c> stacked outer drop shadows in back-to-front paint order
    /// (slot 0 writes inline <see cref="Style"/> shadow fields; slots 1..3 populate <see cref="NodeEffectPatch"/>).
    /// </summary>
    public StyleOverride WithShadows(
        in ShadowLayer shadow0,
        in ShadowLayer? shadow1 = null,
        in ShadowLayer? shadow2 = null,
        in ShadowLayer? shadow3 = null)
    {
        Style nextValues = Values;
        nextValues.ShadowOffsetX = shadow0.OffsetX;
        nextValues.ShadowOffsetY = shadow0.OffsetY;
        nextValues.ShadowBlur = shadow0.BlurPx;
        nextValues.ShadowSpread = shadow0.SpreadPx;
        nextValues.ShadowColor = shadow0.Color;

        StyleOverrideMask nextMask = Mask |
            StyleOverrideMask.ShadowOffsetX |
            StyleOverrideMask.ShadowOffsetY |
            StyleOverrideMask.ShadowBlur |
            StyleOverrideMask.ShadowSpread |
            StyleOverrideMask.ShadowColor |
            StyleOverrideMask.Effects;

        byte count = 0;
        ExtraShadow e0 = default;
        ExtraShadow e1 = default;
        ExtraShadow e2 = default;
        if (shadow1 is ShadowLayer s1)
        {
            e0 = s1.ToExtraShadow();
            count = 1;
        }

        if (shadow2 is ShadowLayer s2)
        {
            if (count == 0)
            {
                e0 = s2.ToExtraShadow();
            }
            else
            {
                e1 = s2.ToExtraShadow();
            }

            count++;
        }

        if (shadow3 is ShadowLayer s3)
        {
            if (count == 0)
            {
                e0 = s3.ToExtraShadow();
            }
            else if (count == 1)
            {
                e1 = s3.ToExtraShadow();
            }
            else
            {
                e2 = s3.ToExtraShadow();
            }

            count++;
        }

        NodeEffectPatch delta = count > 0
            ? new NodeEffectPatch(
                NodeEffectPatchMask.ExtraShadows,
                extraShadowCount: count,
                extraShadow0: e0,
                extraShadow1: e1,
                extraShadow2: e2)
            : new NodeEffectPatch(NodeEffectPatchMask.ClearExtraShadows);

        NodeEffectPatch mergedFx = NodeEffectPatch.Merge(in Effects, in delta);
        return new StyleOverride(in nextValues, nextMask, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in mergedFx, in LayoutPatch, in FxPatch);
    }

    /// <summary>Returns a copy appending one additional outer shadow layer (up to 4 total layers).</summary>
    public StyleOverride AddShadow(in ShadowLayer shadow)
    {
        bool hasInlineShadow = (Mask & StyleOverrideMask.ShadowColor) != 0 && Values.ShadowColor.IsVisible;
        if (!hasInlineShadow)
        {
            return WithShadows(in shadow);
        }

        byte count = Effects.ExtraShadowCount;
        ExtraShadow e0 = Effects.ExtraShadow0;
        ExtraShadow e1 = Effects.ExtraShadow1;
        ExtraShadow e2 = Effects.ExtraShadow2;
        if (count == 0)
        {
            e0 = shadow.ToExtraShadow();
            count = 1;
        }
        else if (count == 1)
        {
            e1 = shadow.ToExtraShadow();
            count = 2;
        }
        else if (count == 2)
        {
            e2 = shadow.ToExtraShadow();
            count = 3;
        }
        else
        {
            return this;
        }

        var delta = new NodeEffectPatch(
            NodeEffectPatchMask.ExtraShadows,
            extraShadowCount: count,
            extraShadow0: e0,
            extraShadow1: e1,
            extraShadow2: e2);
        return WithEffectPatch(in delta);
    }

    /// <summary>Returns a copy merging <paramref name="delta"/> into <see cref="Effects"/> (0 B GC).</summary>
    public StyleOverride WithEffectPatch(in NodeEffectPatch delta)
    {
        if (!delta.HasAny)
        {
            return this;
        }

        NodeEffectPatch mergedEffects = NodeEffectPatch.Merge(in Effects, in delta);
        NodeFxPatch mergedFx = FxPatch;
        if ((delta.Mask & NodeEffectPatchMask.ClearBackdrop) != 0)
        {
            var clearGlass = new NodeFxPatch(NodeFxPatchMask.ClearBackdropGlass);
            mergedFx = NodeFxPatch.Merge(in mergedFx, in clearGlass);
        }

        return new StyleOverride(
            in Values,
            Mask | StyleOverrideMask.Effects,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in mergedEffects,
            in LayoutPatch,
            in mergedFx,
            ShadowColorIsFallback);
    }
}
