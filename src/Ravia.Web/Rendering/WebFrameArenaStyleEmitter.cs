namespace Ravia.Web;

/// <summary>
/// Zero-GC UTF-8 inline CSS emitter translating <see cref="ElementNode.Style"/>, <see cref="VisualEffect"/>,
/// and <see cref="RichTextSpan"/> typography directly into <see cref="WebNodeTree"/>'s UTF-8 byte slab
/// using <c>--ravia-*</c> CSS custom properties so O(1) Light/Dark theme swaps stay automatic.
/// </summary>
internal static partial class WebFrameArenaStyleEmitter
{
    public static WebUtf8Slice EmitInlineStyle(
        WebNodeTree tree,
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        bool hasPrecedingAbsoluteSibling = false) =>
        EmitInlineStyle(tree, arena, nodeIndex, in el, in arena.AccessibilityPreferences, hasPrecedingAbsoluteSibling);

    public static WebUtf8Slice EmitInlineStyle(
        WebNodeTree tree,
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        in AccessibilityPreferences effectivePrefs,
        bool hasPrecedingAbsoluteSibling = false)
    {
        ref readonly Style s = ref el.Style;
        int start = tree.Utf8Length;

        if (s.Background.IsVisible)
        {
            _ = tree.AppendUtf8("background-color:"u8);
            AppendColorToken(tree, s.Background, fallbackSurfaceForUnknownSlot: false, arena);
            _ = tree.AppendUtf8(";"u8);
        }

        if (ShouldEmitTextColor(in el))
        {
            _ = tree.AppendUtf8("color:"u8);
            AppendColorToken(tree, s.TextColor, fallbackSurfaceForUnknownSlot: false, arena);
            _ = tree.AppendUtf8(";"u8);
        }

        bool hasPositiveUniformBorder = float.IsFinite(s.BorderWidth) && s.BorderWidth > 0f;
        if (hasPositiveUniformBorder)
        {
            _ = tree.AppendUtf8("border:"u8);
            tree.AppendFloatUtf8(s.BorderWidth);
            _ = tree.AppendUtf8("px solid "u8);
            if (s.BorderColor.IsVisible) AppendColorToken(tree, s.BorderColor, fallbackSurfaceForUnknownSlot: false, arena);
            else _ = tree.AppendUtf8("var(--ravia-border-subtle)"u8);
            _ = tree.AppendUtf8(";"u8);
        }

        bool hasPositivePerSideBorder = AppendNodeLayoutExt(tree, arena, nodeIndex, in s, hasPositiveUniformBorder);
        if ((el.Style.Flags & StyleFlags.RoleTextInput) != 0 && !hasPositiveUniformBorder && !hasPositivePerSideBorder)
        {
            _ = tree.AppendUtf8("border-width:0;"u8);
        }

        AppendCorners(tree, in s.BorderRadius);
        AppendEdges(tree, "padding:"u8, in s.Padding);
        AppendEdges(tree, "margin:"u8, in s.Margin);

        if (s.GapRow > 0f && s.GapColumn > 0f && MathF.Abs(s.GapRow - s.GapColumn) <= 0.01f)
        {
            _ = tree.AppendUtf8("gap:"u8);
            tree.AppendFloatUtf8(s.GapRow);
            _ = tree.AppendUtf8("px;"u8);
        }
        else
        {
            if (s.GapRow > 0f)
            {
                _ = tree.AppendUtf8("row-gap:"u8);
                tree.AppendFloatUtf8(s.GapRow);
                _ = tree.AppendUtf8("px;"u8);
            }

            if (s.GapColumn > 0f)
            {
                _ = tree.AppendUtf8("column-gap:"u8);
                tree.AppendFloatUtf8(s.GapColumn);
                _ = tree.AppendUtf8("px;"u8);
            }
        }

        AppendDimension(tree, "width:"u8, s.Width);
        AppendDimension(tree, "height:"u8, s.Height);
        AppendDimension(tree, "min-width:"u8, s.MinWidth);
        AppendDimension(tree, "min-height:"u8, s.MinHeight);
        AppendDimension(tree, "max-width:"u8, s.MaxWidth);
        AppendDimension(tree, "max-height:"u8, s.MaxHeight);

        if (s.FlexGrow > 0f)
        {
            _ = tree.AppendUtf8("flex-grow:"u8);
            tree.AppendFloatUtf8(s.FlexGrow);
            _ = tree.AppendUtf8(";"u8);
        }

        if (float.IsFinite(s.FlexShrink) && MathF.Abs(s.FlexShrink - 1f) > 0.001f)
        {
            _ = tree.AppendUtf8("flex-shrink:"u8);
            tree.AppendFloatUtf8(s.FlexShrink);
            _ = tree.AppendUtf8(";"u8);
        }

        if ((s.Flags & StyleFlags.GridItemSpan) == 0)
        {
            AppendDimension(tree, "flex-basis:"u8, s.FlexBasis);
        }

        if ((s.Flags & StyleFlags.DisplayGrid) != 0)
        {
            _ = tree.AppendUtf8("display:grid;"u8);
        }
        else if (s.Direction == FlexDirection.RowReverse)
        {
            _ = tree.AppendUtf8("flex-direction:row-reverse;"u8);
        }
        else if (s.Direction == FlexDirection.ColumnReverse)
        {
            _ = tree.AppendUtf8("flex-direction:column-reverse;"u8);
        }

        if (s.FlexWrap == FlexWrap.Wrap) _ = tree.AppendUtf8("flex-wrap:wrap;"u8);
        else if (s.FlexWrap == FlexWrap.WrapReverse) _ = tree.AppendUtf8("flex-wrap:wrap-reverse;"u8);

        switch (s.JustifyContent)
        {
            case JustifyContent.FlexEnd: _ = tree.AppendUtf8("justify-content:flex-end;"u8); break;
            case JustifyContent.Center: _ = tree.AppendUtf8("justify-content:center;"u8); break;
            case JustifyContent.SpaceBetween: _ = tree.AppendUtf8("justify-content:space-between;"u8); break;
            case JustifyContent.SpaceAround: _ = tree.AppendUtf8("justify-content:space-around;"u8); break;
            case JustifyContent.SpaceEvenly: _ = tree.AppendUtf8("justify-content:space-evenly;"u8); break;
        }

        switch (s.AlignItems)
        {
            case AlignItems.FlexStart: _ = tree.AppendUtf8("align-items:flex-start;"u8); break;
            case AlignItems.FlexEnd: _ = tree.AppendUtf8("align-items:flex-end;"u8); break;
            case AlignItems.Center: _ = tree.AppendUtf8("align-items:center;"u8); break;
        }

        if (s.Position == PositionMode.Absolute)
        {
            _ = tree.AppendUtf8("position:absolute;"u8);
            AppendInsetEdge(tree, "top:"u8, s.Inset.Top);
            AppendInsetEdge(tree, "right:"u8, s.Inset.Right);
            AppendInsetEdge(tree, "bottom:"u8, s.Inset.Bottom);
            AppendInsetEdge(tree, "left:"u8, s.Inset.Left);
        }
        else if (HasDirectAbsoluteChild(arena, in el) || hasPrecedingAbsoluteSibling)
        {
            _ = tree.AppendUtf8("position:relative;"u8);
        }

        if ((el.InteractionFlags & InteractionFlags.PointerCapture) != 0)
        {
            _ = tree.AppendUtf8("touch-action:none;user-select:none;cursor:pointer;"u8);
        }
        else if ((el.InteractionFlags & InteractionFlags.Clickable) != 0)
        {
            _ = tree.AppendUtf8("cursor:pointer;"u8);
        }

        AppendOverflow(tree, s.EffectiveOverflowX, s.EffectiveOverflowY);

        if (float.IsFinite(s.FontSize) && s.FontSize > 0f && MathF.Abs(s.FontSize - 14f) > 0.01f)
        {
            _ = tree.AppendUtf8("font-size:"u8);
            tree.AppendFloatUtf8(s.FontSize);
            _ = tree.AppendUtf8("px;"u8);
        }

        if (s.FontWeight > 0 && s.FontWeight != 400)
        {
            _ = tree.AppendUtf8("font-weight:"u8);
            tree.AppendIntUtf8(s.FontWeight);
            _ = tree.AppendUtf8(";"u8);
        }

        if (float.IsFinite(s.LineHeight) && s.LineHeight > 0f)
        {
            _ = tree.AppendUtf8("line-height:"u8);
            tree.AppendFloatUtf8(s.LineHeight);
            _ = tree.AppendUtf8("px;"u8);
        }

        AppendUnifiedShadowsAndM13Fx(tree, arena, nodeIndex, in el, in effectivePrefs);

        uint fxIdx = s.VisualEffectIndex;
        if (fxIdx > 0 && fxIdx <= arena.VisualEffectCount)
        {
            AppendVisualEffect(tree, in arena.ActiveVisualEffects[(int)(fxIdx - 1)]);
        }

        int len = tree.Utf8Length - start;
        return len > 0 ? new WebUtf8Slice(start, len) : WebUtf8Slice.Empty;
    }

