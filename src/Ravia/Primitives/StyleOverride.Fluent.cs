namespace Ravia;

public readonly partial struct StyleOverride
{
    /// <summary>Returns a copy setting <see cref="Style.Direction"/> (0 B GC).</summary>
    public StyleOverride WithDirection(FlexDirection direction)
    {
        Style v = Values;
        v.Direction = direction;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Direction, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.JustifyContent"/> (0 B GC).</summary>
    public StyleOverride WithJustifyContent(JustifyContent justifyContent)
    {
        Style v = Values;
        v.JustifyContent = justifyContent;
        return new StyleOverride(in v, Mask | StyleOverrideMask.JustifyContent, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.AlignItems"/> (0 B GC).</summary>
    public StyleOverride WithAlignItems(AlignItems alignItems)
    {
        Style v = Values;
        v.AlignItems = alignItems;
        return new StyleOverride(in v, Mask | StyleOverrideMask.AlignItems, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexWrap"/> (0 B GC).</summary>
    public StyleOverride WithFlexWrap(FlexWrap flexWrap)
    {
        Style v = Values;
        v.FlexWrap = flexWrap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexWrap, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.Position"/> (0 B GC).</summary>
    public StyleOverride WithPosition(PositionMode position)
    {
        Style v = Values;
        v.Position = position;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Position, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.Overflow"/> (0 B GC).</summary>
    public StyleOverride WithOverflow(OverflowMode overflow)
    {
        Style v = Values;
        v.Overflow = overflow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Overflow, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.OverflowY"/> (0 B GC).</summary>
    public StyleOverride WithOverflowY(OverflowAxis overflowY)
    {
        Style v = Values;
        v.OverflowY = overflowY;
        return new StyleOverride(in v, Mask | StyleOverrideMask.OverflowY, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.FontWeight"/> (0 B GC).</summary>
    public StyleOverride WithFontWeight(ushort fontWeight)
    {
        Style v = Values;
        v.FontWeight = fontWeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FontWeight, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.Width"/> (0 B GC).</summary>
    public StyleOverride WithWidth(Dimension width)
    {
        Style v = Values;
        v.Width = width;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Width, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.Height"/> (0 B GC).</summary>
    public StyleOverride WithHeight(Dimension height)
    {
        Style v = Values;
        v.Height = height;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Height, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.MinWidth"/> (0 B GC).</summary>
    public StyleOverride WithMinWidth(Dimension minWidth)
    {
        Style v = Values;
        v.MinWidth = minWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MinWidth, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.MinHeight"/> (0 B GC).</summary>
    public StyleOverride WithMinHeight(Dimension minHeight)
    {
        Style v = Values;
        v.MinHeight = minHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MinHeight, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.MaxWidth"/> (0 B GC).</summary>
    public StyleOverride WithMaxWidth(Dimension maxWidth)
    {
        Style v = Values;
        v.MaxWidth = maxWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MaxWidth, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.MaxHeight"/> (0 B GC).</summary>
    public StyleOverride WithMaxHeight(Dimension maxHeight)
    {
        Style v = Values;
        v.MaxHeight = maxHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MaxHeight, in VisualEffect);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Padding"/> edges (0 B GC).</summary>
    public StyleOverride WithPadding(Edges padding)
    {
        Style v = Values;
        v.Padding = padding;
        return new StyleOverride(in v, Mask | StyleOverrideMask.PaddingAll, in VisualEffect);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Margin"/> edges (0 B GC).</summary>
    public StyleOverride WithMargin(Edges margin)
    {
        Style v = Values;
        v.Margin = margin;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MarginAll, in VisualEffect);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Inset"/> edges (0 B GC).</summary>
    public StyleOverride WithInset(Edges inset)
    {
        Style v = Values;
        v.Inset = inset;
        return new StyleOverride(in v, Mask | StyleOverrideMask.InsetAll, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexGrow"/> (0 B GC).</summary>
    public StyleOverride WithFlexGrow(float flexGrow)
    {
        Style v = Values;
        v.FlexGrow = flexGrow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexGrow, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexShrink"/> (0 B GC).</summary>
    public StyleOverride WithFlexShrink(float flexShrink)
    {
        Style v = Values;
        v.FlexShrink = flexShrink;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexShrink, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexBasis"/> (0 B GC).</summary>
    public StyleOverride WithFlexBasis(Dimension flexBasis)
    {
        Style v = Values;
        v.FlexBasis = flexBasis;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexBasis, in VisualEffect);
    }

    /// <summary>Returns a copy setting both <see cref="Style.GapRow"/> and <see cref="Style.GapColumn"/> (0 B GC).</summary>
    public StyleOverride WithGap(float gap)
    {
        Style v = Values;
        v.GapRow = gap;
        v.GapColumn = gap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapRow | StyleOverrideMask.GapColumn, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.GapRow"/> (0 B GC).</summary>
    public StyleOverride WithGapRow(float gapRow)
    {
        Style v = Values;
        v.GapRow = gapRow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapRow, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.GapColumn"/> (0 B GC).</summary>
    public StyleOverride WithGapColumn(float gapColumn)
    {
        Style v = Values;
        v.GapColumn = gapColumn;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapColumn, in VisualEffect);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.BorderRadius"/> corners (0 B GC).</summary>
    public StyleOverride WithBorderRadius(Corners radius)
    {
        Style v = Values;
        v.BorderRadius = radius;
        return new StyleOverride(in v, Mask | StyleOverrideMask.RadiusAll, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.BorderWidth"/> (0 B GC).</summary>
    public StyleOverride WithBorderWidth(float borderWidth)
    {
        Style v = Values;
        v.BorderWidth = borderWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.BorderWidth, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.FontSize"/> (0 B GC).</summary>
    public StyleOverride WithFontSize(float fontSize)
    {
        Style v = Values;
        v.FontSize = fontSize;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FontSize, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.LineHeight"/> (0 B GC).</summary>
    public StyleOverride WithLineHeight(float lineHeight)
    {
        Style v = Values;
        v.LineHeight = lineHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.LineHeight, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.Background"/> (0 B GC).</summary>
    public StyleOverride WithBackground(ColorToken background)
    {
        Style v = Values;
        v.Background = background;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Background, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.BorderColor"/> (0 B GC).</summary>
    public StyleOverride WithBorderColor(ColorToken borderColor)
    {
        Style v = Values;
        v.BorderColor = borderColor;
        return new StyleOverride(in v, Mask | StyleOverrideMask.BorderColor, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.TextColor"/> (0 B GC).</summary>
    public StyleOverride WithTextColor(ColorToken textColor)
    {
        Style v = Values;
        v.TextColor = textColor;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextColor, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.ImageFit"/> (0 B GC).</summary>
    public StyleOverride WithImageFit(ImageFit imageFit)
    {
        Style v = Values;
        v.ImageFit = imageFit;
        return new StyleOverride(in v, Mask | StyleOverrideMask.ImageFit, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.AspectRatio"/> (0 B GC).</summary>
    public StyleOverride WithAspectRatio(AspectRatioPreset aspectRatio)
    {
        Style v = Values;
        v.AspectRatio = aspectRatio;
        return new StyleOverride(in v, Mask | StyleOverrideMask.AspectRatio, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.TextNoWrap"/> (0 B GC).</summary>
    public StyleOverride WithTextNoWrap(bool noWrap)
    {
        Style v = Values;
        v.Flags = noWrap ? v.Flags | StyleFlags.TextNoWrap : v.Flags & ~StyleFlags.TextNoWrap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextNoWrap, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.TextEllipsis"/> (0 B GC).</summary>
    public StyleOverride WithTextEllipsis(bool ellipsis)
    {
        Style v = Values;
        v.Flags = ellipsis ? v.Flags | StyleFlags.TextEllipsis : v.Flags & ~StyleFlags.TextEllipsis;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextEllipsis, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.DisplayNone"/> (0 B GC).</summary>
    public StyleOverride WithDisplayNone(bool displayNone)
    {
        Style v = Values;
        v.IsDisplayNone = displayNone;
        return new StyleOverride(in v, Mask | StyleOverrideMask.DisplayNone, in VisualEffect);
    }

    /// <summary>Returns a copy setting post-layout GPU <see cref="VisualEffect.Opacity"/> clamped to <c>[0, 1]</c> (0 B GC).</summary>
    public StyleOverride WithOpacity(float opacity)
    {
        VisualEffect fx = VisualEffect;
        fx.Opacity = float.IsFinite(opacity) ? Math.Clamp(opacity, 0f, 1f) : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.Opacity, in fx);
    }

    /// <summary>Returns a copy setting post-layout GPU horizontal and vertical translation in logical points (0 B GC).</summary>
    public StyleOverride WithTranslate(float x, float y)
    {
        VisualEffect fx = VisualEffect;
        fx.TranslateX = float.IsFinite(x) ? x : 0f;
        fx.TranslateY = float.IsFinite(y) ? y : 0f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TranslateAll, in fx);
    }

    /// <summary>Returns a copy setting post-layout GPU horizontal translation in logical points (0 B GC).</summary>
    public StyleOverride WithTranslateX(float x)
    {
        VisualEffect fx = VisualEffect;
        fx.TranslateX = float.IsFinite(x) ? x : 0f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TranslateX, in fx);
    }

    /// <summary>Returns a copy setting post-layout GPU vertical translation in logical points (0 B GC).</summary>
    public StyleOverride WithTranslateY(float y)
    {
        VisualEffect fx = VisualEffect;
        fx.TranslateY = float.IsFinite(y) ? y : 0f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TranslateY, in fx);
    }

    /// <summary>Returns a copy setting uniform post-layout GPU scale (0 B GC).</summary>
    public StyleOverride WithScale(float scale) => WithScale(scale, scale);

    /// <summary>Returns a copy setting post-layout GPU horizontal and vertical scale (0 B GC).</summary>
    public StyleOverride WithScale(float scaleX, float scaleY)
    {
        VisualEffect fx = VisualEffect;
        fx.ScaleX = float.IsFinite(scaleX) ? MathF.Max(0f, scaleX) : 1f;
        fx.ScaleY = float.IsFinite(scaleY) ? MathF.Max(0f, scaleY) : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.ScaleAll, in fx);
    }

    /// <summary>Returns a copy setting post-layout GPU horizontal scale (0 B GC).</summary>
    public StyleOverride WithScaleX(float scaleX)
    {
        VisualEffect fx = VisualEffect;
        fx.ScaleX = float.IsFinite(scaleX) ? MathF.Max(0f, scaleX) : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.ScaleX, in fx);
    }

    /// <summary>Returns a copy setting post-layout GPU vertical scale (0 B GC).</summary>
    public StyleOverride WithScaleY(float scaleY)
    {
        VisualEffect fx = VisualEffect;
        fx.ScaleY = float.IsFinite(scaleY) ? MathF.Max(0f, scaleY) : 1f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.ScaleY, in fx);
    }

    /// <summary>Returns a copy setting normalized transform pivot (<see cref="VisualEffect.OriginX"/>, <see cref="VisualEffect.OriginY"/>) (0 B GC).</summary>
    public StyleOverride WithTransformOrigin(float originX, float originY)
    {
        VisualEffect fx = VisualEffect;
        fx.OriginX = float.IsFinite(originX) ? originX : 0.5f;
        fx.OriginY = float.IsFinite(originY) ? originY : 0.5f;
        return new StyleOverride(in Values, Mask | StyleOverrideMask.TransformOrigin, in fx);
    }

    /// <summary>Returns a copy enabling CSS Grid with <paramref name="columns"/> equal-width (<c>1fr</c>) columns (0 B GC).</summary>
    public StyleOverride WithGridColumns(byte columns)
    {
        Style v = Values;
        v.GridColumns = columns;
        return new StyleOverride(in v, (Mask & ~(StyleOverrideMask.Direction | StyleOverrideMask.FlexWrap)) | StyleOverrideMask.GridLayout, in VisualEffect);
    }

    /// <summary>Returns a copy enabling CSS Grid <c>repeat(auto-fit, minmax(minWidthPx, 1fr))</c> columns (0 B GC).</summary>
    public StyleOverride WithGridAutoFit(ushort minWidthPx)
    {
        Style v = Values;
        v.GridAutoFitMinPx = minWidthPx;
        return new StyleOverride(in v, (Mask & ~(StyleOverrideMask.Direction | StyleOverrideMask.FlexWrap)) | StyleOverrideMask.GridLayout, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.GridColSpan"/> (<see cref="Style.GridColSpanFull"/> for full row) (0 B GC).</summary>
    public StyleOverride WithGridColSpan(byte colSpan)
    {
        Style v = Values;
        v.GridColSpan = colSpan;
        return new StyleOverride(in v, (Mask & ~StyleOverrideMask.FlexBasis) | StyleOverrideMask.GridColSpan, in VisualEffect);
    }

    /// <summary>Returns a copy setting <see cref="Style.GridRowSpan"/> (0 B GC).</summary>
    public StyleOverride WithGridRowSpan(byte rowSpan)
    {
        Style v = Values;
        v.GridRowSpan = rowSpan;
        return new StyleOverride(in v, (Mask & ~StyleOverrideMask.FlexBasis) | StyleOverrideMask.GridRowSpan, in VisualEffect);
    }
}
