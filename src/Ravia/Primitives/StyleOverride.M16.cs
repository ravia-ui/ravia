namespace Ravia;

public readonly partial struct StyleOverride
{
    private const StyleOverrideMask OuterShadowInlineMask =
        StyleOverrideMask.ShadowOffsetX |
        StyleOverrideMask.ShadowOffsetY |
        StyleOverrideMask.ShadowBlur |
        StyleOverrideMask.ShadowSpread |
        StyleOverrideMask.ShadowColor;

    /// <summary>Fluent starting point identical to <see cref="None"/> for chaining <c>With*</c> builders.</summary>
    public static StyleOverride Empty => default;

    /// <summary>Returns a copy marking <see cref="Style.ShadowColor"/> as an implicit fallback preset color (or explicit when <paramref name="isFallback"/> is <c>false</c>) (0 B GC).</summary>
    public StyleOverride WithShadowColorFallback(bool isFallback = true) =>
        new(in Values, Mask, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, isFallback);

    internal StyleOverride(
        in Style values,
        StyleOverrideMask mask,
        in VisualEffect visualEffect,
        in NodeExtPatch nodeExt,
        in GradientSpec gradient,
        bool gradientCleared,
        in NodeEffectPatch effects,
        in NodeLayoutPatch layoutPatch,
        in NodeFxPatch fxPatch,
        bool shadowColorIsFallback)
        : this(in values, mask, in visualEffect, in nodeExt, in gradient, gradientCleared, in effects, in layoutPatch, in fxPatch)
    {
        ShadowColorIsFallback = shadowColorIsFallback && (Mask & StyleOverrideMask.ShadowColor) != 0;
    }

    internal static bool MergeOuterShadowFallback(in StyleOverride baseOverride, in StyleOverride topOverride, ref Style merged)
    {
        bool topHasShadowColor = (topOverride.Mask & StyleOverrideMask.ShadowColor) != 0;
        if (!topHasShadowColor)
        {
            return baseOverride.ShadowColorIsFallback;
        }

        if (!topOverride.ShadowColorIsFallback)
        {
            return false;
        }

        bool baseHasShadowColor = (baseOverride.Mask & StyleOverrideMask.ShadowColor) != 0;
        bool baseVisible = baseHasShadowColor && baseOverride.Values.ShadowColor.IsVisible;
        if (baseVisible)
        {
            merged.ShadowColor = baseOverride.Values.ShadowColor;
            return baseOverride.ShadowColorIsFallback;
        }

        merged.ShadowColor = topOverride.Values.ShadowColor;
        return !(baseHasShadowColor && !baseOverride.ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting symmetric vertical (<c>top</c>/<c>bottom</c>) and horizontal (<c>left</c>/<c>right</c>) <see cref="Style.Padding"/> edges (0 B GC).</summary>
    public StyleOverride WithPadding(float vertical, float horizontal) =>
        WithPadding(Edges.Symmetric(vertical, horizontal));

    /// <summary>Returns a copy setting horizontal (<c>left</c> and <c>right</c>) <see cref="Style.Padding"/> edges while preserving vertical edges (0 B GC).</summary>
    public StyleOverride WithPaddingX(float horizontal)
    {
        Style v = Values;
        v.Padding = new Edges(v.Padding.Top, horizontal, v.Padding.Bottom, horizontal);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting vertical (<c>top</c> and <c>bottom</c>) <see cref="Style.Padding"/> edges while preserving horizontal edges (0 B GC).</summary>
    public StyleOverride WithPaddingY(float vertical)
    {
        Style v = Values;
        v.Padding = new Edges(vertical, v.Padding.Right, vertical, v.Padding.Left);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.PaddingTop | StyleOverrideMask.PaddingBottom,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the top <see cref="Style.Padding"/> edge (0 B GC).</summary>
    public StyleOverride WithPaddingTop(float top)
    {
        Style v = Values;
        v.Padding = new Edges(top, v.Padding.Right, v.Padding.Bottom, v.Padding.Left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.PaddingTop, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the right <see cref="Style.Padding"/> edge (0 B GC).</summary>
    public StyleOverride WithPaddingRight(float right)
    {
        Style v = Values;
        v.Padding = new Edges(v.Padding.Top, right, v.Padding.Bottom, v.Padding.Left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.PaddingRight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the bottom <see cref="Style.Padding"/> edge (0 B GC).</summary>
    public StyleOverride WithPaddingBottom(float bottom)
    {
        Style v = Values;
        v.Padding = new Edges(v.Padding.Top, v.Padding.Right, bottom, v.Padding.Left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.PaddingBottom, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the left <see cref="Style.Padding"/> edge (0 B GC).</summary>
    public StyleOverride WithPaddingLeft(float left)
    {
        Style v = Values;
        v.Padding = new Edges(v.Padding.Top, v.Padding.Right, v.Padding.Bottom, left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.PaddingLeft, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting symmetric vertical (<c>top</c>/<c>bottom</c>) and horizontal (<c>left</c>/<c>right</c>) <see cref="Style.Margin"/> edges (0 B GC).</summary>
    public StyleOverride WithMargin(float vertical, float horizontal) =>
        WithMargin(Edges.Symmetric(vertical, horizontal));

    /// <summary>Returns a copy setting horizontal (<c>left</c> and <c>right</c>) <see cref="Style.Margin"/> edges while preserving vertical edges (0 B GC).</summary>
    public StyleOverride WithMarginX(float horizontal)
    {
        Style v = Values;
        v.Margin = new Edges(v.Margin.Top, horizontal, v.Margin.Bottom, horizontal);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.MarginLeft | StyleOverrideMask.MarginRight,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting vertical (<c>top</c> and <c>bottom</c>) <see cref="Style.Margin"/> edges while preserving horizontal edges (0 B GC).</summary>
    public StyleOverride WithMarginY(float vertical)
    {
        Style v = Values;
        v.Margin = new Edges(vertical, v.Margin.Right, vertical, v.Margin.Left);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.MarginTop | StyleOverrideMask.MarginBottom,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the top <see cref="Style.Margin"/> edge (0 B GC).</summary>
    public StyleOverride WithMarginTop(float top)
    {
        Style v = Values;
        v.Margin = new Edges(top, v.Margin.Right, v.Margin.Bottom, v.Margin.Left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.MarginTop, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the right <see cref="Style.Margin"/> edge (0 B GC).</summary>
    public StyleOverride WithMarginRight(float right)
    {
        Style v = Values;
        v.Margin = new Edges(v.Margin.Top, right, v.Margin.Bottom, v.Margin.Left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.MarginRight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the bottom <see cref="Style.Margin"/> edge (0 B GC).</summary>
    public StyleOverride WithMarginBottom(float bottom)
    {
        Style v = Values;
        v.Margin = new Edges(v.Margin.Top, v.Margin.Right, bottom, v.Margin.Left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.MarginBottom, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the left <see cref="Style.Margin"/> edge (0 B GC).</summary>
    public StyleOverride WithMarginLeft(float left)
    {
        Style v = Values;
        v.Margin = new Edges(v.Margin.Top, v.Margin.Right, v.Margin.Bottom, left);
        return new StyleOverride(in v, Mask | StyleOverrideMask.MarginLeft, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting both top corner radii (<c>TopLeft</c> and <c>TopRight</c>) (0 B GC).</summary>
    public StyleOverride WithRadiusTop(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(radius, radius, v.BorderRadius.BottomRight, v.BorderRadius.BottomLeft);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.RadiusTopLeft | StyleOverrideMask.RadiusTopRight,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting both right corner radii (<c>TopRight</c> and <c>BottomRight</c>) (0 B GC).</summary>
    public StyleOverride WithRadiusRight(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(v.BorderRadius.TopLeft, radius, radius, v.BorderRadius.BottomLeft);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.RadiusTopRight | StyleOverrideMask.RadiusBottomRight,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting both bottom corner radii (<c>BottomRight</c> and <c>BottomLeft</c>) (0 B GC).</summary>
    public StyleOverride WithRadiusBottom(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(v.BorderRadius.TopLeft, v.BorderRadius.TopRight, radius, radius);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.RadiusBottomRight | StyleOverrideMask.RadiusBottomLeft,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting both left corner radii (<c>TopLeft</c> and <c>BottomLeft</c>) (0 B GC).</summary>
    public StyleOverride WithRadiusLeft(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(radius, v.BorderRadius.TopRight, v.BorderRadius.BottomRight, radius);
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.RadiusTopLeft | StyleOverrideMask.RadiusBottomLeft,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the top-left <see cref="Style.BorderRadius"/> corner (0 B GC).</summary>
    public StyleOverride WithRadiusTopLeft(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(radius, v.BorderRadius.TopRight, v.BorderRadius.BottomRight, v.BorderRadius.BottomLeft);
        return new StyleOverride(in v, Mask | StyleOverrideMask.RadiusTopLeft, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the top-right <see cref="Style.BorderRadius"/> corner (0 B GC).</summary>
    public StyleOverride WithRadiusTopRight(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(v.BorderRadius.TopLeft, radius, v.BorderRadius.BottomRight, v.BorderRadius.BottomLeft);
        return new StyleOverride(in v, Mask | StyleOverrideMask.RadiusTopRight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the bottom-right <see cref="Style.BorderRadius"/> corner (0 B GC).</summary>
    public StyleOverride WithRadiusBottomRight(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(v.BorderRadius.TopLeft, v.BorderRadius.TopRight, radius, v.BorderRadius.BottomLeft);
        return new StyleOverride(in v, Mask | StyleOverrideMask.RadiusBottomRight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting only the bottom-left <see cref="Style.BorderRadius"/> corner (0 B GC).</summary>
    public StyleOverride WithRadiusBottomLeft(float radius)
    {
        Style v = Values;
        v.BorderRadius = new Corners(v.BorderRadius.TopLeft, v.BorderRadius.TopRight, v.BorderRadius.BottomRight, radius);
        return new StyleOverride(in v, Mask | StyleOverrideMask.RadiusBottomLeft, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>
    /// Returns a copy clearing uniform and per-side borders (<c>BorderWidth = 0</c> +
    /// <see cref="NodeLayoutPatchMask.ClearPerSideBorders"/>) while preserving border color, radius, padding, and FX (0 B GC).
    /// </summary>
    public StyleOverride ClearBorder() => WithBorderWidth(0f);

    /// <summary>Returns a copy clearing all four <see cref="Style.BorderRadius"/> corners to <see cref="Corners.Zero"/> (0 B GC).</summary>
    public StyleOverride ClearBorderRadius() => WithBorderRadius(Corners.Zero);

    /// <summary>
    /// Returns a copy clearing all inline and extra outer drop shadows (<c>shadow-none</c>) while preserving
    /// <see cref="NodeEffectPatchMask.RingShadow"/>, <see cref="NodeEffectPatchMask.RingColor"/>, backdrop blur,
    /// foreground blur, and <see cref="NodeFxPatch"/> channels (<c>InnerShadow</c>, <c>BackdropGlass</c>) (0 B GC).
    /// </summary>
    public StyleOverride ClearOuterShadow()
    {
        Style v = Values;
        v.ShadowOffsetX = 0f;
        v.ShadowOffsetY = 0f;
        v.ShadowBlur = 0f;
        v.ShadowSpread = 0f;
        v.ShadowColor = ColorToken.Transparent;

        var clearExtra = new NodeEffectPatch(NodeEffectPatchMask.ClearExtraShadows);
        NodeEffectPatch mergedEffects = NodeEffectPatch.Merge(in Effects, in clearExtra);
        return new StyleOverride(
            in v,
            Mask | OuterShadowInlineMask | StyleOverrideMask.Effects,
            in VisualEffect,
            in NodeExt,
            in Gradient,
            GradientCleared,
            in mergedEffects,
            in LayoutPatch,
            in FxPatch);
    }

    /// <summary>
    /// Returns a copy setting a solid <see cref="Style.Background"/> and explicitly clearing any base analytical GPU
    /// gradient (<see cref="GradientCleared"/> = <c>true</c>), while allowing higher-precedence <see cref="WithGradient"/>
    /// patches to layer above it (0 B GC).
    /// </summary>
    public StyleOverride WithSolidBackground(ColorToken background)
    {
        Style v = Values;
        v.Background = background;
        GradientSpec none = GradientSpec.None;
        return new StyleOverride(
            in v,
            Mask | StyleOverrideMask.Background | StyleOverrideMask.Gradient,
            in VisualEffect,
            in NodeExt,
            in none,
            gradientCleared: true,
            in Effects,
            in LayoutPatch,
            in FxPatch,
            ShadowColorIsFallback);
    }

    /// <summary>
    /// Returns a copy clearing <see cref="Style.Background"/> to <see cref="ColorToken.Transparent"/> and clearing
    /// any base analytical GPU gradient (<see cref="GradientCleared"/> = <c>true</c>) (0 B GC).
    /// </summary>
    public StyleOverride ClearBackground() => WithSolidBackground(ColorToken.Transparent);

    /// <summary>Returns a copy resetting <see cref="Style.Width"/> to <see cref="Dimension.Auto"/> (0 B GC).</summary>
    public StyleOverride ClearWidth() => WithWidth(Dimension.Auto);

    /// <summary>Returns a copy resetting <see cref="Style.Height"/> to <see cref="Dimension.Auto"/> (0 B GC).</summary>
    public StyleOverride ClearHeight() => WithHeight(Dimension.Auto);

    /// <summary>Returns a copy resetting <see cref="Style.MinWidth"/> to <see cref="Dimension.Auto"/> (0 B GC).</summary>
    public StyleOverride ClearMinWidth() => WithMinWidth(Dimension.Auto);

    /// <summary>Returns a copy resetting <see cref="Style.MaxWidth"/> to <see cref="Dimension.Auto"/> (0 B GC).</summary>
    public StyleOverride ClearMaxWidth() => WithMaxWidth(Dimension.Auto);

    /// <summary>Returns a copy resetting <see cref="Style.MinHeight"/> to <see cref="Dimension.Auto"/> (0 B GC).</summary>
    public StyleOverride ClearMinHeight() => WithMinHeight(Dimension.Auto);

    /// <summary>Returns a copy resetting <see cref="Style.MaxHeight"/> to <see cref="Dimension.Auto"/> (0 B GC).</summary>
    public StyleOverride ClearMaxHeight() => WithMaxHeight(Dimension.Auto);

    /// <summary>Returns a copy resetting <see cref="Style.FontWeight"/> to regular weight (<c>400</c>) (0 B GC).</summary>
    public StyleOverride ClearFontWeight() => WithFontWeight(400);

    /// <summary>Returns a copy resetting <see cref="Style.LineHeight"/> to auto (<c>0</c>, i.e. <c>1.35 * FontSize</c>) (0 B GC).</summary>
    public StyleOverride ClearLineHeight() => WithLineHeight(0f);

    /// <summary>
    /// Compares only the <see cref="Style"/> fields flagged by <paramref name="styleMask"/> (including packed
    /// <see cref="Style.Flags"/> bits) with 0 B GC so patches built from <c>default(Style)</c> and
    /// <see cref="Style.Default"/> compare equal whenever their effective behavior matches.
    /// </summary>
    internal static bool MaskedValuesEquals(in Style left, in Style right, StyleOverrideMask styleMask)
    {
        if ((styleMask & StyleOverrideMask.Direction) != 0 && left.Direction != right.Direction)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.JustifyContent) != 0 && left.JustifyContent != right.JustifyContent)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.AlignItems) != 0 && left.AlignItems != right.AlignItems)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.FlexWrap) != 0 && left.FlexWrap != right.FlexWrap)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.Position) != 0 && left.Position != right.Position)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.Overflow) != 0 && left.Overflow != right.Overflow)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.OverflowY) != 0 && left.OverflowY != right.OverflowY)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.FontWeight) != 0 && left.FontWeight != right.FontWeight)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.Width) != 0 && !left.Width.Equals(right.Width))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.Height) != 0 && !left.Height.Equals(right.Height))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.MinWidth) != 0 && !left.MinWidth.Equals(right.MinWidth))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.MinHeight) != 0 && !left.MinHeight.Equals(right.MinHeight))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.MaxWidth) != 0 && !left.MaxWidth.Equals(right.MaxWidth))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.MaxHeight) != 0 && !left.MaxHeight.Equals(right.MaxHeight))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.PaddingAll) != 0)
        {
            if (((styleMask & StyleOverrideMask.PaddingTop) != 0 && BitConverter.SingleToInt32Bits(left.Padding.Top) != BitConverter.SingleToInt32Bits(right.Padding.Top)) ||
                ((styleMask & StyleOverrideMask.PaddingRight) != 0 && BitConverter.SingleToInt32Bits(left.Padding.Right) != BitConverter.SingleToInt32Bits(right.Padding.Right)) ||
                ((styleMask & StyleOverrideMask.PaddingBottom) != 0 && BitConverter.SingleToInt32Bits(left.Padding.Bottom) != BitConverter.SingleToInt32Bits(right.Padding.Bottom)) ||
                ((styleMask & StyleOverrideMask.PaddingLeft) != 0 && BitConverter.SingleToInt32Bits(left.Padding.Left) != BitConverter.SingleToInt32Bits(right.Padding.Left)))
            {
                return false;
            }
        }

        if ((styleMask & StyleOverrideMask.MarginAll) != 0)
        {
            if (((styleMask & StyleOverrideMask.MarginTop) != 0 && BitConverter.SingleToInt32Bits(left.Margin.Top) != BitConverter.SingleToInt32Bits(right.Margin.Top)) ||
                ((styleMask & StyleOverrideMask.MarginRight) != 0 && BitConverter.SingleToInt32Bits(left.Margin.Right) != BitConverter.SingleToInt32Bits(right.Margin.Right)) ||
                ((styleMask & StyleOverrideMask.MarginBottom) != 0 && BitConverter.SingleToInt32Bits(left.Margin.Bottom) != BitConverter.SingleToInt32Bits(right.Margin.Bottom)) ||
                ((styleMask & StyleOverrideMask.MarginLeft) != 0 && BitConverter.SingleToInt32Bits(left.Margin.Left) != BitConverter.SingleToInt32Bits(right.Margin.Left)))
            {
                return false;
            }
        }

        if ((styleMask & StyleOverrideMask.InsetAll) != 0)
        {
            if (((styleMask & StyleOverrideMask.InsetTop) != 0 && BitConverter.SingleToInt32Bits(left.Inset.Top) != BitConverter.SingleToInt32Bits(right.Inset.Top)) ||
                ((styleMask & StyleOverrideMask.InsetRight) != 0 && BitConverter.SingleToInt32Bits(left.Inset.Right) != BitConverter.SingleToInt32Bits(right.Inset.Right)) ||
                ((styleMask & StyleOverrideMask.InsetBottom) != 0 && BitConverter.SingleToInt32Bits(left.Inset.Bottom) != BitConverter.SingleToInt32Bits(right.Inset.Bottom)) ||
                ((styleMask & StyleOverrideMask.InsetLeft) != 0 && BitConverter.SingleToInt32Bits(left.Inset.Left) != BitConverter.SingleToInt32Bits(right.Inset.Left)))
            {
                return false;
            }
        }

        if ((styleMask & StyleOverrideMask.FlexGrow) != 0 && BitConverter.SingleToInt32Bits(left.FlexGrow) != BitConverter.SingleToInt32Bits(right.FlexGrow))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.FlexShrink) != 0 && BitConverter.SingleToInt32Bits(left.FlexShrink) != BitConverter.SingleToInt32Bits(right.FlexShrink))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.FlexBasis) != 0 &&
            (styleMask & StyleOverrideMask.GridSpanAll) == 0 &&
            !left.FlexBasis.Equals(right.FlexBasis))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.GapRow) != 0 && BitConverter.SingleToInt32Bits(left.GapRow) != BitConverter.SingleToInt32Bits(right.GapRow))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.GapColumn) != 0 && BitConverter.SingleToInt32Bits(left.GapColumn) != BitConverter.SingleToInt32Bits(right.GapColumn))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.RadiusAll) != 0)
        {
            if (((styleMask & StyleOverrideMask.RadiusTopLeft) != 0 && BitConverter.SingleToInt32Bits(left.BorderRadius.TopLeft) != BitConverter.SingleToInt32Bits(right.BorderRadius.TopLeft)) ||
                ((styleMask & StyleOverrideMask.RadiusTopRight) != 0 && BitConverter.SingleToInt32Bits(left.BorderRadius.TopRight) != BitConverter.SingleToInt32Bits(right.BorderRadius.TopRight)) ||
                ((styleMask & StyleOverrideMask.RadiusBottomRight) != 0 && BitConverter.SingleToInt32Bits(left.BorderRadius.BottomRight) != BitConverter.SingleToInt32Bits(right.BorderRadius.BottomRight)) ||
                ((styleMask & StyleOverrideMask.RadiusBottomLeft) != 0 && BitConverter.SingleToInt32Bits(left.BorderRadius.BottomLeft) != BitConverter.SingleToInt32Bits(right.BorderRadius.BottomLeft)))
            {
                return false;
            }
        }

        if ((styleMask & StyleOverrideMask.BorderWidth) != 0 && BitConverter.SingleToInt32Bits(left.BorderWidth) != BitConverter.SingleToInt32Bits(right.BorderWidth))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.FontSize) != 0 && BitConverter.SingleToInt32Bits(left.FontSize) != BitConverter.SingleToInt32Bits(right.FontSize))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.LineHeight) != 0 && BitConverter.SingleToInt32Bits(left.LineHeight) != BitConverter.SingleToInt32Bits(right.LineHeight))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.Background) != 0 && !left.Background.Equals(right.Background))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.BorderColor) != 0 && !left.BorderColor.Equals(right.BorderColor))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.TextColor) != 0 && !left.TextColor.Equals(right.TextColor))
        {
            return false;
        }

        if ((styleMask & OuterShadowInlineMask) != 0)
        {
            if (((styleMask & StyleOverrideMask.ShadowOffsetX) != 0 && BitConverter.SingleToInt32Bits(left.ShadowOffsetX) != BitConverter.SingleToInt32Bits(right.ShadowOffsetX)) ||
                ((styleMask & StyleOverrideMask.ShadowOffsetY) != 0 && BitConverter.SingleToInt32Bits(left.ShadowOffsetY) != BitConverter.SingleToInt32Bits(right.ShadowOffsetY)) ||
                ((styleMask & StyleOverrideMask.ShadowBlur) != 0 && BitConverter.SingleToInt32Bits(left.ShadowBlur) != BitConverter.SingleToInt32Bits(right.ShadowBlur)) ||
                ((styleMask & StyleOverrideMask.ShadowSpread) != 0 && BitConverter.SingleToInt32Bits(left.ShadowSpread) != BitConverter.SingleToInt32Bits(right.ShadowSpread)) ||
                ((styleMask & StyleOverrideMask.ShadowColor) != 0 && !left.ShadowColor.Equals(right.ShadowColor)))
            {
                return false;
            }
        }

        if ((styleMask & StyleOverrideMask.ImageFit) != 0 && left.ImageFit != right.ImageFit)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.AspectRatio) != 0 && left.AspectRatio != right.AspectRatio)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.TextNoWrap) != 0 && (left.Flags & StyleFlags.TextNoWrap) != (right.Flags & StyleFlags.TextNoWrap))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.TextEllipsis) != 0 && (left.Flags & StyleFlags.TextEllipsis) != (right.Flags & StyleFlags.TextEllipsis))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.DisplayNone) != 0 && (left.Flags & StyleFlags.DisplayNone) != (right.Flags & StyleFlags.DisplayNone))
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.GridLayout) != 0)
        {
            if (left.IsGrid != right.IsGrid)
            {
                return false;
            }

            if (left.IsGrid)
            {
                if (left.IsGridAutoFit != right.IsGridAutoFit)
                {
                    return false;
                }

                if (left.IsGridAutoFit)
                {
                    if (left.GridAutoFitMinPx != right.GridAutoFitMinPx)
                    {
                        return false;
                    }
                }
                else if (left.GridColumns != right.GridColumns)
                {
                    return false;
                }
            }
        }

        if ((styleMask & StyleOverrideMask.GridColSpan) != 0 && left.GridColSpan != right.GridColSpan)
        {
            return false;
        }

        if ((styleMask & StyleOverrideMask.GridRowSpan) != 0 && left.GridRowSpan != right.GridRowSpan)
        {
            return false;
        }

        return true;
    }

    /// <summary>
    /// Hashes only the <see cref="Style"/> fields flagged by <paramref name="styleMask"/> (including packed
    /// <see cref="Style.Flags"/> bits) with 0 B GC so hash codes stay strictly consistent with <see cref="MaskedValuesEquals"/>.
    /// </summary>
    internal static void AddMaskedValuesHash(ref HashCode hash, in Style values, StyleOverrideMask styleMask)
    {
        if ((styleMask & StyleOverrideMask.Direction) != 0)
        {
            hash.Add(values.Direction);
        }

        if ((styleMask & StyleOverrideMask.JustifyContent) != 0)
        {
            hash.Add(values.JustifyContent);
        }

        if ((styleMask & StyleOverrideMask.AlignItems) != 0)
        {
            hash.Add(values.AlignItems);
        }

        if ((styleMask & StyleOverrideMask.FlexWrap) != 0)
        {
            hash.Add(values.FlexWrap);
        }

        if ((styleMask & StyleOverrideMask.Position) != 0)
        {
            hash.Add(values.Position);
        }

        if ((styleMask & StyleOverrideMask.Overflow) != 0)
        {
            hash.Add(values.Overflow);
        }

        if ((styleMask & StyleOverrideMask.OverflowY) != 0)
        {
            hash.Add(values.OverflowY);
        }

        if ((styleMask & StyleOverrideMask.FontWeight) != 0)
        {
            hash.Add(values.FontWeight);
        }

        if ((styleMask & StyleOverrideMask.Width) != 0)
        {
            hash.Add(values.Width);
        }

        if ((styleMask & StyleOverrideMask.Height) != 0)
        {
            hash.Add(values.Height);
        }

        if ((styleMask & StyleOverrideMask.MinWidth) != 0)
        {
            hash.Add(values.MinWidth);
        }

        if ((styleMask & StyleOverrideMask.MinHeight) != 0)
        {
            hash.Add(values.MinHeight);
        }

        if ((styleMask & StyleOverrideMask.MaxWidth) != 0)
        {
            hash.Add(values.MaxWidth);
        }

        if ((styleMask & StyleOverrideMask.MaxHeight) != 0)
        {
            hash.Add(values.MaxHeight);
        }

        if ((styleMask & StyleOverrideMask.PaddingAll) != 0)
        {
            if ((styleMask & StyleOverrideMask.PaddingTop) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Padding.Top));
            }

            if ((styleMask & StyleOverrideMask.PaddingRight) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Padding.Right));
            }

            if ((styleMask & StyleOverrideMask.PaddingBottom) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Padding.Bottom));
            }

            if ((styleMask & StyleOverrideMask.PaddingLeft) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Padding.Left));
            }
        }

        if ((styleMask & StyleOverrideMask.MarginAll) != 0)
        {
            if ((styleMask & StyleOverrideMask.MarginTop) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Margin.Top));
            }

            if ((styleMask & StyleOverrideMask.MarginRight) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Margin.Right));
            }

            if ((styleMask & StyleOverrideMask.MarginBottom) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Margin.Bottom));
            }

            if ((styleMask & StyleOverrideMask.MarginLeft) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Margin.Left));
            }
        }

        if ((styleMask & StyleOverrideMask.InsetAll) != 0)
        {
            if ((styleMask & StyleOverrideMask.InsetTop) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Inset.Top));
            }

            if ((styleMask & StyleOverrideMask.InsetRight) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Inset.Right));
            }

            if ((styleMask & StyleOverrideMask.InsetBottom) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Inset.Bottom));
            }

            if ((styleMask & StyleOverrideMask.InsetLeft) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.Inset.Left));
            }
        }

        if ((styleMask & StyleOverrideMask.FlexGrow) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(values.FlexGrow));
        }

        if ((styleMask & StyleOverrideMask.FlexShrink) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(values.FlexShrink));
        }

        if ((styleMask & StyleOverrideMask.FlexBasis) != 0 && (styleMask & StyleOverrideMask.GridSpanAll) == 0)
        {
            hash.Add(values.FlexBasis);
        }

        if ((styleMask & StyleOverrideMask.GapRow) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(values.GapRow));
        }

        if ((styleMask & StyleOverrideMask.GapColumn) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(values.GapColumn));
        }

        if ((styleMask & StyleOverrideMask.RadiusAll) != 0)
        {
            if ((styleMask & StyleOverrideMask.RadiusTopLeft) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.BorderRadius.TopLeft));
            }

            if ((styleMask & StyleOverrideMask.RadiusTopRight) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.BorderRadius.TopRight));
            }

            if ((styleMask & StyleOverrideMask.RadiusBottomRight) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.BorderRadius.BottomRight));
            }

            if ((styleMask & StyleOverrideMask.RadiusBottomLeft) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.BorderRadius.BottomLeft));
            }
        }

        if ((styleMask & StyleOverrideMask.BorderWidth) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(values.BorderWidth));
        }

        if ((styleMask & StyleOverrideMask.FontSize) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(values.FontSize));
        }

        if ((styleMask & StyleOverrideMask.LineHeight) != 0)
        {
            hash.Add(BitConverter.SingleToInt32Bits(values.LineHeight));
        }

        if ((styleMask & StyleOverrideMask.Background) != 0)
        {
            hash.Add(values.Background);
        }

        if ((styleMask & StyleOverrideMask.BorderColor) != 0)
        {
            hash.Add(values.BorderColor);
        }

        if ((styleMask & StyleOverrideMask.TextColor) != 0)
        {
            hash.Add(values.TextColor);
        }

        if ((styleMask & OuterShadowInlineMask) != 0)
        {
            if ((styleMask & StyleOverrideMask.ShadowOffsetX) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.ShadowOffsetX));
            }

            if ((styleMask & StyleOverrideMask.ShadowOffsetY) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.ShadowOffsetY));
            }

            if ((styleMask & StyleOverrideMask.ShadowBlur) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.ShadowBlur));
            }

            if ((styleMask & StyleOverrideMask.ShadowSpread) != 0)
            {
                hash.Add(BitConverter.SingleToInt32Bits(values.ShadowSpread));
            }

            if ((styleMask & StyleOverrideMask.ShadowColor) != 0)
            {
                hash.Add(values.ShadowColor);
            }
        }

        if ((styleMask & StyleOverrideMask.ImageFit) != 0)
        {
            hash.Add(values.ImageFit);
        }

        if ((styleMask & StyleOverrideMask.AspectRatio) != 0)
        {
            hash.Add(values.AspectRatio);
        }

        if ((styleMask & StyleOverrideMask.TextNoWrap) != 0)
        {
            hash.Add((values.Flags & StyleFlags.TextNoWrap) != 0);
        }

        if ((styleMask & StyleOverrideMask.TextEllipsis) != 0)
        {
            hash.Add((values.Flags & StyleFlags.TextEllipsis) != 0);
        }

        if ((styleMask & StyleOverrideMask.DisplayNone) != 0)
        {
            hash.Add((values.Flags & StyleFlags.DisplayNone) != 0);
        }

        if ((styleMask & StyleOverrideMask.GridLayout) != 0)
        {
            hash.Add(values.IsGrid);
            if (values.IsGrid)
            {
                hash.Add(values.IsGridAutoFit);
                if (values.IsGridAutoFit)
                {
                    hash.Add(values.GridAutoFitMinPx);
                }
                else
                {
                    hash.Add(values.GridColumns);
                }
            }
        }

        if ((styleMask & StyleOverrideMask.GridColSpan) != 0)
        {
            hash.Add(values.GridColSpan);
        }

        if ((styleMask & StyleOverrideMask.GridRowSpan) != 0)
        {
            hash.Add(values.GridRowSpan);
        }
    }
}