    private static bool HasDirectAbsoluteChild(FrameArena arena, in ElementNode parent)
    {
        uint child = parent.FirstChildIndex;
        if (child == ElementNode.NoneIndex)
        {
            return false;
        }

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        int guard = 0;
        while (child != ElementNode.NoneIndex && child < (uint)nodes.Length && guard++ < FrameArena.MaxNodes)
        {
            if (nodes[(int)child].Style.Position == PositionMode.Absolute)
            {
                return true;
            }

            child = nodes[(int)child].NextSiblingIndex;
        }

        return false;
    }

    public static WebUtf8Slice EmitRichTextSpanStyle(WebNodeTree tree, in RichTextSpan span, FrameArena? arena = null)
    {
        int start = tree.Utf8Length;
        if (span.Color.IsVisible)
        {
            _ = tree.AppendUtf8("color:"u8);
            AppendColorToken(tree, span.Color, fallbackSurfaceForUnknownSlot: false, arena);
            _ = tree.AppendUtf8(";"u8);
        }

        if (float.IsFinite(span.FontSize) && span.FontSize > 0f)
        {
            _ = tree.AppendUtf8("font-size:"u8);
            tree.AppendFloatUtf8(span.FontSize);
            _ = tree.AppendUtf8("px;"u8);
        }

        if (span.FontWeight > 0)
        {
            _ = tree.AppendUtf8("font-weight:"u8);
            tree.AppendIntUtf8(span.FontWeight);
            _ = tree.AppendUtf8(";"u8);
        }

        if (float.IsFinite(span.LetterSpacingPx) && MathF.Abs(span.LetterSpacingPx) > 0.001f)
        {
            _ = tree.AppendUtf8("letter-spacing:"u8);
            tree.AppendFloatUtf8(span.LetterSpacingPx);
            _ = tree.AppendUtf8("px;"u8);
        }

        if ((span.Flags & RichTextSpanFlags.ItalicSet) != 0)
        {
            _ = tree.AppendUtf8((span.Flags & RichTextSpanFlags.ItalicValue) != 0 ? "font-style:italic;"u8 : "font-style:normal;"u8);
        }

        bool hasUnderline = (span.Flags & RichTextSpanFlags.Underline) == RichTextSpanFlags.Underline;
        bool hasStrike = (span.Flags & RichTextSpanFlags.Strikethrough) == RichTextSpanFlags.Strikethrough;
        if (hasUnderline && hasStrike)
        {
            _ = tree.AppendUtf8("text-decoration:underline line-through;"u8);
        }
        else if (hasUnderline)
        {
            _ = tree.AppendUtf8("text-decoration:underline;"u8);
        }
        else if (hasStrike)
        {
            _ = tree.AppendUtf8("text-decoration:line-through;"u8);
        }

        if ((span.Flags & RichTextSpanFlags.TabularNums) == RichTextSpanFlags.TabularNums)
        {
            _ = tree.AppendUtf8("font-variant-numeric:tabular-nums;"u8);
        }

        int len = tree.Utf8Length - start;
        return len > 0 ? new WebUtf8Slice(start, len) : WebUtf8Slice.Empty;
    }

