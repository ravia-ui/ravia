using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.WebCss;

internal static partial class WebCssDesignSystemEmitter
{
    private const ulong MaskDirection = 1UL << 0, MaskJustifyContent = 1UL << 1, MaskAlignItems = 1UL << 2;
    private const ulong MaskFlexWrap = 1UL << 3, MaskPosition = 1UL << 4, MaskOverflow = 1UL << 5, MaskOverflowY = 1UL << 6;
    private const ulong MaskFontWeight = 1UL << 7, MaskWidth = 1UL << 8, MaskHeight = 1UL << 9;
    private const ulong MaskMinWidth = 1UL << 10, MaskMinHeight = 1UL << 11, MaskMaxWidth = 1UL << 12, MaskMaxHeight = 1UL << 13;
    private const ulong MaskPaddingTop = 1UL << 14, MaskPaddingRight = 1UL << 15, MaskPaddingBottom = 1UL << 16, MaskPaddingLeft = 1UL << 17;
    private const ulong MaskMarginTop = 1UL << 18, MaskMarginRight = 1UL << 19, MaskMarginBottom = 1UL << 20, MaskMarginLeft = 1UL << 21;
    private const ulong MaskInsetTop = 1UL << 22, MaskInsetRight = 1UL << 23, MaskInsetBottom = 1UL << 24, MaskInsetLeft = 1UL << 25;
    private const ulong MaskFlexGrow = 1UL << 26, MaskFlexShrink = 1UL << 27, MaskFlexBasis = 1UL << 28;
    private const ulong MaskGapRow = 1UL << 29, MaskGapColumn = 1UL << 30;
    private const ulong MaskRadiusTopLeft = 1UL << 31, MaskRadiusTopRight = 1UL << 32, MaskRadiusBottomRight = 1UL << 33, MaskRadiusBottomLeft = 1UL << 34;
    private const ulong MaskBorderWidth = 1UL << 35, MaskFontSize = 1UL << 36, MaskLineHeight = 1UL << 37;
    private const ulong MaskBackground = 1UL << 38, MaskBorderColor = 1UL << 39, MaskTextColor = 1UL << 40;
    private const ulong MaskShadowOffsetX = 1UL << 41, MaskShadowOffsetY = 1UL << 42, MaskShadowBlur = 1UL << 43, MaskShadowSpread = 1UL << 44, MaskShadowColor = 1UL << 45;
    private const ulong MaskTextNoWrap = 1UL << 48, MaskTextEllipsis = 1UL << 49, MaskDisplayNone = 1UL << 50;
    private const ulong MaskOpacity = 1UL << 51, MaskTranslateX = 1UL << 52, MaskTranslateY = 1UL << 53, MaskScaleX = 1UL << 54, MaskScaleY = 1UL << 55;
    private const ulong MaskTransformOrigin = 1UL << 56, MaskRotation = 1UL << 61;

