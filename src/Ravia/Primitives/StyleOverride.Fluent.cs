namespace Ravia;

public readonly partial struct StyleOverride
{
    /// <summary>Returns a copy setting <see cref="Style.Direction"/> (0 B GC).</summary>
    public StyleOverride WithDirection(FlexDirection direction)
    {
        Style v = Values;
        v.Direction = direction;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Direction);
    }

    /// <summary>Returns a copy setting <see cref="Style.JustifyContent"/> (0 B GC).</summary>
    public StyleOverride WithJustifyContent(JustifyContent justifyContent)
    {
        Style v = Values;
        v.JustifyContent = justifyContent;
        return new StyleOverride(in v, Mask | StyleOverrideMask.JustifyContent);
    }

    /// <summary>Returns a copy setting <see cref="Style.AlignItems"/> (0 B GC).</summary>
    public StyleOverride WithAlignItems(AlignItems alignItems)
    {
        Style v = Values;
        v.AlignItems = alignItems;
        return new StyleOverride(in v, Mask | StyleOverrideMask.AlignItems);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexWrap"/> (0 B GC).</summary>
    public StyleOverride WithFlexWrap(FlexWrap flexWrap)
    {
        Style v = Values;
        v.FlexWrap = flexWrap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexWrap);
    }

    /// <summary>Returns a copy setting <see cref="Style.Position"/> (0 B GC).</summary>
    public StyleOverride WithPosition(PositionMode position)
    {
        Style v = Values;
        v.Position = position;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Position);
    }

    /// <summary>Returns a copy setting <see cref="Style.Overflow"/> (0 B GC).</summary>
    public StyleOverride WithOverflow(OverflowMode overflow)
    {
        Style v = Values;
        v.Overflow = overflow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Overflow);
    }

    /// <summary>Returns a copy setting <see cref="Style.OverflowY"/> (0 B GC).</summary>
    public StyleOverride WithOverflowY(OverflowAxis overflowY)
    {
        Style v = Values;
        v.OverflowY = overflowY;
        return new StyleOverride(in v, Mask | StyleOverrideMask.OverflowY);
    }

    /// <summary>Returns a copy setting <see cref="Style.FontWeight"/> (0 B GC).</summary>
    public StyleOverride WithFontWeight(ushort fontWeight)
    {
        Style v = Values;
        v.FontWeight = fontWeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FontWeight);
    }

    /// <summary>Returns a copy setting <see cref="Style.Width"/> (0 B GC).</summary>
    public StyleOverride WithWidth(Dimension width)
    {
        Style v = Values;
        v.Width = width;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Width);
    }

    /// <summary>Returns a copy setting <see cref="Style.Height"/> (0 B GC).</summary>
    public StyleOverride WithHeight(Dimension height)
    {
        Style v = Values;
        v.Height = height;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Height);
    }

    /// <summary>Returns a copy setting <see cref="Style.MinWidth"/> (0 B GC).</summary>
    public StyleOverride WithMinWidth(Dimension minWidth)
    {
        Style v = Values;
        v.MinWidth = minWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MinWidth);
    }

    /// <summary>Returns a copy setting <see cref="Style.MinHeight"/> (0 B GC).</summary>
    public StyleOverride WithMinHeight(Dimension minHeight)
    {
        Style v = Values;
        v.MinHeight = minHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MinHeight);
    }

    /// <summary>Returns a copy setting <see cref="Style.MaxWidth"/> (0 B GC).</summary>
    public StyleOverride WithMaxWidth(Dimension maxWidth)
    {
        Style v = Values;
        v.MaxWidth = maxWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MaxWidth);
    }

    /// <summary>Returns a copy setting <see cref="Style.MaxHeight"/> (0 B GC).</summary>
    public StyleOverride WithMaxHeight(Dimension maxHeight)
    {
        Style v = Values;
        v.MaxHeight = maxHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MaxHeight);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Padding"/> edges (0 B GC).</summary>
    public StyleOverride WithPadding(Edges padding)
    {
        Style v = Values;
        v.Padding = padding;
        return new StyleOverride(in v, Mask | StyleOverrideMask.PaddingAll);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Margin"/> edges (0 B GC).</summary>
    public StyleOverride WithMargin(Edges margin)
    {
        Style v = Values;
        v.Margin = margin;
        return new StyleOverride(in v, Mask | StyleOverrideMask.MarginAll);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.Inset"/> edges (0 B GC).</summary>
    public StyleOverride WithInset(Edges inset)
    {
        Style v = Values;
        v.Inset = inset;
        return new StyleOverride(in v, Mask | StyleOverrideMask.InsetAll);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexGrow"/> (0 B GC).</summary>
    public StyleOverride WithFlexGrow(float flexGrow)
    {
        Style v = Values;
        v.FlexGrow = flexGrow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexGrow);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexShrink"/> (0 B GC).</summary>
    public StyleOverride WithFlexShrink(float flexShrink)
    {
        Style v = Values;
        v.FlexShrink = flexShrink;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexShrink);
    }

    /// <summary>Returns a copy setting <see cref="Style.FlexBasis"/> (0 B GC).</summary>
    public StyleOverride WithFlexBasis(Dimension flexBasis)
    {
        Style v = Values;
        v.FlexBasis = flexBasis;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FlexBasis);
    }

    /// <summary>Returns a copy setting both <see cref="Style.GapRow"/> and <see cref="Style.GapColumn"/> (0 B GC).</summary>
    public StyleOverride WithGap(float gap)
    {
        Style v = Values;
        v.GapRow = gap;
        v.GapColumn = gap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapRow | StyleOverrideMask.GapColumn);
    }

    /// <summary>Returns a copy setting <see cref="Style.GapRow"/> (0 B GC).</summary>
    public StyleOverride WithGapRow(float gapRow)
    {
        Style v = Values;
        v.GapRow = gapRow;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapRow);
    }

    /// <summary>Returns a copy setting <see cref="Style.GapColumn"/> (0 B GC).</summary>
    public StyleOverride WithGapColumn(float gapColumn)
    {
        Style v = Values;
        v.GapColumn = gapColumn;
        return new StyleOverride(in v, Mask | StyleOverrideMask.GapColumn);
    }

    /// <summary>Returns a copy setting all four <see cref="Style.BorderRadius"/> corners (0 B GC).</summary>
    public StyleOverride WithBorderRadius(Corners radius)
    {
        Style v = Values;
        v.BorderRadius = radius;
        return new StyleOverride(in v, Mask | StyleOverrideMask.RadiusAll);
    }

    /// <summary>Returns a copy setting <see cref="Style.BorderWidth"/> (0 B GC).</summary>
    public StyleOverride WithBorderWidth(float borderWidth)
    {
        Style v = Values;
        v.BorderWidth = borderWidth;
        return new StyleOverride(in v, Mask | StyleOverrideMask.BorderWidth);
    }

    /// <summary>Returns a copy setting <see cref="Style.FontSize"/> (0 B GC).</summary>
    public StyleOverride WithFontSize(float fontSize)
    {
        Style v = Values;
        v.FontSize = fontSize;
        return new StyleOverride(in v, Mask | StyleOverrideMask.FontSize);
    }

    /// <summary>Returns a copy setting <see cref="Style.LineHeight"/> (0 B GC).</summary>
    public StyleOverride WithLineHeight(float lineHeight)
    {
        Style v = Values;
        v.LineHeight = lineHeight;
        return new StyleOverride(in v, Mask | StyleOverrideMask.LineHeight);
    }

    /// <summary>Returns a copy setting <see cref="Style.Background"/> (0 B GC).</summary>
    public StyleOverride WithBackground(ColorToken background)
    {
        Style v = Values;
        v.Background = background;
        return new StyleOverride(in v, Mask | StyleOverrideMask.Background);
    }

    /// <summary>Returns a copy setting <see cref="Style.BorderColor"/> (0 B GC).</summary>
    public StyleOverride WithBorderColor(ColorToken borderColor)
    {
        Style v = Values;
        v.BorderColor = borderColor;
        return new StyleOverride(in v, Mask | StyleOverrideMask.BorderColor);
    }

    /// <summary>Returns a copy setting <see cref="Style.TextColor"/> (0 B GC).</summary>
    public StyleOverride WithTextColor(ColorToken textColor)
    {
        Style v = Values;
        v.TextColor = textColor;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextColor);
    }

    /// <summary>Returns a copy setting <see cref="Style.ImageFit"/> (0 B GC).</summary>
    public StyleOverride WithImageFit(ImageFit imageFit)
    {
        Style v = Values;
        v.ImageFit = imageFit;
        return new StyleOverride(in v, Mask | StyleOverrideMask.ImageFit);
    }

    /// <summary>Returns a copy setting <see cref="Style.AspectRatio"/> (0 B GC).</summary>
    public StyleOverride WithAspectRatio(AspectRatioPreset aspectRatio)
    {
        Style v = Values;
        v.AspectRatio = aspectRatio;
        return new StyleOverride(in v, Mask | StyleOverrideMask.AspectRatio);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.TextNoWrap"/> (0 B GC).</summary>
    public StyleOverride WithTextNoWrap(bool noWrap)
    {
        Style v = Values;
        v.Flags = noWrap ? v.Flags | StyleFlags.TextNoWrap : v.Flags & ~StyleFlags.TextNoWrap;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextNoWrap);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.TextEllipsis"/> (0 B GC).</summary>
    public StyleOverride WithTextEllipsis(bool ellipsis)
    {
        Style v = Values;
        v.Flags = ellipsis ? v.Flags | StyleFlags.TextEllipsis : v.Flags & ~StyleFlags.TextEllipsis;
        return new StyleOverride(in v, Mask | StyleOverrideMask.TextEllipsis);
    }

    /// <summary>Returns a copy setting <see cref="StyleFlags.DisplayNone"/> (0 B GC).</summary>
    public StyleOverride WithDisplayNone(bool displayNone)
    {
        Style v = Values;
        v.IsDisplayNone = displayNone;
        return new StyleOverride(in v, Mask | StyleOverrideMask.DisplayNone);
    }
}