    private static bool ShouldEmitTextColor(in ElementNode el)
    {
        if (!el.Style.TextColor.IsVisible) return false;
        if (!el.Style.TextColor.IsLiteral &&
            el.Style.TextColor.PaletteIndex == (ushort)ThemeColorId.TextPrimary &&
            !el.Style.TextColor.HasThemeAlphaScale &&
            el.Kind is not (ElementKind.Text or ElementKind.RichText))
        {
            return false;
        }

        return true;
    }

    internal static void AppendColorToken(
        WebNodeTree tree,
        ColorToken token,
        bool fallbackSurfaceForUnknownSlot = false,
        FrameArena? arena = null)
    {
        if (token.IsLiteral)
        {
            AppendLiteralRgba(tree, token.LiteralRgba8);
            return;
        }

        if (token.PaletteIndex >= 24)
        {
            if (token.PaletteIndex < 64 &&
                RaviaWebCssRegistry.TryGetCustomColorVarUtf8((byte)token.PaletteIndex, out ReadOnlySpan<byte> customVar))
            {
                AppendCssVarColor(tree, customVar, token);
                return;
            }

            if (arena is not null)
            {
                uint resolved = arena.ActivePalette.Resolve(token).ToHexRgba();
                if ((resolved & 0xFFu) != 0u)
                {
                    AppendLiteralRgba(tree, resolved);
                    return;
                }
            }
        }

        ReadOnlySpan<byte> varName = ResolveThemeColorVar((ThemeColorId)token.PaletteIndex, fallbackSurfaceForUnknownSlot);
        AppendCssVarColor(tree, varName, token);
    }