    private static void BuildPatchDeclarations(
        ResolvedStylePatch p,
        ResolvedStylePatch? rtlPeer,
        CustomThemeModel customTheme,
        bool emitBgLayerVars,
        string? targetLocalName,
        out string commonDecls,
        out string? ltrOnlyDecls,
        out string? rtlOnlyDecls,
        out WebCssRequiredKeyframes keyframes,
        out WebCssFxMediaFlags fxMedia)
    {
        var common = new StringBuilder(192);
        var ltrOnly = new StringBuilder(64);
        var rtlOnly = new StringBuilder(64);
        keyframes = WebCssRequiredKeyframes.None;
        fxMedia = WebCssFxMediaFlags.None;

        ulong m = p.StyleOverrideMaskBits;

        // 1. Display / Flex / Position / Overflow
        if ((m & MaskDisplayNone) != 0)
        {
            string visibleDisplay = targetLocalName switch
            {
                "Button" or "Link" or "NavLink" or "Icon" => "inline-flex",
                "Text" => "inline",
                "Image" => "block",
                "TextInput" => "inline-block",
                _ => "flex",
            };
            WebCssRuleEmitter.AppendDecl(common, "display", p.DisplayNone ? "none" : visibleDisplay);
        }
        if ((m & MaskDirection) != 0 && p.Direction is not null)
        {
            WebCssRuleEmitter.AppendDecl(common, "flex-direction", p.Direction switch
            {
                "Row" => "row",
                "Column" => "column",
                "RowReverse" => "row-reverse",
                "ColumnReverse" => "column-reverse",
                _ => "row",
            });
        }

        if ((m & MaskJustifyContent) != 0 && p.JustifyContent is not null)
        {
            WebCssRuleEmitter.AppendDecl(common, "justify-content", p.JustifyContent switch
            {
                "FlexStart" => "flex-start",
                "FlexEnd" => "flex-end",
                "Center" => "center",
                "SpaceBetween" => "space-between",
                "SpaceAround" => "space-around",
                "SpaceEvenly" => "space-evenly",
                _ => "flex-start",
            });
        }

        if ((m & MaskAlignItems) != 0 && p.AlignItems is not null)
        {
            WebCssRuleEmitter.AppendDecl(common, "align-items", p.AlignItems switch
            {
                "Stretch" => "stretch",
                "FlexStart" => "flex-start",
                "FlexEnd" => "flex-end",
                "Center" => "center",
                _ => "stretch",
            });
        }

        if ((m & MaskFlexWrap) != 0 && p.FlexWrap is not null)
        {
            WebCssRuleEmitter.AppendDecl(common, "flex-wrap", p.FlexWrap switch
            {
                "Wrap" => "wrap",
                "WrapReverse" => "wrap-reverse",
                _ => "nowrap",
            });
        }

        if ((m & MaskPosition) != 0 && p.Position is not null)
        {
            WebCssRuleEmitter.AppendDecl(common, "position", string.Equals(p.Position, "Absolute", StringComparison.Ordinal) ? "absolute" : "relative");
        }

        if ((m & MaskOverflow) != 0 && p.Overflow is not null)
        {
            string ov = MapOverflow(p.Overflow);
            if ((m & MaskOverflowY) != 0 && p.OverflowY is not null)
            {
                WebCssRuleEmitter.AppendDecl(common, "overflow-x", ov);
                WebCssRuleEmitter.AppendDecl(common, "overflow-y", MapOverflow(p.OverflowY));
            }
            else
            {
                WebCssRuleEmitter.AppendDecl(common, "overflow", ov);
            }
        }
        else if ((m & MaskOverflowY) != 0 && p.OverflowY is not null)
        {
            WebCssRuleEmitter.AppendDecl(common, "overflow-y", MapOverflow(p.OverflowY));
        }

        if ((m & MaskFlexGrow) != 0) WebCssRuleEmitter.AppendDecl(common, "flex-grow", WebCssRuleEmitter.FormatFloat(p.FlexGrow));
        if ((m & MaskFlexShrink) != 0) WebCssRuleEmitter.AppendDecl(common, "flex-shrink", WebCssRuleEmitter.FormatFloat(p.FlexShrink));
        if ((m & MaskFlexBasis) != 0) WebCssRuleEmitter.AppendDecl(common, "flex-basis", WebCssRuleEmitter.FormatDimension(p.FlexBasis));

        // 2. Dimensions
        if ((m & MaskWidth) != 0) WebCssRuleEmitter.AppendDecl(common, "width", WebCssRuleEmitter.FormatDimension(p.Width));
        if ((m & MaskHeight) != 0) WebCssRuleEmitter.AppendDecl(common, "height", WebCssRuleEmitter.FormatDimension(p.Height));
        if ((m & MaskMinWidth) != 0) WebCssRuleEmitter.AppendDecl(common, "min-width", WebCssRuleEmitter.FormatDimension(p.MinWidth));
        if ((m & MaskMinHeight) != 0) WebCssRuleEmitter.AppendDecl(common, "min-height", WebCssRuleEmitter.FormatDimension(p.MinHeight));
        if ((m & MaskMaxWidth) != 0) WebCssRuleEmitter.AppendDecl(common, "max-width", WebCssRuleEmitter.FormatDimension(p.MaxWidth));
        if ((m & MaskMaxHeight) != 0) WebCssRuleEmitter.AppendDecl(common, "max-height", WebCssRuleEmitter.FormatDimension(p.MaxHeight));

        // 3. Spacing (Padding, Margin, Inset, Gap) with lossless pure-logical vs :where(:dir(ltr|rtl)) handling.
        if ((m & MaskPaddingTop) != 0) WebCssRuleEmitter.AppendDecl(common, "padding-top", WebCssRuleEmitter.FormatPx(p.PaddingTop));
        if ((m & MaskPaddingBottom) != 0) WebCssRuleEmitter.AppendDecl(common, "padding-bottom", WebCssRuleEmitter.FormatPx(p.PaddingBottom));
        EmitHorizontalEdgeAxis(
            common, ltrOnly, rtlOnly,
            ltrHasLeft: (m & MaskPaddingLeft) != 0, ltrLeft: p.PaddingLeft,
            ltrHasRight: (m & MaskPaddingRight) != 0, ltrRight: p.PaddingRight,
            rtlPeer is not null,
            rtlHasLeft: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskPaddingLeft) != 0,
            rtlLeft: rtlPeer?.PaddingLeft ?? 0f,
            rtlHasRight: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskPaddingRight) != 0,
            rtlRight: rtlPeer?.PaddingRight ?? 0f,
            "padding-left", "padding-right", "padding-inline-start", "padding-inline-end", allowAuto: false);

        if ((m & MaskMarginTop) != 0) WebCssRuleEmitter.AppendDecl(common, "margin-top", WebCssRuleEmitter.FormatSpacingOrAuto(p.MarginTop));
        if ((m & MaskMarginBottom) != 0) WebCssRuleEmitter.AppendDecl(common, "margin-bottom", WebCssRuleEmitter.FormatSpacingOrAuto(p.MarginBottom));
        EmitHorizontalEdgeAxis(
            common, ltrOnly, rtlOnly,
            ltrHasLeft: (m & MaskMarginLeft) != 0, ltrLeft: p.MarginLeft,
            ltrHasRight: (m & MaskMarginRight) != 0, ltrRight: p.MarginRight,
            rtlPeer is not null,
            rtlHasLeft: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskMarginLeft) != 0,
            rtlLeft: rtlPeer?.MarginLeft ?? 0f,
            rtlHasRight: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskMarginRight) != 0,
            rtlRight: rtlPeer?.MarginRight ?? 0f,
            "margin-left", "margin-right", "margin-inline-start", "margin-inline-end", allowAuto: true);

        if ((m & MaskInsetTop) != 0) WebCssRuleEmitter.AppendDecl(common, "top", WebCssRuleEmitter.FormatSpacingOrAuto(p.InsetTop));
        if ((m & MaskInsetBottom) != 0) WebCssRuleEmitter.AppendDecl(common, "bottom", WebCssRuleEmitter.FormatSpacingOrAuto(p.InsetBottom));
        EmitHorizontalEdgeAxis(
            common, ltrOnly, rtlOnly,
            ltrHasLeft: (m & MaskInsetLeft) != 0, ltrLeft: p.InsetLeft,
            ltrHasRight: (m & MaskInsetRight) != 0, ltrRight: p.InsetRight,
            rtlPeer is not null,
            rtlHasLeft: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskInsetLeft) != 0,
            rtlLeft: rtlPeer?.InsetLeft ?? 0f,
            rtlHasRight: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskInsetRight) != 0,
            rtlRight: rtlPeer?.InsetRight ?? 0f,
            "left", "right", "inset-inline-start", "inset-inline-end", allowAuto: true);

        if ((m & MaskGapRow) != 0 && (m & MaskGapColumn) != 0 && p.GapRow == p.GapColumn)
        {
            WebCssRuleEmitter.AppendDecl(common, "gap", WebCssRuleEmitter.FormatPx(p.GapRow));
        }
        else
        {
            if ((m & MaskGapRow) != 0) WebCssRuleEmitter.AppendDecl(common, "row-gap", WebCssRuleEmitter.FormatPx(p.GapRow));
            if ((m & MaskGapColumn) != 0) WebCssRuleEmitter.AppendDecl(common, "column-gap", WebCssRuleEmitter.FormatPx(p.GapColumn));
        }

        // 4. Typography
        if ((m & MaskFontSize) != 0) WebCssRuleEmitter.AppendDecl(common, "font-size", WebCssRuleEmitter.FormatPx(p.FontSize));
        if ((m & MaskFontWeight) != 0) WebCssRuleEmitter.AppendDecl(common, "font-weight", p.FontWeight.ToString(CultureInfo.InvariantCulture));
        if ((m & MaskLineHeight) != 0)
        {
            WebCssRuleEmitter.AppendDecl(common, "line-height", p.LineHeight <= 0f ? "normal" : WebCssRuleEmitter.FormatPx(p.LineHeight));
        }

        if ((m & MaskTextNoWrap) != 0) WebCssRuleEmitter.AppendDecl(common, "white-space", p.TextNoWrap ? "nowrap" : "normal");
        if ((m & MaskTextEllipsis) != 0) WebCssRuleEmitter.AppendDecl(common, "text-overflow", p.TextEllipsis ? "ellipsis" : "clip");

        // 5. Paint (unconditionally emit --ravia-bg-current & IsGuaranteedOpaqueColor --ravia-bg-solid)
        if ((m & MaskBackground) != 0)
        {
            string bgCss = WebCssRuleEmitter.FormatCssColor(p.Background, customTheme);
            WebCssRuleEmitter.AppendDecl(common, "background-color", bgCss);
            WebCssRuleEmitter.AppendDecl(common, "--ravia-bg-current", bgCss);
            WebCssRuleEmitter.AppendDecl(common, "--ravia-bg-solid", WebCssRuleEmitter.IsGuaranteedOpaqueColor(p.Background, customTheme)
                ? WebCssRuleEmitter.FormatCssSolidColor(p.Background, customTheme)
                : "initial");
        }

        if ((m & MaskTextColor) != 0) WebCssRuleEmitter.AppendDecl(common, "color", WebCssRuleEmitter.FormatCssColor(p.TextColor, customTheme));
        if ((m & MaskBorderColor) != 0) WebCssRuleEmitter.AppendDecl(common, "border-color", WebCssRuleEmitter.FormatCssColor(p.BorderColor, customTheme));

        // 6. Outline (Border width, per-side borders, direction, and corner radii)
        EmitOutlineAndLayoutPatch(common, ltrOnly, rtlOnly, p, rtlPeer, m);

        // 7. VisualEffect (opacity, transforms)
        EmitVisualEffects(common, p, m);

        // 8. Shadows, Rings, Backdrop Blur, and M13 FX (with associative per-effect clears)
        EmitEffectsAndFx(common, p, m, customTheme, emitBgLayerVars, ref keyframes, ref fxMedia);

        commonDecls = common.ToString();
        ltrOnlyDecls = ltrOnly.Length > 0 ? ltrOnly.ToString() : null;
        rtlOnlyDecls = rtlOnly.Length > 0 ? rtlOnly.ToString() : null;
    }

    private static void EmitHorizontalEdgeAxis(
        StringBuilder common,
        StringBuilder ltrOnly,
        StringBuilder rtlOnly,
        bool ltrHasLeft,
        float ltrLeft,
        bool ltrHasRight,
        float ltrRight,
        bool hasRtlPeer,
        bool rtlHasLeft,
        float rtlLeft,
        bool rtlHasRight,
        float rtlRight,
        string physLeftProp,
        string physRightProp,
        string logicalStartProp,
        string logicalEndProp,
        bool allowAuto)
    {
        if (!ltrHasLeft && !ltrHasRight && !rtlHasLeft && !rtlHasRight)
        {
            return;
        }

        string Fmt(float v) => allowAuto ? WebCssRuleEmitter.FormatSpacingOrAuto(v) : WebCssRuleEmitter.FormatPx(v);

        if (!hasRtlPeer)
        {
            if (ltrHasLeft) WebCssRuleEmitter.AppendDecl(common, physLeftProp, Fmt(ltrLeft));
            if (ltrHasRight) WebCssRuleEmitter.AppendDecl(common, physRightProp, Fmt(ltrRight));
            return;
        }

        bool identical =
            ltrHasLeft == rtlHasLeft &&
            ltrHasRight == rtlHasRight &&
            (!ltrHasLeft || FloatEq(ltrLeft, rtlLeft)) &&
            (!ltrHasRight || FloatEq(ltrRight, rtlRight));
        if (identical)
        {
            if (ltrHasLeft) WebCssRuleEmitter.AppendDecl(common, physLeftProp, Fmt(ltrLeft));
            if (ltrHasRight) WebCssRuleEmitter.AppendDecl(common, physRightProp, Fmt(ltrRight));
            return;
        }

        bool pureLogicalSwap =
            ltrHasLeft == rtlHasRight &&
            ltrHasRight == rtlHasLeft &&
            (!ltrHasLeft || FloatEq(ltrLeft, rtlRight)) &&
            (!ltrHasRight || FloatEq(ltrRight, rtlLeft));
        if (pureLogicalSwap)
        {
            if (ltrHasLeft) WebCssRuleEmitter.AppendDecl(common, logicalStartProp, Fmt(ltrLeft));
            if (ltrHasRight) WebCssRuleEmitter.AppendDecl(common, logicalEndProp, Fmt(ltrRight));
            return;
        }

        // Mixed physical + logical axis (e.g. ps-4 pr-2): emit direction-scoped physical edges under
        // :where(:dir(ltr)) and :where(:dir(rtl)) so unset edges never leak across directions.
        if (ltrHasLeft) WebCssRuleEmitter.AppendDecl(ltrOnly, physLeftProp, Fmt(ltrLeft));
        if (ltrHasRight) WebCssRuleEmitter.AppendDecl(ltrOnly, physRightProp, Fmt(ltrRight));
        if (rtlHasLeft) WebCssRuleEmitter.AppendDecl(rtlOnly, physLeftProp, Fmt(rtlLeft));
        if (rtlHasRight) WebCssRuleEmitter.AppendDecl(rtlOnly, physRightProp, Fmt(rtlRight));
    }

    private static void EmitOutlineAndLayoutPatch(
        StringBuilder common,
        StringBuilder ltrOnly,
        StringBuilder rtlOnly,
        ResolvedStylePatch p,
        ResolvedStylePatch? rtlPeer,
        ulong m)
    {
        if ((m & MaskBorderWidth) != 0)
        {
            WebCssRuleEmitter.AppendDecl(common, "border-width", WebCssRuleEmitter.FormatPx(p.BorderWidth));
            if (p.BorderWidth > 0f)
            {
                WebCssRuleEmitter.AppendDecl(common, "border-style", "solid");
            }
        }

        ResolvedNodeLayoutPatch lp = p.LayoutPatch;
        ResolvedNodeLayoutPatch rlp = rtlPeer?.LayoutPatch ?? default;
        if ((lp.Mask & ResolvedNodeLayoutPatchMask.TextDirection) != 0 && lp.TextDirection is not null)
        {
            // Note: stylesheet `@apply dir-rtl`/`dir-ltr` emits CSS `direction` only (CSS cannot write HTML `dir`
            // attributes, so mixed physical+logical `:dir()` selectors require element `Class="dir-rtl"`/`PushDirection`).
            if (string.Equals(lp.TextDirection, "Rtl", StringComparison.Ordinal))
            {
                WebCssRuleEmitter.AppendDecl(common, "direction", "rtl");
            }
            else if (string.Equals(lp.TextDirection, "Ltr", StringComparison.Ordinal))
            {
                WebCssRuleEmitter.AppendDecl(common, "direction", "ltr");
            }
            else if (string.Equals(lp.TextDirection, "Auto", StringComparison.Ordinal))
            {
                WebCssRuleEmitter.AppendDecl(common, "unicode-bidi", "plaintext");
                WebCssRuleEmitter.AppendDecl(common, "text-align", "start");
            }
        }

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.BorderTop) != 0)
        {
            AppendBorderSide(common, "border-top", lp.BorderTopPx);
        }

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.BorderBottom) != 0)
        {
            AppendBorderSide(common, "border-bottom", lp.BorderBottomPx);
        }

        bool ltrBL = (lp.Mask & ResolvedNodeLayoutPatchMask.BorderLeft) != 0;
        bool ltrBR = (lp.Mask & ResolvedNodeLayoutPatchMask.BorderRight) != 0;
        bool rtlBL = rtlPeer is not null && (rlp.Mask & ResolvedNodeLayoutPatchMask.BorderLeft) != 0;
        bool rtlBR = rtlPeer is not null && (rlp.Mask & ResolvedNodeLayoutPatchMask.BorderRight) != 0;
        if (ltrBL || ltrBR || rtlBL || rtlBR)
        {
            bool pureSwap = rtlPeer is not null &&
                ltrBL == rtlBR && ltrBR == rtlBL &&
                (!ltrBL || FloatEq(lp.BorderLeftPx, rlp.BorderRightPx)) &&
                (!ltrBR || FloatEq(lp.BorderRightPx, rlp.BorderLeftPx)) &&
                !(ltrBL == rtlBL && ltrBR == rtlBR && (!ltrBL || FloatEq(lp.BorderLeftPx, rlp.BorderLeftPx)) && (!ltrBR || FloatEq(lp.BorderRightPx, rlp.BorderRightPx)));

            if (pureSwap)
            {
                if (ltrBL) AppendBorderSide(common, "border-inline-start", lp.BorderLeftPx);
                if (ltrBR) AppendBorderSide(common, "border-inline-end", lp.BorderRightPx);
            }
            else if (rtlPeer is null || (ltrBL == rtlBL && ltrBR == rtlBR && (!ltrBL || FloatEq(lp.BorderLeftPx, rlp.BorderLeftPx)) && (!ltrBR || FloatEq(lp.BorderRightPx, rlp.BorderRightPx))))
            {
                if (ltrBL) AppendBorderSide(common, "border-left", lp.BorderLeftPx);
                if (ltrBR) AppendBorderSide(common, "border-right", lp.BorderRightPx);
            }
            else
            {
                if (ltrBL) AppendBorderSide(ltrOnly, "border-left", lp.BorderLeftPx);
                if (ltrBR) AppendBorderSide(ltrOnly, "border-right", lp.BorderRightPx);
                if (rtlBL) AppendBorderSide(rtlOnly, "border-left", rlp.BorderLeftPx);
                if (rtlBR) AppendBorderSide(rtlOnly, "border-right", rlp.BorderRightPx);
            }
        }

        // Corner radii (top pair + bottom pair with pure-logical vs :where(:dir) handling).
        EmitHorizontalEdgeAxis(
            common, ltrOnly, rtlOnly,
            ltrHasLeft: (m & MaskRadiusTopLeft) != 0, ltrLeft: p.RadiusTopLeft,
            ltrHasRight: (m & MaskRadiusTopRight) != 0, ltrRight: p.RadiusTopRight,
            rtlPeer is not null,
            rtlHasLeft: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskRadiusTopLeft) != 0,
            rtlLeft: rtlPeer?.RadiusTopLeft ?? 0f,
            rtlHasRight: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskRadiusTopRight) != 0,
            rtlRight: rtlPeer?.RadiusTopRight ?? 0f,
            "border-top-left-radius", "border-top-right-radius", "border-start-start-radius", "border-start-end-radius", allowAuto: false);

        EmitHorizontalEdgeAxis(
            common, ltrOnly, rtlOnly,
            ltrHasLeft: (m & MaskRadiusBottomLeft) != 0, ltrLeft: p.RadiusBottomLeft,
            ltrHasRight: (m & MaskRadiusBottomRight) != 0, ltrRight: p.RadiusBottomRight,
            rtlPeer is not null,
            rtlHasLeft: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskRadiusBottomLeft) != 0,
            rtlLeft: rtlPeer?.RadiusBottomLeft ?? 0f,
            rtlHasRight: rtlPeer is not null && (rtlPeer.StyleOverrideMaskBits & MaskRadiusBottomRight) != 0,
            rtlRight: rtlPeer?.RadiusBottomRight ?? 0f,
            "border-bottom-left-radius", "border-bottom-right-radius", "border-end-start-radius", "border-end-end-radius", allowAuto: false);
    }

    private static void EmitVisualEffects(StringBuilder sb, ResolvedStylePatch p, ulong m)
    {
        if ((m & MaskOpacity) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "opacity", WebCssRuleEmitter.FormatFloat(p.Opacity));
        }

        bool hasTransform = (m & (MaskTranslateX | MaskTranslateY | MaskScaleX | MaskScaleY | MaskRotation)) != 0;
        if ((m & MaskTranslateX) != 0) WebCssRuleEmitter.AppendDecl(sb, "--ravia-tx", WebCssRuleEmitter.FormatPx(p.TranslateX));
        if ((m & MaskTranslateY) != 0) WebCssRuleEmitter.AppendDecl(sb, "--ravia-ty", WebCssRuleEmitter.FormatPx(p.TranslateY));
        if ((m & MaskScaleX) != 0) WebCssRuleEmitter.AppendDecl(sb, "--ravia-sx", WebCssRuleEmitter.FormatFloat(p.ScaleX));
        if ((m & MaskScaleY) != 0) WebCssRuleEmitter.AppendDecl(sb, "--ravia-sy", WebCssRuleEmitter.FormatFloat(p.ScaleY));
        if ((m & MaskRotation) != 0)
        {
            float deg = p.RotationRadians * (180f / (float)Math.PI);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-rot", WebCssRuleEmitter.FormatFloat(deg) + "deg");
        }

        if (hasTransform)
        {
            WebCssRuleEmitter.AppendDecl(sb, "transform", WebCssRuleEmitter.ComposedTransformExpr);
        }

        if ((m & MaskTransformOrigin) != 0)
        {
            string ox = WebCssRuleEmitter.FormatFloat(p.OriginX * 100f) + "%";
            string oy = WebCssRuleEmitter.FormatFloat(p.OriginY * 100f) + "%";
            WebCssRuleEmitter.AppendDecl(sb, "transform-origin", ox + " " + oy);
        }
    }

    private static void EmitEffectsAndFx(
        StringBuilder sb,
        ResolvedStylePatch p,
        ulong m,
        CustomThemeModel customTheme,
        bool emitBgLayerVars,
        ref WebCssRequiredKeyframes keyframes,
        ref WebCssFxMediaFlags fxMedia)
    {
        bool emitComposedShadow = false;
        bool emitComposedBackdrop = false;
        bool emitComposedBgImage = false;
        ResolvedNodeEffectFlags ef = p.EffectFlags;
        ResolvedNodeFxPatch fx = p.FxPatch;
        ResolvedNodeFxPatchMask fxm = fx.Mask;

        // Outer shadow
        if ((ef & ResolvedNodeEffectFlags.ShadowCleared) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-shadow-val", "0 0 #0000");
            emitComposedShadow = true;
        }
        else if ((m & (MaskShadowOffsetX | MaskShadowOffsetY | MaskShadowBlur | MaskShadowSpread)) != 0)
        {
            string ox = WebCssRuleEmitter.FormatPx(p.ShadowOffsetX);
            string oy = WebCssRuleEmitter.FormatPx(p.ShadowOffsetY);
            string blur = WebCssRuleEmitter.FormatPx(p.ShadowBlur);
            string spread = WebCssRuleEmitter.FormatPx(p.ShadowSpread);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-shadow-val", $"{ox} {oy} {blur} {spread} var(--ravia-shadow-color, var(--ravia-shadow))");
            emitComposedShadow = true;
        }

        if ((ef & ResolvedNodeEffectFlags.ShadowColorExplicit) != 0 && (m & MaskShadowColor) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-shadow-color", WebCssRuleEmitter.FormatCssColor(p.ShadowColor, customTheme));
        }
        else if ((ef & ResolvedNodeEffectFlags.ShadowResetPrior) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-shadow-color", "var(--ravia-shadow)");
        }

        // Ring
        if ((ef & ResolvedNodeEffectFlags.RingCleared) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-val", "0 0 #0000");
            emitComposedShadow = true;
        }
        else if ((ef & ResolvedNodeEffectFlags.RingSet) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-val", $"0 0 0 {WebCssRuleEmitter.FormatPx(p.RingSpreadPx)} var(--ravia-ring-color, var(--ravia-focus-ring))");
            emitComposedShadow = true;
        }

        if ((ef & ResolvedNodeEffectFlags.RingColorExplicit) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-color", WebCssRuleEmitter.FormatCssColor(p.RingColor, customTheme));
        }
        else if ((ef & ResolvedNodeEffectFlags.RingResetPrior) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-color", "var(--ravia-focus-ring)");
        }

        // Backdrop blur / clear
        if ((ef & ResolvedNodeEffectFlags.BackdropBlurCleared) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-blur", "0px");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-sat", "1");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-contrast", "1");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-rim-val", "0 0 #0000");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-fluted", WebCssRuleEmitter.TransparentLayer);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-fallback-bg", "initial");
            WebCssRuleEmitter.AppendDecl(sb, "backdrop-filter", "none");
            WebCssRuleEmitter.AppendDecl(sb, "-webkit-backdrop-filter", "none");
            emitComposedShadow = true;
            if (emitBgLayerVars) emitComposedBgImage = true;
        }
        else if ((ef & ResolvedNodeEffectFlags.BackdropBlurSet) != 0)
        {
            if ((ef & ResolvedNodeEffectFlags.BackdropBlurResetPrior) != 0)
            {
                if ((ef & ResolvedNodeEffectFlags.BackdropBlurPxSet) == 0)
                {
                    WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-blur", "0px");
                }

                if ((ef & ResolvedNodeEffectFlags.BackdropSaturationSet) == 0)
                {
                    WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-sat", "1");
                }

                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-contrast", "1");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-rim-val", "0 0 #0000");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-fluted", WebCssRuleEmitter.TransparentLayer);
                emitComposedShadow = true;
                if (emitBgLayerVars) emitComposedBgImage = true;
            }

            if ((ef & ResolvedNodeEffectFlags.BackdropBlurPxSet) != 0)
            {
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-blur", WebCssRuleEmitter.FormatPx(p.BackdropBlurPx));
            }

            if ((ef & ResolvedNodeEffectFlags.BackdropSaturationSet) != 0)
            {
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-sat", WebCssRuleEmitter.FormatFloat(p.BackdropSaturation));
            }

            WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-fallback-bg", "var(--ravia-bg-solid, var(--ravia-material-fallback, var(--ravia-surface)))");
            emitComposedBackdrop = true;
            fxMedia |= WebCssFxMediaFlags.ReducedTransparencyGlass;
        }
        else if ((ef & ResolvedNodeEffectFlags.BackdropBlurResetPrior) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-blur", "0px");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-sat", "1");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-contrast", "1");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-rim-val", "0 0 #0000");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-fluted", WebCssRuleEmitter.TransparentLayer);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-fallback-bg", "initial");
            emitComposedShadow = true;
            if (emitBgLayerVars) emitComposedBgImage = true;
        }

        if ((ef & ResolvedNodeEffectFlags.ForegroundBlurSet) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "filter", p.ForegroundBlurPx > 0f ? $"blur({WebCssRuleEmitter.FormatPx(p.ForegroundBlurPx)})" : "none");
        }

        if ((ef & ResolvedNodeEffectFlags.GradientCleared) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-grad", WebCssRuleEmitter.TransparentLayer);
            if (emitBgLayerVars) emitComposedBgImage = true;
        }

        // M13 Backdrop Glass / Fluted Glass
        if ((fxm & ResolvedNodeFxPatchMask.ClearBackdropGlass) != 0)
        {
            if ((ef & ResolvedNodeEffectFlags.BackdropBlurPxSet) == 0)
            {
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-blur", "0px");
            }

            if ((ef & ResolvedNodeEffectFlags.BackdropSaturationSet) == 0)
            {
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-sat", "1");
            }

            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-contrast", "1");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-rim-val", "0 0 #0000");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-fluted", WebCssRuleEmitter.TransparentLayer);
            if ((ef & ResolvedNodeEffectFlags.BackdropBlurSet) == 0)
            {
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-fallback-bg", "initial");
                WebCssRuleEmitter.AppendDecl(sb, "backdrop-filter", "none");
                WebCssRuleEmitter.AppendDecl(sb, "-webkit-backdrop-filter", "none");
            }

            emitComposedShadow = true;
            if (emitBgLayerVars) emitComposedBgImage = true;
        }
        else if ((fxm & ResolvedNodeFxPatchMask.BackdropGlass) != 0)
        {
            if (string.Equals(fx.BackdropFxKind, "FlutedGlass", StringComparison.Ordinal))
            {
                float freq = ClampFloat(fx.GlassParam0 > 0f ? fx.GlassParam0 : 24f, 1f, 256f);
                float periodPx = ClampFloat(240f / freq, 4f, 24f);
                float halfPx = periodPx * 0.5f;
                string angleCss = Math.Abs(fx.GlassParam2) > 0.7f ? "0deg" : "90deg";
                float rimAlpha = ClampFloat((fx.GlassParam3 > 0f ? fx.GlassParam3 : 0.25f) * 0.8f, 0.10f, 0.45f);
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-blur", "10px");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-sat", "1.25");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-contrast", "1.02");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-rim-val", $"inset 0 1px 0 0 rgba(255, 255, 255, {WebCssRuleEmitter.FormatFloat(rimAlpha)})");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-fluted",
                    $"repeating-linear-gradient({angleCss}, rgba(255, 255, 255, 0.1) 0px, rgba(255, 255, 255, 0.02) {WebCssRuleEmitter.FormatPx(halfPx)}, rgba(0, 0, 0, 0.06) {WebCssRuleEmitter.FormatPx(periodPx)})");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-fallback-bg", "var(--ravia-bg-solid, var(--ravia-material-fallback, var(--ravia-surface)))");
                emitComposedBackdrop = true;
                emitComposedShadow = true;
                emitComposedBgImage = true;
                fxMedia |= WebCssFxMediaFlags.ReducedTransparencyGlass;
            }
            else
            {
                float bevel = fx.GlassParam0 > 0f ? fx.GlassParam0 : 14f;
                float fresnel = fx.GlassParam3 > 0f ? fx.GlassParam3 : 0.45f;
                float blurPx = ClampFloat(bevel, 8f, 32f);
                float sat = ClampFloat(1.25f + (bevel / 64f), 1.25f, 1.75f);
                float rimAlpha = ClampFloat(fresnel * 0.7f, 0.12f, 0.65f);
                float rimInner = ClampFloat(fresnel * 0.35f, 0.08f, 0.35f);
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-blur", WebCssRuleEmitter.FormatPx(blurPx));
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-sat", WebCssRuleEmitter.FormatFloat(sat));
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bd-contrast", "1.04");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-rim-val",
                    $"inset 0 1px 0 0 rgba(255, 255, 255, {WebCssRuleEmitter.FormatFloat(rimAlpha)}), inset 0 0 0 1px rgba(255, 255, 255, {WebCssRuleEmitter.FormatFloat(rimInner)})");
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-fluted", WebCssRuleEmitter.TransparentLayer);
                WebCssRuleEmitter.AppendDecl(sb, "--ravia-glass-fallback-bg", "var(--ravia-bg-solid, var(--ravia-material-fallback, var(--ravia-surface)))");
                emitComposedBackdrop = true;
                emitComposedShadow = true;
                if (emitBgLayerVars) emitComposedBgImage = true;
                fxMedia |= WebCssFxMediaFlags.ReducedTransparencyGlass;
            }
        }

        // M13 Inner Shadow
        if ((fxm & ResolvedNodeFxPatchMask.ClearInnerShadow) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-inner-shadow-val", "0 0 #0000");
            emitComposedShadow = true;
        }
        else if ((fxm & ResolvedNodeFxPatchMask.InnerShadow) != 0)
        {
            string ox = WebCssRuleEmitter.FormatPx(fx.InnerShadowOffsetX);
            string oy = WebCssRuleEmitter.FormatPx(fx.InnerShadowOffsetY);
            string blur = WebCssRuleEmitter.FormatPx(fx.InnerShadowBlur);
            string spread = WebCssRuleEmitter.FormatPx(fx.InnerShadowSpread);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-inner-shadow-val", $"inset {ox} {oy} {blur} {spread} var(--ravia-inner-shadow-color, var(--ravia-shadow))");
            emitComposedShadow = true;
        }

        if ((ef & ResolvedNodeEffectFlags.InnerShadowColorExplicit) != 0 && (fxm & ResolvedNodeFxPatchMask.InnerShadowColor) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-inner-shadow-color", WebCssRuleEmitter.FormatCssColor(fx.InnerShadowColor, customTheme));
        }
        else if ((ef & ResolvedNodeEffectFlags.InnerShadowResetPrior) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-inner-shadow-color", "var(--ravia-shadow)");
        }

        // M13 Dither / Grain / Shimmer / Ring Glow
        if ((fxm & ResolvedNodeFxPatchMask.ClearDither) != 0) WebCssRuleEmitter.AppendDecl(sb, "--ravia-dither", "0");
        else if ((fxm & ResolvedNodeFxPatchMask.Dither) != 0) WebCssRuleEmitter.AppendDecl(sb, "--ravia-dither", "1");

        if ((fxm & ResolvedNodeFxPatchMask.ClearGrain) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-grain", WebCssRuleEmitter.TransparentLayer);
            if (emitBgLayerVars) emitComposedBgImage = true;
        }
        else if ((fxm & ResolvedNodeFxPatchMask.Grain) != 0)
        {
            float intensity = ClampFloat(fx.GrainIntensity, 0f, 1f);
            float a1 = ClampFloat(intensity * 0.65f, 0.01f, 0.45f);
            float a2 = ClampFloat(intensity * 0.55f, 0.01f, 0.40f);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-grain",
                $"repeating-radial-gradient(circle at 0 0, rgba(255, 255, 255, {WebCssRuleEmitter.FormatFloat(a1)}) 0 1px, transparent 1px 2px, rgba(0, 0, 0, {WebCssRuleEmitter.FormatFloat(a2)}) 2px 3px, transparent 3px 4px)");
            emitComposedBgImage = true;
        }

        if ((fxm & ResolvedNodeFxPatchMask.ClearShimmer) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-shimmer", WebCssRuleEmitter.TransparentLayer);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-shimmer-size", "auto");
            WebCssRuleEmitter.AppendDecl(sb, "animation", "none");
            if (emitBgLayerVars) emitComposedBgImage = true;
        }
        else if ((fxm & ResolvedNodeFxPatchMask.Shimmer) != 0)
        {
            float speed = Math.Max(0.05f, fx.ShimmerSpeed > 0f ? fx.ShimmerSpeed : 1f);
            float periodSec = ClampFloat(2.0f / speed, 0.2f, 20f);
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-shimmer",
                "linear-gradient(110deg, transparent 25%, var(--ravia-shimmer-color, rgba(255, 255, 255, 0.27)) 50%, transparent 75%)");
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-bg-shimmer-size", "200% 100%");
            WebCssRuleEmitter.AppendDecl(sb, "animation", $"ravia-shimmer {WebCssRuleEmitter.FormatFloat(periodSec)}s linear infinite");
            emitComposedBgImage = true;
            keyframes |= WebCssRequiredKeyframes.Shimmer;
            fxMedia |= WebCssFxMediaFlags.ReducedMotionShimmer;
        }

        if ((ef & ResolvedNodeEffectFlags.ShimmerColorExplicit) != 0 && (fxm & ResolvedNodeFxPatchMask.ShimmerColor) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-shimmer-color", WebCssRuleEmitter.FormatCssColor(fx.ShimmerColor, customTheme));
        }
        else if ((ef & ResolvedNodeEffectFlags.ShimmerResetPrior) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-shimmer-color", "rgba(255, 255, 255, 0.27)");
        }

        if ((fxm & ResolvedNodeFxPatchMask.ClearRingGlow) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-glow-val", "0 0 #0000");
            emitComposedShadow = true;
        }
        else if ((fxm & ResolvedNodeFxPatchMask.RingGlow) != 0)
        {
            float radius = fx.RingGlowRadiusPx > 0f ? fx.RingGlowRadiusPx : 8f;
            float intensity = fx.RingGlowIntensity > 0f ? fx.RingGlowIntensity : 1f;
            float spread = Math.Max(1f, (float)Math.Round(radius * 0.25f * intensity));
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-glow-val",
                $"0 0 {WebCssRuleEmitter.FormatPx(radius)} {WebCssRuleEmitter.FormatPx(spread)} var(--ravia-ring-glow-color, var(--ravia-focus-ring))");
            emitComposedShadow = true;
        }

        if ((ef & ResolvedNodeEffectFlags.RingGlowColorExplicit) != 0 && (fxm & ResolvedNodeFxPatchMask.RingGlowColor) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-glow-color", WebCssRuleEmitter.FormatCssColor(fx.RingGlowColor, customTheme));
        }
        else if ((ef & ResolvedNodeEffectFlags.RingGlowResetPrior) != 0)
        {
            WebCssRuleEmitter.AppendDecl(sb, "--ravia-ring-glow-color", "var(--ravia-focus-ring)");
        }

        if (emitComposedBackdrop)
        {
            WebCssRuleEmitter.AppendDecl(sb, "backdrop-filter", WebCssRuleEmitter.ComposedBackdropExpr);
            WebCssRuleEmitter.AppendDecl(sb, "-webkit-backdrop-filter", WebCssRuleEmitter.ComposedBackdropExpr);
        }

        if (emitComposedShadow)
        {
            WebCssRuleEmitter.AppendDecl(sb, "box-shadow", WebCssRuleEmitter.ComposedBoxShadowExpr);
        }

        if (emitComposedBgImage)
        {
            WebCssRuleEmitter.AppendDecl(sb, "background-image", WebCssRuleEmitter.ComposedBgImageExpr);
            WebCssRuleEmitter.AppendDecl(sb, "background-size", WebCssRuleEmitter.ComposedBgSizeExpr);
            WebCssRuleEmitter.AppendDecl(sb, "background-position", WebCssRuleEmitter.ComposedBgPositionExpr);
        }
    }

    private static void AppendBorderSide(StringBuilder sb, string prefix, float widthPx)
    {
        WebCssRuleEmitter.AppendDecl(sb, prefix + "-width", WebCssRuleEmitter.FormatPx(widthPx));
        if (widthPx > 0f)
        {
            WebCssRuleEmitter.AppendDecl(sb, prefix + "-style", "solid");
        }
    }

    private static string MapOverflow(string value) => value switch
    {
        "Clip" or "Hidden" => "hidden",
        "Scroll" => "auto",
        _ => "visible",
    };

    private static bool FloatEq(float a, float b) =>
        (float.IsNaN(a) && float.IsNaN(b)) || (!float.IsNaN(a) && !float.IsNaN(b) && Math.Abs(a - b) <= 0.0001f);

    private static float ClampFloat(float value, float min, float max) =>
        value < min ? min : (value > max ? max : value);
}
