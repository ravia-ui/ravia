namespace Ravia;

public readonly partial struct StyleOverride
{
    /// <summary>Returns a copy setting <see cref="Style.Direction"/> (0 B GC).</summary>
    public StyleOverride WithDirection(FlexDirection direction)
    {
        Style v = Values;
        v.Direction = direction;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Direction, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.JustifyContent"/> (0 B GC).</summary>
    public StyleOverride WithJustifyContent(JustifyContent justifyContent)
    {
        Style v = Values;
        v.JustifyContent = justifyContent;
        return new StyleOverride(in v, Mask | StyleOverrideMask.JustifyContent, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.AlignItems"/> (0 B GC).</summary>
    public StyleOverride WithAlignItems(AlignItems alignItems)
    {
        Style v = Values;
        v.AlignItems = alignItems;
        return new StyleOverride(in v, Mask | StyleOverrideMask.AlignItems, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexWrap"/> (0 B GC).</summary>
    public StyleOverride WithFlexWrap(FlexWrap flexWrap)
    {
        Style v = Values;
        v.FlexWrap = flexWrap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexWrap, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.Position"/> (0 B GC).</summary>
    public StyleOverride WithPosition(PositionMode position)
    {
        Style v = Values;
        v.Position = position;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Position, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.Overflow"/> (0 B GC).</summary>
    public StyleOverride WithOverflow(OverflowMode overflow)
    {
        Style v = Values;
        v.Overflow = overflow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Overflow, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.OverflowY"/> (0 B GC).</summary>
    public StyleOverride WithOverflowY(OverflowAxis overflowY)
    {
        Style v = Values;
        v.OverflowY = overflowY;
        return new StyleOverride(in v, Mask | StyleOverrideMask.OverflowY, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.FontWeight"/> (0 B GC).</summary>
    public StyleOverride WithFontWeight(ushort fontWeight)
    {
        Style v = Values;
        v.FontWeight = fontWeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FontWeight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.Width"/> (0 B GC).</summary>
    public StyleOverride WithWidth(Dimension width)
    {
        Style v = Values;
        v.Width = width;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Width, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.Height"/> (0 B GC).</summary>
    public StyleOverride WithHeight(Dimension height)
    {
        Style v = Values;
        v.Height = height;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Height, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.MinWidth"/> (0 B GC).</summary>
    public StyleOverride WithMinWidth(Dimension minWidth)
    {
        Style v = Values;
        v.MinWidth = minWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MinWidth, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.MinHeight"/> (0 B GC).</summary>
    public StyleOverride WithMinHeight(Dimension minHeight)
    {
        Style v = Values;
        v.MinHeight = minHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MinHeight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.MaxWidth"/> (0 B GC).</summary>
    public StyleOverride WithMaxWidth(Dimension maxWidth)
    {
        Style v = Values;
        v.MaxWidth = maxWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MaxWidth, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.MaxHeight"/> (0 B GC).</summary>
    public StyleOverride WithMaxHeight(Dimension maxHeight)
    {
        Style v = Values;
        v.MaxHeight = maxHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MaxHeight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Padding"/> edges (0 B GC).</summary>
    public StyleOverride WithPadding(Edges padding)
    {
        Style v = Values;
        v.Padding = padding;
        return new StyleOverride(in v, Mask | StyleOverrideMask.PaddingAll, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Margin"/> edges (0 B GC).</summary>
    public StyleOverride WithMargin(Edges margin)
    {
        Style v = Values;
        v.Margin = margin;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MarginAll, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Inset"/> edges (0 B GC).</summary>
    public StyleOverride WithInset(Edges inset)
    {
        Style v = Values;
        v.Inset = inset;
        return new StyleOverride(in v, Mask | StyleOverrideMask.InsetAll, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexGrow"/> (0 B GC).</summary>
    public StyleOverride WithFlexGrow(float flexGrow)
    {
        Style v = Values;
        v.FlexGrow = flexGrow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexGrow, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexShrink"/> (0 B GC).</summary>
    public StyleOverride WithFlexShrink(float flexShrink)
    {
        Style v = Values;
        v.FlexShrink = flexShrink;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexShrink, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexBasis"/> (0 B GC).</summary>
    public StyleOverride WithFlexBasis(Dimension flexBasis)
    {
        Style v = Values;
        v.FlexBasis = flexBasis;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexBasis, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting both <see cref="Style.GapRow"/> and <see cref="Style.GapColumn"/> (0 B GC).</summary>
    public StyleOverride WithGap(float gap)
    {
        Style v = Values;
        v.GapRow = gap;
        v.GapColumn = gap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapRow | StyleOverrideMask.GapColumn, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.GapRow"/> (0 B GC).</summary>
    public StyleOverride WithGapRow(float gapRow)
    {
        Style v = Values;
        v.GapRow = gapRow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapRow, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.GapColumn"/> (0 B GC).</summary>
    public StyleOverride WithGapColumn(float gapColumn)
    {
        Style v = Values;
        v.GapColumn = gapColumn;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapColumn, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.BorderRadius"/> corners (0 B GC).</summary>
    public StyleOverride WithBorderRadius(Corners radius)
    {
        Style v = Values;
        v.BorderRadius = radius;
        return new StyleOverride(in v, Mask | StyleOverrideMask.RadiusAll, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting uniform <see cref="Style.BorderWidth"/> and clearing per-side border overrides (0 B GC).</summary>
    public StyleOverride WithBorderWidth(float borderWidth)
    {
        Style v = Values;
        v.BorderWidth = borderWidth;
        NodeLayoutPatch clearBorders = NodeLayoutPatch.ForClearPerSideBorders();
        NodeLayoutPatch mergedLayout = NodeLayoutPatch.Merge(in LayoutPatch, in clearBorders);
        return new StyleOverride(in v, Mask | StyleOverrideMask.BorderWidth, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in mergedLayout, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.FontSize"/> (0 B GC).</summary>
    public StyleOverride WithFontSize(float fontSize)
    {
        Style v = Values;
        v.FontSize = fontSize;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FontSize, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.LineHeight"/> (0 B GC).</summary>
    public StyleOverride WithLineHeight(float lineHeight)
    {
        Style v = Values;
        v.LineHeight = lineHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.LineHeight, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.Background"/> (0 B GC).</summary>
    public StyleOverride WithBackground(ColorToken background)
    {
        Style v = Values;
        v.Background = background;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Background, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.BorderColor"/> (0 B GC).</summary>
    public StyleOverride WithBorderColor(ColorToken borderColor)
    {
        Style v = Values;
        v.BorderColor = borderColor;
        return new StyleOverride(in v, Mask | StyleOverrideMask.BorderColor, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.TextColor"/> (0 B GC).</summary>
    public StyleOverride WithTextColor(ColorToken textColor)
    {
        Style v = Values;
        v.TextColor = textColor;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextColor, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.ImageFit"/> (0 B GC).</summary>
    public StyleOverride WithImageFit(ImageFit imageFit)
    {
        Style v = Values;
        v.ImageFit = imageFit;
        return new StyleOverride(in v, Mask | StyleOverrideMask.ImageFit, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.AspectRatio"/> and clearing any custom float aspect ratio (0 B GC).</summary>
    public StyleOverride WithAspectRatio(AspectRatioPreset aspectRatio)
    {
        Style v = Values;
        v.AspectRatio = aspectRatio;
        NodeExtPatch clearCustom = NodeExtPatch.ForCustomAspectRatio(null);
        NodeExtPatch mergedExt = NodeExtPatch.Merge(in NodeExt, in clearCustom);
        return new StyleOverride(in v, Mask | StyleOverrideMask.AspectRatio, in VisualEffect, in mergedExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>
    /// Returns a copy setting an arbitrary positive float aspect ratio (<c>width / height</c>) inside
    /// <see cref="NodeExt"/>, or clearing it when <paramref name="aspectRatio"/> is non-positive/non-finite (0 B GC).
    /// </summary>
    public StyleOverride WithAspectRatio(float aspectRatio)
    {
        float? valid = float.IsFinite(aspectRatio) && aspectRatio > 0f ? aspectRatio : null;
        NodeExtPatch patch = NodeExtPatch.ForCustomAspectRatio(valid);
        NodeExtPatch mergedExt = NodeExtPatch.Merge(in NodeExt, in patch);
        return new StyleOverride(in Values, Mask, in VisualEffect, in mergedExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.TextNoWrap"/> (0 B GC).</summary>
    public StyleOverride WithTextNoWrap(bool noWrap)
    {
        Style v = Values;
        v.Flags = noWrap ? v.Flags | StyleFlags.TextNoWrap : v.Flags & ~StyleFlags.TextNoWrap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextNoWrap, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.TextEllipsis"/> (0 B GC).</summary>
    public StyleOverride WithTextEllipsis(bool ellipsis)
    {
        Style v = Values;
        v.Flags = ellipsis ? v.Flags | StyleFlags.TextEllipsis : v.Flags & ~StyleFlags.TextEllipsis;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextEllipsis, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.DisplayNone"/> (0 B GC).</summary>
    public StyleOverride WithDisplayNone(bool displayNone)
    {
        Style v = Values;
        v.IsDisplayNone = displayNone;
        return new StyleOverride(in v, Mask | StyleOverrideMask.DisplayNone, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting post-layout GPU <see cref="VisualEffect.Opacity"/> clamped to <c>[0, 1]</c> (0 B GC).</summary>
    public StyleOverride WithOpacity(float opacity)
    {
        VisualEffect fx = VisualEffect;
        fx.Opacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.Opacity, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting post-layout GPU horizontal and vertical translation in logical points (0 B GC).</summary>
    public StyleOverride WithTranslate(float x, float y)
    {
        VisualEffect fx = VisualEffect;
        fx.TranslateX = float.IsFinite(x) ? x : 0f;
        fx.TranslateY = float.IsFinite(y) ? y : 0f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TranslateAll, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting post-layout GPU horizontal translation in logical points (0 B GC).</summary>
    public StyleOverride WithTranslateX(float x)
    {
        VisualEffect fx = VisualEffect;
        fx.TranslateX = float.IsFinite(x) ? x : 0f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TranslateX, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting post-layout GPU vertical translation in logical points (0 B GC).</summary>
    public StyleOverride WithTranslateY(float y)
    {
        VisualEffect fx = VisualEffect;
        fx.TranslateY = float.IsFinite(y) ? y : 0f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TranslateY, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting uniform post-layout GPU scale (supports negative values for reflection flips, 0 B GC).</summary>
    public StyleOverride WithScale(float scale) => WithScale(scale, scale);

    /// <summary>Returns a copy setting post-layout GPU horizontal and vertical scale (supports negative values for reflection flips, 0 B GC).</summary>
    public StyleOverride WithScale(float scaleX, float scaleY)
    {
        VisualEffect fx = VisualEffect;
        fx.ScaleX = float.IsFinite(scaleX) ? scaleX : 1f;
        fx.ScaleY = float.IsFinite(scaleY) ? scaleY : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.ScaleAll, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting post-layout GPU horizontal scale (supports negative values for horizontal flips, 0 B GC).</summary>
    public StyleOverride WithScaleX(float scaleX)
    {
        VisualEffect fx = VisualEffect;
        fx.ScaleX = float.IsFinite(scaleX) ? scaleX : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.ScaleX, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting post-layout GPU vertical scale (supports negative values for vertical flips, 0 B GC).</summary>
    public StyleOverride WithScaleY(float scaleY)
    {
        VisualEffect fx = VisualEffect;
        fx.ScaleY = float.IsFinite(scaleY) ? scaleY : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.ScaleY, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting clockwise post-layout GPU rotation in radians (0 B GC).</summary>
    public StyleOverride WithRotationRadians(float radians)
    {
        VisualEffect fx = VisualEffect;
        fx.RotationRadians = float.IsFinite(radians) ? radians : 0f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.Rotation, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting clockwise post-layout GPU rotation in degrees (0 B GC).</summary>
    public StyleOverride WithRotationDegrees(float degrees) =>
        WithRotationRadians(degrees * (MathF.PI / 180f));

    /// <summary>Returns a copy setting normalized transform pivot (<see cref="VisualEffect.OriginX"/>, <see cref="VisualEffect.OriginY"/>) (0 B GC).</summary>
    public StyleOverride WithTransformOrigin(float originX, float originY)
    {
        VisualEffect fx = VisualEffect;
        fx.OriginX = float.IsFinite(originX) ? originX : 0.5f;
        fx.OriginY = float.IsFinite(originY) ? originY : 0.5f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TransformOrigin, in fx, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting an analytical GPU linear or radial gradient (0 B GC).</summary>
    public StyleOverride WithGradient(in GradientSpec gradient) =>
        gradient.IsActive
            ? new StyleOverride(in Values, Mask | StyleOverrideMask.Gradient, in VisualEffect, in NodeExt, in gradient, gradientCleared: false, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback)
            : WithoutGradient();

    /// <summary>Returns a copy explicitly clearing any base analytical GPU gradient (<c>bg-none</c>, 0 B GC).</summary>
    public StyleOverride WithoutGradient()
    {
        GradientSpec none = GradientSpec.None;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.Gradient, in VisualEffect, in NodeExt, in none, gradientCleared: true, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy enabling CSS Grid with <paramref name="columns"/> equal-width (<c>1fr</c>) columns (0 B GC).</summary>
    public StyleOverride WithGridColumns(byte columns)
    {
        Style v = Values;
        v.GridColumns = columns;
        return new StyleOverride(in v, (Mask & ~(StyleOverrideMask.Direction | StyleOverrideMask.FlexWrap)) | StyleOverrideMask.GridLayout, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy enabling CSS Grid <c>repeat(auto-fit, minmax(minWidthPx, 1fr))</c> columns (0 B GC).</summary>
    public StyleOverride WithGridAutoFit(ushort minWidthPx)
    {
        Style v = Values;
        v.GridAutoFitMinPx = minWidthPx;
        return new StyleOverride(in v, (Mask & ~(StyleOverrideMask.Direction | StyleOverrideMask.FlexWrap)) | StyleOverrideMask.GridLayout, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.GridColSpan"/> (<see cref="Style.GridColSpanFull"/> for full row) (0 B GC).</summary>
    public StyleOverride WithGridColSpan(byte colSpan)
    {
        Style v = Values;
        v.GridColSpan = colSpan;
        return new StyleOverride(in v, (Mask & ~StyleOverrideMask.FlexBasis) | StyleOverrideMask.GridColSpan, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="Style.GridRowSpan"/> (0 B GC).</summary>
    public StyleOverride WithGridRowSpan(byte rowSpan)
    {
        Style v = Values;
        v.GridRowSpan = rowSpan;
        return new StyleOverride(in v, (Mask & ~StyleOverrideMask.FlexBasis) | StyleOverrideMask.GridRowSpan, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy merging <paramref name="patch"/> onto <see cref="NodeExt"/> (0 B GC).</summary>
    public StyleOverride WithNodeExt(in NodeExtPatch patch)
    {
        NodeExtPatch merged = NodeExtPatch.Merge(in NodeExt, in patch);
        return new StyleOverride(in Values, Mask, in VisualEffect, in merged, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting custom registered <see cref="NodeExt.FontFamilyId"/> (0 B GC).</summary>
    public StyleOverride WithFontFamilyId(ushort fontFamilyId)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.FontFamilyId;
        ext.FontFamilyId = fontFamilyId;
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="NodeExt.IsItalic"/> (0 B GC).</summary>
    public StyleOverride WithItalic(bool italic = true)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.Italic;
        ext.Flags = italic ? (ext.Flags | NodeExtFlags.Italic) : (ext.Flags & ~NodeExtFlags.Italic);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="NodeExt.IsTabularNums"/> (0 B GC).</summary>
    public StyleOverride WithTabularNums(bool tabularNums = true)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.TabularNums;
        ext.Flags = tabularNums ? (ext.Flags | NodeExtFlags.TabularNums) : (ext.Flags & ~NodeExtFlags.TabularNums);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="NodeExt.IgnoreTextScale"/> (0 B GC).</summary>
    public StyleOverride WithIgnoreTextScale(bool ignoreTextScale = true)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.IgnoreTextScale;
        ext.Flags = ignoreTextScale ? (ext.Flags | NodeExtFlags.IgnoreTextScale) : (ext.Flags & ~NodeExtFlags.IgnoreTextScale);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting logical horizontal <see cref="NodeExt.TextAlign"/> (clearing physical Left/Right lock, 0 B GC).</summary>
    public StyleOverride WithTextAlign(TextAlign align) => WithTextAlign(align, physical: false);

    /// <summary>Returns a copy setting <see cref="NodeExt.TextOverflow"/> (0 B GC).</summary>
    public StyleOverride WithTextOverflow(TextOverflow overflow)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.TextOverflow;
        ext.Flags = (ext.Flags & ~NodeExtFlags.TextOverflowMask) | (NodeExtFlags)(((ushort)overflow & 0b11) << 5);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="NodeExt.IsUnderline"/> (0 B GC).</summary>
    public StyleOverride WithUnderline(bool underline = true)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.Underline;
        ext.Flags = underline ? (ext.Flags | NodeExtFlags.Underline) : (ext.Flags & ~NodeExtFlags.Underline);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="NodeExt.IsStrikethrough"/> (0 B GC).</summary>
    public StyleOverride WithStrikethrough(bool strikethrough = true)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.Strikethrough;
        ext.Flags = strikethrough ? (ext.Flags | NodeExtFlags.Strikethrough) : (ext.Flags & ~NodeExtFlags.Strikethrough);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="NodeExt.LetterSpacingPx"/> (0 B GC).</summary>
    public StyleOverride WithLetterSpacing(float letterSpacingPx)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.LetterSpacingPx;
        ext.LetterSpacingPx = float.IsFinite(letterSpacingPx) ? Math.Clamp(letterSpacingPx, -64f, 256f) : 0f;
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting explicit desktop <see cref="NodeExt.CursorStyle"/> (0 B GC).</summary>
    public StyleOverride WithCursor(CursorStyle cursor)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.CursorStyle;
        ext.Flags = (ext.Flags & ~NodeExtFlags.CursorStyleMask) | (NodeExtFlags)(((ushort)cursor & 0b1111) << 12);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy clearing explicit desktop cursor back to <see cref="CursorStyle.Auto"/> (0 B GC).</summary>
    public StyleOverride WithoutCursor() => WithCursor(CursorStyle.Auto);
}