    private static void AppendCssVarColor(WebNodeTree tree, ReadOnlySpan<byte> varName, ColorToken token)
    {
        if (token.HasThemeAlphaScale)
        {
            int pct = (int)MathF.Round(token.ThemeAlphaMultiplier * 100f);
            _ = tree.AppendUtf8("color-mix(in srgb,var("u8);
            _ = tree.AppendUtf8(varName);
            _ = tree.AppendUtf8(") "u8);
            tree.AppendIntUtf8(pct);
            _ = tree.AppendUtf8("%,transparent)"u8);
        }
        else
        {
            _ = tree.AppendUtf8("var("u8);
            _ = tree.AppendUtf8(varName);
            _ = tree.AppendUtf8(")"u8);
        }
    }

    private static void AppendLiteralRgba(WebNodeTree tree, uint rgba)
    {
        byte r = (byte)((rgba >> 24) & 0xFF);
        byte g = (byte)((rgba >> 16) & 0xFF);
        byte b = (byte)((rgba >> 8) & 0xFF);
        byte a = (byte)(rgba & 0xFF);
        if (a == 255)
        {
            _ = tree.AppendUtf8("rgb("u8);
            tree.AppendIntUtf8(r);
            _ = tree.AppendUtf8(","u8);
            tree.AppendIntUtf8(g);
            _ = tree.AppendUtf8(","u8);
            tree.AppendIntUtf8(b);
            _ = tree.AppendUtf8(")"u8);
        }
        else
        {
            _ = tree.AppendUtf8("rgba("u8);
            tree.AppendIntUtf8(r);
            _ = tree.AppendUtf8(","u8);
            tree.AppendIntUtf8(g);
            _ = tree.AppendUtf8(","u8);
            tree.AppendIntUtf8(b);
            _ = tree.AppendUtf8(","u8);
            tree.AppendFloatUtf8(a / 255f);
            _ = tree.AppendUtf8(")"u8);
        }
    }

    private static bool AppendNodeLayoutExt(
        WebNodeTree tree,
        FrameArena arena,
        uint nodeIndex,
        in Style s,
        bool hasPositiveUniformBorder)
    {
        if (!arena.TryGetNodeLayoutExt(nodeIndex, out NodeLayoutExt ext))
        {
            return false;
        }

        TextDirection dir = ext.TextDirection;
        if (dir == TextDirection.Rtl)
        {
            _ = tree.AppendUtf8("direction:rtl;"u8);
        }
        else if (dir == TextDirection.Ltr)
        {
            _ = tree.AppendUtf8("direction:ltr;"u8);
        }
        else if (dir == TextDirection.Auto)
        {
            _ = tree.AppendUtf8("unicode-bidi:plaintext;text-align:start;"u8);
        }

        if (!ext.HasPerSideBorders)
        {
            return false;
        }

        float top = NodeLayoutExt.DecodePx16(ext.BorderTopPx16);
        float right = NodeLayoutExt.DecodePx16(ext.BorderRightPx16);
        float bottom = NodeLayoutExt.DecodePx16(ext.BorderBottomPx16);
        float left = NodeLayoutExt.DecodePx16(ext.BorderLeftPx16);
        bool anyPositive = top > 0f || right > 0f || bottom > 0f || left > 0f;

        _ = tree.AppendUtf8("border-top-width:"u8);
        tree.AppendFloatUtf8(top);
        _ = tree.AppendUtf8("px;border-right-width:"u8);
        tree.AppendFloatUtf8(right);
        _ = tree.AppendUtf8("px;border-bottom-width:"u8);
        tree.AppendFloatUtf8(bottom);
        _ = tree.AppendUtf8("px;border-left-width:"u8);
        tree.AppendFloatUtf8(left);
        _ = tree.AppendUtf8("px;"u8);

        if (anyPositive && !hasPositiveUniformBorder)
        {
            _ = tree.AppendUtf8("border-style:solid;border-color:"u8);
            if (s.BorderColor.IsVisible) AppendColorToken(tree, s.BorderColor, fallbackSurfaceForUnknownSlot: false, arena);
            else _ = tree.AppendUtf8("var(--ravia-border-subtle)"u8);
            _ = tree.AppendUtf8(";"u8);
        }

        return anyPositive;
    }

