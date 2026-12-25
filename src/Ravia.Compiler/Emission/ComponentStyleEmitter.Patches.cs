using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

/// <summary>
/// Single-constructor <c>private static global::Ravia.StyleOverride</c> factory emitter covering
/// all 64 <c>StyleOverrideMask</c> bits, <c>VisualEffect</c>, <c>GradientSpec</c> clears,
/// <c>NodeEffectPatch</c>, <c>NodeLayoutPatch</c>, <c>NodeFxPatch</c>, fallback-color flags,
/// and RTL peers with zero <c>static readonly</c> style fields.
/// </summary>
internal static partial class ComponentStyleEmitter
{
    private const ulong MaskDirection = 1UL << 0, MaskJustifyContent = 1UL << 1, MaskAlignItems = 1UL << 2;
    private const ulong MaskFlexWrap = 1UL << 3, MaskPosition = 1UL << 4, MaskOverflow = 1UL << 5, MaskOverflowY = 1UL << 6;
    private const ulong MaskFontWeight = 1UL << 7, MaskWidth = 1UL << 8, MaskHeight = 1UL << 9;
    private const ulong MaskMinWidth = 1UL << 10, MaskMinHeight = 1UL << 11, MaskMaxWidth = 1UL << 12, MaskMaxHeight = 1UL << 13;
    private const ulong MaskPaddingTop = 1UL << 14, MaskPaddingRight = 1UL << 15, MaskPaddingBottom = 1UL << 16, MaskPaddingLeft = 1UL << 17;
    private const ulong MaskPaddingAll = MaskPaddingTop | MaskPaddingRight | MaskPaddingBottom | MaskPaddingLeft;
    private const ulong MaskMarginTop = 1UL << 18, MaskMarginRight = 1UL << 19, MaskMarginBottom = 1UL << 20, MaskMarginLeft = 1UL << 21;
    private const ulong MaskMarginAll = MaskMarginTop | MaskMarginRight | MaskMarginBottom | MaskMarginLeft;
    private const ulong MaskInsetTop = 1UL << 22, MaskInsetRight = 1UL << 23, MaskInsetBottom = 1UL << 24, MaskInsetLeft = 1UL << 25;
    private const ulong MaskInsetAll = MaskInsetTop | MaskInsetRight | MaskInsetBottom | MaskInsetLeft;
    private const ulong MaskFlexGrow = 1UL << 26, MaskFlexShrink = 1UL << 27, MaskFlexBasis = 1UL << 28;
    private const ulong MaskGapRow = 1UL << 29, MaskGapColumn = 1UL << 30;
    private const ulong MaskRadiusTopLeft = 1UL << 31, MaskRadiusTopRight = 1UL << 32, MaskRadiusBottomRight = 1UL << 33, MaskRadiusBottomLeft = 1UL << 34;
    private const ulong MaskRadiusAll = MaskRadiusTopLeft | MaskRadiusTopRight | MaskRadiusBottomRight | MaskRadiusBottomLeft;
    private const ulong MaskBorderWidth = 1UL << 35, MaskFontSize = 1UL << 36, MaskLineHeight = 1UL << 37;
    private const ulong MaskBackground = 1UL << 38, MaskBorderColor = 1UL << 39, MaskTextColor = 1UL << 40;
    private const ulong MaskShadowOffsetX = 1UL << 41, MaskShadowOffsetY = 1UL << 42, MaskShadowBlur = 1UL << 43, MaskShadowSpread = 1UL << 44, MaskShadowColor = 1UL << 45;
    private const ulong MaskImageFit = 1UL << 46, MaskAspectRatio = 1UL << 47, MaskTextNoWrap = 1UL << 48, MaskTextEllipsis = 1UL << 49, MaskDisplayNone = 1UL << 50;
    private const ulong MaskOpacity = 1UL << 51, MaskTranslateX = 1UL << 52, MaskTranslateY = 1UL << 53, MaskScaleX = 1UL << 54, MaskScaleY = 1UL << 55;
    private const ulong MaskTransformOrigin = 1UL << 56, MaskRotation = 1UL << 61, MaskGradient = 1UL << 62, MaskEffects = 1UL << 63;

