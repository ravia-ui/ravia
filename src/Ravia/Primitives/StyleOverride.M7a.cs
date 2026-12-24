namespace Ravia;

public readonly partial struct StyleOverride
{
    /// <summary>True when this override specifies any <see cref="NodeLayoutPatch"/> channel.</summary>
    public bool HasLayoutPatch => LayoutPatch.HasAny;

    /// <summary>Returns a copy setting explicit <see cref="TextDirection"/> (0 B GC).</summary>
    public StyleOverride WithTextDirection(TextDirection direction)
    {
        NodeLayoutPatch delta = NodeLayoutPatch.ForDirection(direction);
        return WithLayoutPatch(in delta);
    }

    /// <summary>
    /// Returns a copy setting horizontal <see cref="TextAlign"/> and whether <see cref="TextAlign.Start"/> /
    /// <see cref="TextAlign.End"/> are physical Left / Right (<paramref name="physical"/> = <c>true</c>) or
    /// logical (<paramref name="physical"/> = <c>false</c>) (0 B GC).
    /// </summary>
    public StyleOverride WithTextAlign(TextAlign align, bool physical)
    {
        NodeExtPatch ext = NodeExt;
        ext.Mask |= NodeExtPatchMask.TextAlign;
        ext.Flags = (ext.Flags & ~NodeExtFlags.TextAlignMask) | (NodeExtFlags)(((ushort)align & 0b11) << 3);
        NodeLayoutPatch delta = NodeLayoutPatch.ForTextAlignPhysical(physical);
        NodeLayoutPatch mergedLayout = NodeLayoutPatch.Merge(in LayoutPatch, in delta);
        return new StyleOverride(in Values, Mask, in VisualEffect, in ext, in Gradient, GradientCleared, in Effects, in mergedLayout, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting <see cref="NodeLayoutExt.IsTextAlignPhysical"/> independently (0 B GC).</summary>
    public StyleOverride WithTextAlignPhysical(bool physical)
    {
        NodeLayoutPatch delta = NodeLayoutPatch.ForTextAlignPhysical(physical);
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting all four per-side border widths in logical pixels (0 B GC).</summary>
    public StyleOverride WithBorderSides(float top, float right, float bottom, float left)
    {
        NodeLayoutPatch delta = NodeLayoutPatch.ForBorderSides(top, right, bottom, left);
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting only the top border width in logical pixels (0 B GC).</summary>
    public StyleOverride WithBorderTop(float topPx)
    {
        var delta = new NodeLayoutPatch
        {
            Mask = NodeLayoutPatchMask.BorderTop,
            BorderTopPx16 = NodeLayoutExt.EncodePx16(topPx),
        };
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting only the right border width in logical pixels (0 B GC).</summary>
    public StyleOverride WithBorderRight(float rightPx)
    {
        var delta = new NodeLayoutPatch
        {
            Mask = NodeLayoutPatchMask.BorderRight,
            BorderRightPx16 = NodeLayoutExt.EncodePx16(rightPx),
        };
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting only the bottom border width in logical pixels (0 B GC).</summary>
    public StyleOverride WithBorderBottom(float bottomPx)
    {
        var delta = new NodeLayoutPatch
        {
            Mask = NodeLayoutPatchMask.BorderBottom,
            BorderBottomPx16 = NodeLayoutExt.EncodePx16(bottomPx),
        };
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting only the left border width in logical pixels (0 B GC).</summary>
    public StyleOverride WithBorderLeft(float leftPx)
    {
        var delta = new NodeLayoutPatch
        {
            Mask = NodeLayoutPatchMask.BorderLeft,
            BorderLeftPx16 = NodeLayoutExt.EncodePx16(leftPx),
        };
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting both horizontal (left + right) border widths in logical pixels (0 B GC).</summary>
    public StyleOverride WithBorderX(float widthPx)
    {
        ushort q = NodeLayoutExt.EncodePx16(widthPx);
        var delta = new NodeLayoutPatch
        {
            Mask = NodeLayoutPatchMask.BorderLeft | NodeLayoutPatchMask.BorderRight,
            BorderLeftPx16 = q,
            BorderRightPx16 = q,
        };
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting both vertical (top + bottom) border widths in logical pixels (0 B GC).</summary>
    public StyleOverride WithBorderY(float widthPx)
    {
        ushort q = NodeLayoutExt.EncodePx16(widthPx);
        var delta = new NodeLayoutPatch
        {
            Mask = NodeLayoutPatchMask.BorderTop | NodeLayoutPatchMask.BorderBottom,
            BorderTopPx16 = q,
            BorderBottomPx16 = q,
        };
        return WithLayoutPatch(in delta);
    }

    /// <summary>Returns a copy setting inline-start border width (<c>Left</c> in LTR, <c>Right</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithBorderStart(float widthPx, bool isRtl = false) =>
        isRtl ? WithBorderRight(widthPx) : WithBorderLeft(widthPx);

    /// <summary>Returns a copy setting inline-end border width (<c>Right</c> in LTR, <c>Left</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithBorderEnd(float widthPx, bool isRtl = false) =>
        isRtl ? WithBorderLeft(widthPx) : WithBorderRight(widthPx);

    /// <summary>Returns a copy setting inline-start padding (<c>Left</c> in LTR, <c>Right</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithPaddingStart(float paddingPx, bool isRtl = false)
    {
        Style v = Values;
        StyleOverrideMask edgeBit;
        if (isRtl)
        {
            v.Padding = new Edges(v.Padding.Top, paddingPx, v.Padding.Bottom, v.Padding.Left);
            edgeBit = StyleOverrideMask.PaddingRight;
        }
        else
        {
            v.Padding = new Edges(v.Padding.Top, v.Padding.Right, v.Padding.Bottom, paddingPx);
            edgeBit = StyleOverrideMask.PaddingLeft;
        }

        return new StyleOverride(in v, Mask | edgeBit, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting inline-end padding (<c>Right</c> in LTR, <c>Left</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithPaddingEnd(float paddingPx, bool isRtl = false) =>
        WithPaddingStart(paddingPx, !isRtl);

    /// <summary>Returns a copy setting inline-start margin (<c>Left</c> in LTR, <c>Right</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithMarginStart(float marginPx, bool isRtl = false)
    {
        Style v = Values;
        StyleOverrideMask edgeBit;
        if (isRtl)
        {
            v.Margin = new Edges(v.Margin.Top, marginPx, v.Margin.Bottom, v.Margin.Left);
            edgeBit = StyleOverrideMask.MarginRight;
        }
        else
        {
            v.Margin = new Edges(v.Margin.Top, v.Margin.Right, v.Margin.Bottom, marginPx);
            edgeBit = StyleOverrideMask.MarginLeft;
        }

        return new StyleOverride(in v, Mask | edgeBit, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting inline-end margin (<c>Right</c> in LTR, <c>Left</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithMarginEnd(float marginPx, bool isRtl = false) =>
        WithMarginStart(marginPx, !isRtl);

    /// <summary>Returns a copy setting inline-start inset (<c>Left</c> in LTR, <c>Right</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithInsetStart(float insetPx, bool isRtl = false)
    {
        Style v = Values;
        StyleOverrideMask edgeBit;
        if (isRtl)
        {
            v.Inset = new Edges(v.Inset.Top, insetPx, v.Inset.Bottom, v.Inset.Left);
            edgeBit = StyleOverrideMask.InsetRight;
        }
        else
        {
            v.Inset = new Edges(v.Inset.Top, v.Inset.Right, v.Inset.Bottom, insetPx);
            edgeBit = StyleOverrideMask.InsetLeft;
        }

        return new StyleOverride(in v, Mask | edgeBit, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting inline-end inset (<c>Right</c> in LTR, <c>Left</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithInsetEnd(float insetPx, bool isRtl = false) =>
        WithInsetStart(insetPx, !isRtl);

    /// <summary>Returns a copy setting both inline-start corner radii (<c>TopLeft + BottomLeft</c> in LTR, <c>TopRight + BottomRight</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithRadiusStart(float radiusPx, bool isRtl = false)
    {
        Style v = Values;
        StyleOverrideMask bits;
        if (isRtl)
        {
            v.BorderRadius = new Corners(v.BorderRadius.TopLeft, radiusPx, radiusPx, v.BorderRadius.BottomLeft);
            bits = StyleOverrideMask.RadiusTopRight | StyleOverrideMask.RadiusBottomRight;
        }
        else
        {
            v.BorderRadius = new Corners(radiusPx, v.BorderRadius.TopRight, v.BorderRadius.BottomRight, radiusPx);
            bits = StyleOverrideMask.RadiusTopLeft | StyleOverrideMask.RadiusBottomLeft;
        }

        return new StyleOverride(in v, Mask | bits, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting both inline-end corner radii (<c>TopRight + BottomRight</c> in LTR, <c>TopLeft + BottomLeft</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithRadiusEnd(float radiusPx, bool isRtl = false) =>
        WithRadiusStart(radiusPx, !isRtl);

    /// <summary>Returns a copy setting the start-start corner radius (<c>TopLeft</c> in LTR, <c>TopRight</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithRadiusStartStart(float radiusPx, bool isRtl = false)
    {
        Style v = Values;
        StyleOverrideMask bit;
        if (isRtl)
        {
            v.BorderRadius = new Corners(v.BorderRadius.TopLeft, radiusPx, v.BorderRadius.BottomRight, v.BorderRadius.BottomLeft);
            bit = StyleOverrideMask.RadiusTopRight;
        }
        else
        {
            v.BorderRadius = new Corners(radiusPx, v.BorderRadius.TopRight, v.BorderRadius.BottomRight, v.BorderRadius.BottomLeft);
            bit = StyleOverrideMask.RadiusTopLeft;
        }

        return new StyleOverride(in v, Mask | bit, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting the start-end corner radius (<c>TopRight</c> in LTR, <c>TopLeft</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithRadiusStartEnd(float radiusPx, bool isRtl = false) =>
        WithRadiusStartStart(radiusPx, !isRtl);

    /// <summary>Returns a copy setting the end-start corner radius (<c>BottomLeft</c> in LTR, <c>BottomRight</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithRadiusEndStart(float radiusPx, bool isRtl = false)
    {
        Style v = Values;
        StyleOverrideMask bit;
        if (isRtl)
        {
            v.BorderRadius = new Corners(v.BorderRadius.TopLeft, v.BorderRadius.TopRight, radiusPx, v.BorderRadius.BottomLeft);
            bit = StyleOverrideMask.RadiusBottomRight;
        }
        else
        {
            v.BorderRadius = new Corners(v.BorderRadius.TopLeft, v.BorderRadius.TopRight, v.BorderRadius.BottomRight, radiusPx);
            bit = StyleOverrideMask.RadiusBottomLeft;
        }

        return new StyleOverride(in v, Mask | bit, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in LayoutPatch, in FxPatch, ShadowColorIsFallback);
    }

    /// <summary>Returns a copy setting the end-end corner radius (<c>BottomRight</c> in LTR, <c>BottomLeft</c> in RTL) (0 B GC).</summary>
    public StyleOverride WithRadiusEndEnd(float radiusPx, bool isRtl = false) =>
        WithRadiusEndStart(radiusPx, !isRtl);

    /// <summary>
    /// Returns a copy merging <paramref name="delta"/> into <see cref="LayoutPatch"/> (0 B GC),
    /// preserving CSS precedence when chaining <see cref="WithBorderWidth"/> followed by per-side border builders.
    /// </summary>
    public StyleOverride WithLayoutPatch(in NodeLayoutPatch delta)
    {
        if (!delta.HasAny)
        {
            return this;
        }

        NodeLayoutPatch basePatch = LayoutPatch;
        if ((Mask & StyleOverrideMask.BorderWidth) != 0 &&
            (basePatch.Mask & NodeLayoutPatchMask.BorderSidesAll) == 0 &&
            (delta.Mask & NodeLayoutPatchMask.BorderSidesAll) != 0 &&
            (delta.Mask & NodeLayoutPatchMask.ClearPerSideBorders) == 0)
        {
            NodeLayoutPatch seeded = NodeLayoutPatch.ForUniformSeededSides(NodeLayoutExt.EncodePx16(Values.BorderWidth));
            basePatch.Mask &= ~NodeLayoutPatchMask.ClearPerSideBorders;
            basePatch = NodeLayoutPatch.Merge(in basePatch, in seeded);
        }

        NodeLayoutPatch merged = NodeLayoutPatch.Merge(in basePatch, in delta);
        return new StyleOverride(in Values, Mask, in VisualEffect, in NodeExt, in Gradient, GradientCleared, in Effects, in merged, in FxPatch, ShadowColorIsFallback);
    }
}