    private static ReadOnlySpan<byte> ResolveThemeColorVar(ThemeColorId id, bool fallbackSurfaceForUnknownSlot = false) => id switch
    {
        ThemeColorId.AppBackground => "--ravia-app-background"u8,
        ThemeColorId.Surface => "--ravia-surface"u8,
        ThemeColorId.SurfaceElevated => "--ravia-surface-elevated"u8,
        ThemeColorId.BorderSubtle => "--ravia-border-subtle"u8,
        ThemeColorId.BorderStrong => "--ravia-border-strong"u8,
        ThemeColorId.TextPrimary => "--ravia-text-primary"u8,
        ThemeColorId.TextSecondary => "--ravia-text-secondary"u8,
        ThemeColorId.TextMuted => "--ravia-text-muted"u8,
        ThemeColorId.Accent => "--ravia-accent"u8,
        ThemeColorId.AccentMuted => "--ravia-accent-muted"u8,
        ThemeColorId.StatusSuccess => "--ravia-status-success"u8,
        ThemeColorId.Shadow => "--ravia-shadow"u8,
        ThemeColorId.BadgeBackground => "--ravia-badge-background"u8,
        ThemeColorId.BadgeBorder => "--ravia-badge-border"u8,
        ThemeColorId.BadgeText => "--ravia-badge-text"u8,
        ThemeColorId.AccentHover => "--ravia-accent-hover"u8,
        ThemeColorId.AccentPressed => "--ravia-accent-pressed"u8,
        ThemeColorId.SurfaceHover => "--ravia-surface-hover"u8,
        ThemeColorId.FocusRing => "--ravia-focus-ring"u8,
        ThemeColorId.Danger => "--ravia-danger"u8,
        ThemeColorId.Warning => "--ravia-warning"u8,
        ThemeColorId.Selection => "--ravia-selection"u8,
        ThemeColorId.ScrollbarThumb => "--ravia-scrollbar-thumb"u8,
        ThemeColorId.Transparent => "--ravia-transparent"u8,
        _ => fallbackSurfaceForUnknownSlot ? "--ravia-surface"u8 : "--ravia-transparent"u8,
    };

    private static void AppendDimension(WebNodeTree tree, ReadOnlySpan<byte> prop, Dimension dim)
    {
        if (dim.Unit == DimensionUnit.Auto || !float.IsFinite(dim.Value))
        {
            return;
        }

        _ = tree.AppendUtf8(prop);
        tree.AppendFloatUtf8(dim.Value);
        _ = tree.AppendUtf8(dim.Unit == DimensionUnit.Percent ? "%;"u8 : "px;"u8);
    }

    private static void AppendEdges(WebNodeTree tree, ReadOnlySpan<byte> prop, in Edges e)
    {
        if (MathF.Abs(e.Top) <= 0.01f && MathF.Abs(e.Right) <= 0.01f &&
            MathF.Abs(e.Bottom) <= 0.01f && MathF.Abs(e.Left) <= 0.01f)
        {
            return;
        }

        _ = tree.AppendUtf8(prop);
        if (MathF.Abs(e.Top - e.Right) <= 0.01f && MathF.Abs(e.Top - e.Bottom) <= 0.01f && MathF.Abs(e.Top - e.Left) <= 0.01f)
        {
            tree.AppendFloatUtf8(e.Top);
            _ = tree.AppendUtf8("px;"u8);
            return;
        }

        tree.AppendFloatUtf8(e.Top);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(e.Right);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(e.Bottom);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(e.Left);
        _ = tree.AppendUtf8("px;"u8);
    }