    private const ulong VisualEffectMaskAll = MaskOpacity | MaskTranslateX | MaskTranslateY | MaskScaleX | MaskScaleY | MaskTransformOrigin | MaskRotation;
    private const ulong StyleValueBitsMask = ~(VisualEffectMaskAll | (1UL << 60) | MaskGradient | MaskEffects);

    internal static void EmitPatchFactoryMethod(StringBuilder sb, string methodName, ResolvedStylePatch p)
    {
        if (!p.HasAny)
        {
            sb.Append("    private static global::Ravia.StyleOverride ").Append(methodName)
                .AppendLine("() => global::Ravia.StyleOverride.None;");
            return;
        }

        ulong rawMask = p.StyleOverrideMaskBits;
        bool hasStyleValues = (rawMask & StyleValueBitsMask) != 0UL;
        bool hasVisualEffect = (rawMask & VisualEffectMaskAll) != 0UL;
        bool gradientCleared = (p.EffectFlags & ResolvedNodeEffectFlags.GradientCleared) != 0;
        bool hasEffects = TryFormatNodeEffectPatch(p, out string effectsExpr);
        bool hasLayout = TryFormatNodeLayoutPatch(p, out string layoutExpr);
        bool hasFx = TryFormatNodeFxPatch(p, out string fxExpr);
        bool shadowFallback = (p.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared) == 0 &&
                              (rawMask & MaskShadowColor) != 0UL &&
                              (p.EffectFlags & (ResolvedNodeEffectFlags.ShadowColorExplicit | ResolvedNodeEffectFlags.ShadowResetPrior)) == 0;

        sb.Append("    private static global::Ravia.StyleOverride ").Append(methodName)
            .AppendLine("() => new global::Ravia.StyleOverride(");

        // 1. Style values
        if (hasStyleValues)
        {
            sb.AppendLine("        global::Ravia.Style.Default with");
            sb.AppendLine("        {");
            EmitStyleValueAssignments(sb, p, rawMask);
            sb.Append("        }, (global::Ravia.StyleOverrideMask)0x")
                .Append(rawMask.ToString("X", CultureInfo.InvariantCulture))
                .Append("UL");
        }
        else
        {
            sb.Append("        global::Ravia.Style.Default, (global::Ravia.StyleOverrideMask)0x")
                .Append(rawMask.ToString("X", CultureInfo.InvariantCulture))
                .Append("UL");
        }

        // 2. Optional tail channels (single 9-arg public StyleOverride ctor)
        if (hasVisualEffect || gradientCleared || hasEffects || hasLayout || hasFx)
        {
            sb.AppendLine(",");
            sb.Append("        ");
            if (hasVisualEffect)
            {
                sb.Append("new global::Ravia.VisualEffect(")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskTranslateX) != 0 ? p.TranslateX : 0f)).Append(", ")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskTranslateY) != 0 ? p.TranslateY : 0f)).Append(", ")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskScaleX) != 0 ? p.ScaleX : 1f)).Append(", ")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskScaleY) != 0 ? p.ScaleY : 1f)).Append(", ")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskOpacity) != 0 ? p.Opacity : 1f)).Append(", ")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskRotation) != 0 ? p.RotationRadians : 0f)).Append(", ")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskTransformOrigin) != 0 ? p.OriginX : 0.5f)).Append(", ")
                    .Append(StyleCodeEmitter.FormatFloat((rawMask & MaskTransformOrigin) != 0 ? p.OriginY : 0.5f)).Append(')');
            }
            else
            {
                sb.Append("default(global::Ravia.VisualEffect)");
            }

            if (gradientCleared || hasEffects || hasLayout || hasFx)
            {
                sb.AppendLine(",");
                sb.AppendLine("        default(global::Ravia.NodeExtPatch),");
                sb.Append("        global::Ravia.GradientSpec.None, ")
                    .Append(gradientCleared ? "true" : "false");

                if (hasEffects)
                {
                    sb.AppendLine(",");
                    sb.Append("        effects: ").Append(effectsExpr);
                }

                if (hasLayout)
                {
                    sb.AppendLine(",");
                    sb.Append("        layoutPatch: ").Append(layoutExpr);
                }

                if (hasFx)
                {
                    sb.AppendLine(",");
                    sb.Append("        fxPatch: ").Append(fxExpr);
                }
            }
        }

        sb.Append(shadowFallback ? ").WithShadowColorFallback(true);" : ");").AppendLine();
    }

    private static void EmitStyleValueAssignments(StringBuilder sb, ResolvedStylePatch p, ulong m)
    {
        if ((m & MaskDirection) != 0 && p.Direction is not null)
        {
            sb.Append("            Direction = global::Ravia.FlexDirection.").Append(p.Direction).AppendLine(",");
        }

        if ((m & MaskJustifyContent) != 0 && p.JustifyContent is not null)
        {
            sb.Append("            JustifyContent = global::Ravia.JustifyContent.").Append(p.JustifyContent).AppendLine(",");
        }

        if ((m & MaskAlignItems) != 0 && p.AlignItems is not null)
        {
            sb.Append("            AlignItems = global::Ravia.AlignItems.").Append(p.AlignItems).AppendLine(",");
        }

        if ((m & MaskFlexWrap) != 0 && p.FlexWrap is not null)
        {
            sb.Append("            FlexWrap = global::Ravia.FlexWrap.").Append(p.FlexWrap).AppendLine(",");
        }

        if ((m & MaskPosition) != 0 && p.Position is not null)
        {
            sb.Append("            Position = global::Ravia.PositionMode.").Append(p.Position).AppendLine(",");
        }

        if ((m & MaskOverflow) != 0 && p.Overflow is not null)
        {
            sb.Append("            Overflow = global::Ravia.OverflowMode.").Append(p.Overflow).AppendLine(",");
        }

        if ((m & MaskOverflowY) != 0 && p.OverflowY is not null)
        {
            sb.Append("            OverflowY = global::Ravia.OverflowAxis.").Append(p.OverflowY).AppendLine(",");
        }

        if ((m & MaskFontWeight) != 0)
        {
            sb.Append("            FontWeight = ").Append(p.FontWeight.ToString(CultureInfo.InvariantCulture)).AppendLine(",");
        }

        if ((m & MaskWidth) != 0) EmitDim(sb, "Width", p.Width);
        if ((m & MaskHeight) != 0) EmitDim(sb, "Height", p.Height);
        if ((m & MaskMinWidth) != 0) EmitDim(sb, "MinWidth", p.MinWidth);
        if ((m & MaskMinHeight) != 0) EmitDim(sb, "MinHeight", p.MinHeight);
        if ((m & MaskMaxWidth) != 0) EmitDim(sb, "MaxWidth", p.MaxWidth);
        if ((m & MaskMaxHeight) != 0) EmitDim(sb, "MaxHeight", p.MaxHeight);

        if ((m & MaskPaddingAll) != 0)
        {
            sb.Append("            Padding = new global::Ravia.Edges(")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskPaddingTop) != 0 ? p.PaddingTop : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskPaddingRight) != 0 ? p.PaddingRight : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskPaddingBottom) != 0 ? p.PaddingBottom : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskPaddingLeft) != 0 ? p.PaddingLeft : 0f)).AppendLine("),");
        }

        if ((m & MaskMarginAll) != 0)
        {
            sb.Append("            Margin = new global::Ravia.Edges(")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskMarginTop) != 0 ? p.MarginTop : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskMarginRight) != 0 ? p.MarginRight : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskMarginBottom) != 0 ? p.MarginBottom : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskMarginLeft) != 0 ? p.MarginLeft : 0f)).AppendLine("),");
        }

        if ((m & MaskInsetAll) != 0)
        {
            sb.Append("            Inset = new global::Ravia.Edges(")
                .Append((m & MaskInsetTop) != 0 ? StyleCodeEmitter.FormatFloat(p.InsetTop) : "float.NaN").Append(", ")
                .Append((m & MaskInsetRight) != 0 ? StyleCodeEmitter.FormatFloat(p.InsetRight) : "float.NaN").Append(", ")
                .Append((m & MaskInsetBottom) != 0 ? StyleCodeEmitter.FormatFloat(p.InsetBottom) : "float.NaN").Append(", ")
                .Append((m & MaskInsetLeft) != 0 ? StyleCodeEmitter.FormatFloat(p.InsetLeft) : "float.NaN").AppendLine("),");
        }

        if ((m & MaskFlexGrow) != 0)
        {
            sb.Append("            FlexGrow = ").Append(StyleCodeEmitter.FormatFloat(p.FlexGrow)).AppendLine(",");
        }

        if ((m & MaskFlexShrink) != 0)
        {
            sb.Append("            FlexShrink = ").Append(StyleCodeEmitter.FormatFloat(p.FlexShrink)).AppendLine(",");
        }

        if ((m & MaskFlexBasis) != 0) EmitDim(sb, "FlexBasis", p.FlexBasis);

        if ((m & MaskGapRow) != 0)
        {
            sb.Append("            GapRow = ").Append(StyleCodeEmitter.FormatFloat(p.GapRow)).AppendLine(",");
        }

        if ((m & MaskGapColumn) != 0)
        {
            sb.Append("            GapColumn = ").Append(StyleCodeEmitter.FormatFloat(p.GapColumn)).AppendLine(",");
        }

        if ((m & MaskRadiusAll) != 0)
        {
            sb.Append("            BorderRadius = new global::Ravia.Corners(")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskRadiusTopLeft) != 0 ? p.RadiusTopLeft : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskRadiusTopRight) != 0 ? p.RadiusTopRight : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskRadiusBottomRight) != 0 ? p.RadiusBottomRight : 0f)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat((m & MaskRadiusBottomLeft) != 0 ? p.RadiusBottomLeft : 0f)).AppendLine("),");
        }

        if ((m & MaskBorderWidth) != 0)
        {
            sb.Append("            BorderWidth = ").Append(StyleCodeEmitter.FormatFloat(p.BorderWidth)).AppendLine(",");
        }

        if ((m & MaskFontSize) != 0)
        {
            sb.Append("            FontSize = ").Append(StyleCodeEmitter.FormatFloat(p.FontSize)).AppendLine(",");
        }

        if ((m & MaskLineHeight) != 0)
        {
            sb.Append("            LineHeight = ").Append(StyleCodeEmitter.FormatFloat(p.LineHeight)).AppendLine(",");
        }

        if ((m & MaskBackground) != 0)
        {
            sb.Append("            Background = ").Append(StyleCodeEmitter.FormatColorToken(p.Background)).AppendLine(",");
        }

        if ((m & MaskBorderColor) != 0)
        {
            sb.Append("            BorderColor = ").Append(StyleCodeEmitter.FormatColorToken(p.BorderColor)).AppendLine(",");
        }

        if ((m & MaskTextColor) != 0)
        {
            sb.Append("            TextColor = ").Append(StyleCodeEmitter.FormatColorToken(p.TextColor)).AppendLine(",");
        }

        if ((p.EffectFlags & ResolvedNodeEffectFlags.ShadowCleared) != 0)
        {
            sb.AppendLine("            ShadowOffsetX = 0f,");
            sb.AppendLine("            ShadowOffsetY = 0f,");
            sb.AppendLine("            ShadowBlur = 0f,");
            sb.AppendLine("            ShadowSpread = 0f,");
            string clearedCol = (p.EffectFlags & ResolvedNodeEffectFlags.ShadowColorExplicit) != 0
                ? StyleCodeEmitter.FormatColorToken(p.ShadowColor)
                : "global::Ravia.ColorToken.Transparent";
            sb.Append("            ShadowColor = ").Append(clearedCol).AppendLine(",");
        }
        else
        {
            if ((m & MaskShadowOffsetX) != 0) sb.Append("            ShadowOffsetX = ").Append(StyleCodeEmitter.FormatFloat(p.ShadowOffsetX)).AppendLine(",");
            if ((m & MaskShadowOffsetY) != 0) sb.Append("            ShadowOffsetY = ").Append(StyleCodeEmitter.FormatFloat(p.ShadowOffsetY)).AppendLine(",");
            if ((m & MaskShadowBlur) != 0) sb.Append("            ShadowBlur = ").Append(StyleCodeEmitter.FormatFloat(p.ShadowBlur)).AppendLine(",");
            if ((m & MaskShadowSpread) != 0) sb.Append("            ShadowSpread = ").Append(StyleCodeEmitter.FormatFloat(p.ShadowSpread)).AppendLine(",");
            if ((m & MaskShadowColor) != 0) sb.Append("            ShadowColor = ").Append(StyleCodeEmitter.FormatColorToken(p.ShadowColor)).AppendLine(",");
        }

        var flagParts = new List<string>(5);
        if ((m & MaskImageFit) != 0 && p.ImageFit is not null)
        {
            flagParts.Add("((uint)global::Ravia.ImageFit." + p.ImageFit + " << 6)");
        }

        if ((m & MaskAspectRatio) != 0 && p.AspectRatio is not null)
        {
            flagParts.Add("((uint)global::Ravia.AspectRatioPreset." + p.AspectRatio + " << 13)");
        }

        if ((m & MaskTextNoWrap) != 0 && p.TextNoWrap)
        {
            flagParts.Add("(uint)global::Ravia.StyleFlags.TextNoWrap");
        }

        if ((m & MaskTextEllipsis) != 0 && p.TextEllipsis)
        {
            flagParts.Add("(uint)global::Ravia.StyleFlags.TextEllipsis");
        }

        if ((m & MaskDisplayNone) != 0 && p.DisplayNone)
        {
            flagParts.Add("(uint)global::Ravia.StyleFlags.DisplayNone");
        }

        if (flagParts.Count > 0)
        {
            sb.Append("            Flags = (global::Ravia.StyleFlags)(").Append(string.Join(" | ", flagParts)).AppendLine("),");
        }
    }

    private static void EmitDim(StringBuilder sb, string propName, TailwindDimension d)
    {
        sb.Append("            ").Append(propName).Append(" = ");
        switch (d.Kind)
        {
            case TailwindDimensionKind.Auto:
                sb.AppendLine("global::Ravia.Dimension.Auto,");
                break;
            case TailwindDimensionKind.Pixels:
                sb.Append("global::Ravia.Dimension.Px(").Append(StyleCodeEmitter.FormatFloat(d.Value)).AppendLine("),");
                break;
            case TailwindDimensionKind.Percent:
                sb.Append("global::Ravia.Dimension.Percent(").Append(StyleCodeEmitter.FormatFloat(d.Value)).AppendLine("),");
                break;
        }
    }

    private static bool TryFormatNodeEffectPatch(ResolvedStylePatch p, out string expr)
    {
        expr = "default(global::Ravia.NodeEffectPatch)";
        ResolvedNodeEffectFlags ef = p.EffectFlags;
        var maskParts = new List<string>(6);
        float bdBlurPx = 0f;
        float bdSatVal = 1f;
        float fgBlurPx = 0f;
        string ringExpr = "default(global::Ravia.ExtraShadow)";

        if ((ef & (ResolvedNodeEffectFlags.ShadowCleared | ResolvedNodeEffectFlags.ShadowResetPrior)) != 0)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.ClearExtraShadows");
        }

        if ((ef & ResolvedNodeEffectFlags.RingCleared) != 0)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.RingShadow");
            string rc = "default(global::Ravia.ColorToken)";
            if ((ef & ResolvedNodeEffectFlags.RingColorSet) != 0)
            {
                maskParts.Add((ef & ResolvedNodeEffectFlags.RingColorExplicit) != 0
                    ? "global::Ravia.NodeEffectPatchMask.RingColor"
                    : "global::Ravia.NodeEffectPatchMask.RingColorFallback");
                rc = StyleCodeEmitter.FormatColorToken(p.RingColor);
            }

            ringExpr = $"new global::Ravia.ExtraShadow(0f, 0f, 0f, 0f, {rc})";
        }
        else if ((ef & ResolvedNodeEffectFlags.RingSet) != 0)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.RingShadow");
            string rc = "default(global::Ravia.ColorToken)";
            if ((ef & ResolvedNodeEffectFlags.RingColorSet) != 0)
            {
                maskParts.Add((ef & (ResolvedNodeEffectFlags.RingColorExplicit | ResolvedNodeEffectFlags.RingResetPrior)) != 0
                    ? "global::Ravia.NodeEffectPatchMask.RingColor"
                    : "global::Ravia.NodeEffectPatchMask.RingColorFallback");
                rc = StyleCodeEmitter.FormatColorToken(p.RingColor);
            }

            ringExpr = $"new global::Ravia.ExtraShadow(0f, 0f, 0f, {StyleCodeEmitter.FormatFloat(p.RingSpreadPx)}, {rc})";
        }
        else if ((ef & ResolvedNodeEffectFlags.RingColorSet) != 0)
        {
            maskParts.Add("global::Ravia.NodeEffectPatchMask.RingColor");
            ringExpr = $"new global::Ravia.ExtraShadow(0f, 0f, 0f, 0f, {StyleCodeEmitter.FormatColorToken(p.RingColor)})";
        }

        bool bdClear = (ef & (ResolvedNodeEffectFlags.BackdropBlurCleared | ResolvedNodeEffectFlags.BackdropBlurResetPrior)) != 0;
        bool bdBlur = (ef & ResolvedNodeEffectFlags.BackdropBlurCleared) == 0 && (ef & ResolvedNodeEffectFlags.BackdropBlurPxSet) != 0;
        bool bdSat = (ef & ResolvedNodeEffectFlags.BackdropBlurCleared) == 0 && (ef & ResolvedNodeEffectFlags.BackdropSaturationSet) != 0;
        if (bdClear) maskParts.Add("global::Ravia.NodeEffectPatchMask.ClearBackdrop");
        if (bdBlur) { maskParts.Add("global::Ravia.NodeEffectPatchMask.BackdropBlur"); bdBlurPx = p.BackdropBlurPx; }
        if (bdSat) { maskParts.Add("global::Ravia.NodeEffectPatchMask.BackdropSaturation"); bdSatVal = p.BackdropSaturation; }

        if ((ef & ResolvedNodeEffectFlags.ForegroundBlurSet) != 0)
        {
            if (p.ForegroundBlurPx <= 0f)
            {
                maskParts.Add("global::Ravia.NodeEffectPatchMask.ClearForegroundBlur");
            }
            else
            {
                maskParts.Add("global::Ravia.NodeEffectPatchMask.ForegroundBlur");
                fgBlurPx = p.ForegroundBlurPx;
            }
        }

        if (maskParts.Count == 0) return false;

        var sb = new StringBuilder(160);
        sb.Append("new global::Ravia.NodeEffectPatch(").Append(string.Join(" | ", maskParts));
        if (bdBlur) sb.Append(", backdropBlurPx: ").Append(StyleCodeEmitter.FormatFloat(bdBlurPx));
        if (bdSat) sb.Append(", backdropSaturation: ").Append(StyleCodeEmitter.FormatFloat(bdSatVal));
        if (fgBlurPx > 0f) sb.Append(", foregroundBlurPx: ").Append(StyleCodeEmitter.FormatFloat(fgBlurPx));
        if ((ef & (ResolvedNodeEffectFlags.RingCleared | ResolvedNodeEffectFlags.RingSet | ResolvedNodeEffectFlags.RingColorSet)) != 0)
        {
            sb.Append(", ringShadow: ").Append(ringExpr);
        }

        sb.Append(')');
        expr = sb.ToString();
        return true;
    }

    private static bool TryFormatNodeLayoutPatch(ResolvedStylePatch p, out string expr)
    {
        ResolvedNodeLayoutPatch lp = p.LayoutPatch;
        if (lp.Mask == ResolvedNodeLayoutPatchMask.None)
        {
            expr = "default(global::Ravia.NodeLayoutPatch)";
            return false;
        }

        var sb = new StringBuilder(128);
        sb.Append("new global::Ravia.NodeLayoutPatch { Mask = (global::Ravia.NodeLayoutPatchMask)0x")
            .Append(((uint)lp.Mask).ToString("X", CultureInfo.InvariantCulture))
            .Append('u');

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.TextDirection) != 0 && lp.TextDirection is not null)
        {
            sb.Append(", Direction = global::Ravia.TextDirection.").Append(lp.TextDirection);
        }

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.TextAlignPhysical) != 0 && lp.TextAlignPhysical)
        {
            sb.Append(", Flags = 1");
        }

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.BorderTop) != 0)
        {
            sb.Append(", BorderTopPx16 = ").Append(StyleCodeEmitter.EncodePx16(lp.BorderTopPx).ToString(CultureInfo.InvariantCulture));
        }

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.BorderRight) != 0)
        {
            sb.Append(", BorderRightPx16 = ").Append(StyleCodeEmitter.EncodePx16(lp.BorderRightPx).ToString(CultureInfo.InvariantCulture));
        }

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.BorderBottom) != 0)
        {
            sb.Append(", BorderBottomPx16 = ").Append(StyleCodeEmitter.EncodePx16(lp.BorderBottomPx).ToString(CultureInfo.InvariantCulture));
        }

        if ((lp.Mask & ResolvedNodeLayoutPatchMask.BorderLeft) != 0)
        {
            sb.Append(", BorderLeftPx16 = ").Append(StyleCodeEmitter.EncodePx16(lp.BorderLeftPx).ToString(CultureInfo.InvariantCulture));
        }

        sb.Append(" }");
        expr = sb.ToString();
        return true;
    }

    private static bool TryFormatNodeFxPatch(ResolvedStylePatch p, out string expr)
    {
        ResolvedNodeFxPatch fx = p.FxPatch;
        if (fx.Mask == ResolvedNodeFxPatchMask.None)
        {
            expr = "default(global::Ravia.NodeFxPatch)";
            return false;
        }

        ResolvedNodeEffectFlags ef = p.EffectFlags;
        var maskParts = new List<string>(8);
        bool hasGlass = (fx.Mask & ResolvedNodeFxPatchMask.BackdropGlass) != 0;
        bool hasInner = (fx.Mask & (ResolvedNodeFxPatchMask.InnerShadow | ResolvedNodeFxPatchMask.InnerShadowColor)) != 0;
        bool hasGrain = (fx.Mask & ResolvedNodeFxPatchMask.Grain) != 0;
        bool hasShimmer = (fx.Mask & (ResolvedNodeFxPatchMask.Shimmer | ResolvedNodeFxPatchMask.ShimmerColor)) != 0;
        bool hasRingGlow = (fx.Mask & (ResolvedNodeFxPatchMask.RingGlow | ResolvedNodeFxPatchMask.RingGlowColor)) != 0;

        if ((fx.Mask & ResolvedNodeFxPatchMask.ClearBackdropGlass) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.ClearBackdropGlass");
        if (hasGlass) maskParts.Add("global::Ravia.NodeFxPatchMask.BackdropGlass");

        if ((fx.Mask & ResolvedNodeFxPatchMask.ClearInnerShadow) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.ClearInnerShadow");
        if ((fx.Mask & ResolvedNodeFxPatchMask.InnerShadow) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.InnerShadow");
        if ((fx.Mask & ResolvedNodeFxPatchMask.InnerShadowColor) != 0)
        {
            maskParts.Add((ef & (ResolvedNodeEffectFlags.InnerShadowColorExplicit | ResolvedNodeEffectFlags.InnerShadowResetPrior)) != 0
                ? "global::Ravia.NodeFxPatchMask.InnerShadowColor"
                : "global::Ravia.NodeFxPatchMask.InnerShadowColorFallback");
        }

        if ((fx.Mask & ResolvedNodeFxPatchMask.ClearDither) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.ClearDither");
        else if ((fx.Mask & ResolvedNodeFxPatchMask.Dither) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.Dither");

        if ((fx.Mask & ResolvedNodeFxPatchMask.ClearGrain) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.ClearGrain");
        else if (hasGrain) maskParts.Add("global::Ravia.NodeFxPatchMask.Grain");

        if ((fx.Mask & ResolvedNodeFxPatchMask.ClearShimmer) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.ClearShimmer");
        if ((fx.Mask & ResolvedNodeFxPatchMask.Shimmer) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.Shimmer");
        if ((fx.Mask & ResolvedNodeFxPatchMask.ShimmerColor) != 0)
        {
            maskParts.Add((ef & (ResolvedNodeEffectFlags.ShimmerColorExplicit | ResolvedNodeEffectFlags.ShimmerResetPrior)) != 0
                ? "global::Ravia.NodeFxPatchMask.ShimmerColor"
                : "global::Ravia.NodeFxPatchMask.ShimmerColorFallback");
        }

        if ((fx.Mask & ResolvedNodeFxPatchMask.ClearRingGlow) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.ClearRingGlow");
        if ((fx.Mask & ResolvedNodeFxPatchMask.RingGlow) != 0) maskParts.Add("global::Ravia.NodeFxPatchMask.RingGlow");
        if ((fx.Mask & ResolvedNodeFxPatchMask.RingGlowColor) != 0)
        {
            maskParts.Add((ef & (ResolvedNodeEffectFlags.RingGlowColorExplicit | ResolvedNodeEffectFlags.RingGlowResetPrior)) != 0
                ? "global::Ravia.NodeFxPatchMask.RingGlowColor"
                : "global::Ravia.NodeFxPatchMask.RingGlowColorFallback");
        }

        var sb = new StringBuilder(224);
        sb.Append("new global::Ravia.NodeFxPatch(").Append(string.Join(" | ", maskParts));

        if (hasGlass)
        {
            string kind = fx.BackdropFxKind ?? "LiquidGlass";
            sb.Append(", backdropFxKind: global::Ravia.GpuFxKind.").Append(kind)
                .Append(", backdropFxFlags: (global::Ravia.GpuFxFlags)0x").Append(fx.BackdropFxFlags.ToString("X", CultureInfo.InvariantCulture))
                .Append(", glassParam0: ").Append(StyleCodeEmitter.FormatFloat(fx.GlassParam0))
                .Append(", glassParam1: ").Append(StyleCodeEmitter.FormatFloat(fx.GlassParam1))
                .Append(", glassParam2: ").Append(StyleCodeEmitter.FormatFloat(fx.GlassParam2))
                .Append(", glassParam3: ").Append(StyleCodeEmitter.FormatFloat(fx.GlassParam3));
        }

        if (hasInner)
        {
            sb.Append(", innerShadow: new global::Ravia.InnerShadow(")
                .Append(StyleCodeEmitter.FormatFloat(fx.InnerShadowOffsetX)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat(fx.InnerShadowOffsetY)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat(fx.InnerShadowBlur)).Append(", ")
                .Append(StyleCodeEmitter.FormatFloat(fx.InnerShadowSpread)).Append(", ")
                .Append(StyleCodeEmitter.FormatColorToken(fx.InnerShadowColor)).Append(')');
        }

        if (hasGrain)
        {
            sb.Append(", grainIntensity: ").Append(StyleCodeEmitter.FormatFloat(fx.GrainIntensity));
        }

        if (hasShimmer)
        {
            sb.Append(", shimmerSpeed: ").Append(StyleCodeEmitter.FormatFloat(fx.ShimmerSpeed))
                .Append(", shimmerAngleRad: ").Append(StyleCodeEmitter.FormatFloat(fx.ShimmerAngleRad))
                .Append(", shimmerColor: ").Append(StyleCodeEmitter.FormatColorToken(fx.ShimmerColor));
        }

        if (hasRingGlow)
        {
            sb.Append(", ringGlowRadiusPx: ").Append(StyleCodeEmitter.FormatFloat(fx.RingGlowRadiusPx))
                .Append(", ringGlowIntensity: ").Append(StyleCodeEmitter.FormatFloat(fx.RingGlowIntensity))
                .Append(", ringGlowColor: ").Append(StyleCodeEmitter.FormatColorToken(fx.RingGlowColor));
        }

        sb.Append(')');
        expr = sb.ToString();
        return true;
    }
}