    private static void AppendCorners(WebNodeTree tree, in Corners c)
    {
        if (c.TopLeft <= 0.01f && c.TopRight <= 0.01f && c.BottomRight <= 0.01f && c.BottomLeft <= 0.01f)
        {
            return;
        }

        _ = tree.AppendUtf8("border-radius:"u8);
        if (MathF.Abs(c.TopLeft - c.TopRight) <= 0.01f &&
            MathF.Abs(c.TopLeft - c.BottomRight) <= 0.01f &&
            MathF.Abs(c.TopLeft - c.BottomLeft) <= 0.01f)
        {
            tree.AppendFloatUtf8(c.TopLeft);
            _ = tree.AppendUtf8("px;"u8);
            return;
        }

        tree.AppendFloatUtf8(c.TopLeft);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(c.TopRight);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(c.BottomRight);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(c.BottomLeft);
        _ = tree.AppendUtf8("px;"u8);
    }

    private static void AppendInsetEdge(WebNodeTree tree, ReadOnlySpan<byte> prop, float val)
    {
        if (!float.IsFinite(val)) return;
        _ = tree.AppendUtf8(prop);
        tree.AppendFloatUtf8(val);
        _ = tree.AppendUtf8("px;"u8);
    }

    private static void AppendOverflow(WebNodeTree tree, OverflowMode ox, OverflowMode oy)
    {
        if (ox == OverflowMode.Visible && oy == OverflowMode.Visible) return;
        if (ox == oy)
        {
            _ = tree.AppendUtf8(ox == OverflowMode.Scroll ? "overflow:auto;"u8 : "overflow:hidden;"u8);
            return;
        }

        if (ox != OverflowMode.Visible)
        {
            _ = tree.AppendUtf8(ox == OverflowMode.Scroll ? "overflow-x:auto;"u8 : "overflow-x:hidden;"u8);
        }

        if (oy != OverflowMode.Visible)
        {
            _ = tree.AppendUtf8(oy == OverflowMode.Scroll ? "overflow-y:auto;"u8 : "overflow-y:hidden;"u8);
        }
    }

    private static void AppendVisualEffect(WebNodeTree tree, in VisualEffect fx)
    {
        if (fx.IsIdentity) return;

        if (float.IsFinite(fx.Opacity) && MathF.Abs(fx.Opacity - 1f) > 0.001f)
        {
            _ = tree.AppendUtf8("opacity:"u8);
            tree.AppendFloatUtf8(Math.Clamp(fx.Opacity, 0f, 1f));
            _ = tree.AppendUtf8(";"u8);
        }

        bool hasT = MathF.Abs(fx.TranslateX) > 0.001f || MathF.Abs(fx.TranslateY) > 0.001f;
        bool hasS = MathF.Abs(fx.ScaleX - 1f) > 0.001f || MathF.Abs(fx.ScaleY - 1f) > 0.001f;
        bool hasR = MathF.Abs(fx.RotationRadians) > 0.0005f;
        if (hasT || hasS || hasR)
        {
            if (MathF.Abs(fx.OriginX - 0.5f) > 0.001f || MathF.Abs(fx.OriginY - 0.5f) > 0.001f)
            {
                _ = tree.AppendUtf8("transform-origin:"u8);
                tree.AppendFloatUtf8(fx.OriginX * 100f);
                _ = tree.AppendUtf8("% "u8);
                tree.AppendFloatUtf8(fx.OriginY * 100f);
                _ = tree.AppendUtf8("%;"u8);
            }

            _ = tree.AppendUtf8("transform:"u8);
            if (hasT)
            {
                _ = tree.AppendUtf8("translate("u8);
                tree.AppendFloatUtf8(fx.TranslateX);
                _ = tree.AppendUtf8("px,"u8);
                tree.AppendFloatUtf8(fx.TranslateY);
                _ = tree.AppendUtf8("px) "u8);
            }

            if (hasS)
            {
                _ = tree.AppendUtf8("scale("u8);
                tree.AppendFloatUtf8(fx.ScaleX);
                _ = tree.AppendUtf8(","u8);
                tree.AppendFloatUtf8(fx.ScaleY);
                _ = tree.AppendUtf8(") "u8);
            }

            if (hasR)
            {
                _ = tree.AppendUtf8("rotate("u8);
                tree.AppendFloatUtf8(fx.RotationRadians);
                _ = tree.AppendUtf8("rad)"u8);
            }

            _ = tree.AppendUtf8(";"u8);
        }
    }
}
