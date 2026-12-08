using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static partial class StyleCodeEmitter
{
    public static void EmitBaseStyleMethod(
        StringBuilder sb,
        string methodName,
        StyleDelta delta,
        bool isButton)
    {
        string baseExpr = isButton
            ? "global::Ravia.FrameBuilder.ButtonDefaultStyle"
            : "global::Ravia.Style.Default";
        string paramList = delta.HasAnySafePadding ? "in global::Ravia.SafeAreaInsets safe" : string.Empty;

        if (!delta.HasAnyStyleChanges)
        {
            sb.Append("    private static global::Ravia.Style ").Append(methodName).Append('(').Append(paramList).Append(") => ").Append(baseExpr).AppendLine(";");
            return;
        }

        sb.Append("    private static global::Ravia.Style ").Append(methodName).Append('(').Append(paramList).Append(") => ").Append(baseExpr).AppendLine(" with");
        sb.AppendLine("    {");
        EmitDeltaProperties(sb, delta, isVariantDelta: false);
        sb.AppendLine("    };");
    }

    public static void EmitStyleOverrideMethod(
        StringBuilder sb,
        string methodName,
        StyleDelta delta)
    {
        string paramList = delta.HasAnySafePadding ? "in global::Ravia.SafeAreaInsets safe" : string.Empty;
        ulong mask = ComputeStyleOverrideMask(delta);
        if (mask == 0UL)
        {
            sb.Append("    private static global::Ravia.StyleOverride ").Append(methodName).Append('(').Append(paramList).AppendLine(") => global::Ravia.StyleOverride.None;");
            return;
        }

        sb.Append("    private static global::Ravia.StyleOverride ").Append(methodName).Append('(').Append(paramList)
            .AppendLine(") => new global::Ravia.StyleOverride(");
        if (delta.HasAnyStyleChanges)
        {
            sb.AppendLine("        global::Ravia.Style.Default with");
            sb.AppendLine("        {");
            EmitDeltaProperties(sb, delta, isVariantDelta: false);
            sb.Append("        }, (global::Ravia.StyleOverrideMask)0x")
                .Append(mask.ToString("X", CultureInfo.InvariantCulture))
                .Append("UL");
        }
        else
        {
            sb.Append("        global::Ravia.Style.Default, (global::Ravia.StyleOverrideMask)0x")
                .Append(mask.ToString("X", CultureInfo.InvariantCulture))
                .Append("UL");
        }

        bool hasNodeExtOrCustomAr = delta.HasAnyNodeExt || delta.CustomAspectRatio.HasValue || delta.CustomAspectRatioCleared;
        string effectsExpr = string.Empty;
        bool hasEffects = delta.HasAnyNodeEffects && TryFormatStaticNodeEffectPatchExpr(delta, out effectsExpr);
        if (delta.HasAnyVisualEffect || hasNodeExtOrCustomAr || delta.HasAnyGradient || hasEffects)
        {
            sb.AppendLine(",");
            sb.Append("        new global::Ravia.VisualEffect(")
                .Append(FormatFloat(delta.TranslateX ?? 0f)).Append(", ")
                .Append(FormatFloat(delta.TranslateY ?? 0f)).Append(", ")
                .Append(FormatFloat(delta.ScaleX ?? 1f)).Append(", ")
                .Append(FormatFloat(delta.ScaleY ?? 1f)).Append(", ")
                .Append(FormatFloat(delta.Opacity ?? 1f)).Append(", ")
                .Append(FormatFloat(delta.RotationRadians ?? 0f)).Append(", ")
                .Append(FormatFloat(delta.OriginX ?? 0.5f)).Append(", ")
                .Append(FormatFloat(delta.OriginY ?? 0.5f)).Append(')');
            if (hasNodeExtOrCustomAr || delta.HasAnyGradient || hasEffects)
            {
                sb.AppendLine(",");
                sb.Append("        ");
                if (hasNodeExtOrCustomAr)
                {
                    AppendNodeExtPatchExpr(sb, delta);
                }
                else
                {
                    sb.Append("default(global::Ravia.NodeExtPatch)");
                }

                if (delta.HasAnyGradient || hasEffects)
                {
                    sb.AppendLine(",");
                    sb.Append("        ");
                    string gradExpr = string.Empty;
                    bool hasGrad = delta.HasAnyGradient && TryFormatGradientSpecExpr(delta, out gradExpr);
                    sb.Append(hasGrad ? gradExpr : "global::Ravia.GradientSpec.None");
                    sb.Append(", ").Append(delta.HasAnyGradient && delta.GradientCleared ? "true" : "false");
                    if (hasEffects)
                    {
                        sb.AppendLine(",");
                        sb.Append("        ").Append(effectsExpr);
                    }
                }

                sb.AppendLine(");");
            }
            else
            {
                sb.AppendLine(");");
            }
        }
        else
        {
            sb.AppendLine(");");
        }
    }

    public static void EmitVisualEffectDeltaMethod(
        StringBuilder sb,
        string methodName,
        StyleDelta delta)
    {
        if (!delta.HasAnyVisualEffect)
        {
            sb.Append("    private static global::Ravia.VisualEffect ").Append(methodName)
                .AppendLine("(in global::Ravia.VisualEffect fx) => fx;");
            return;
        }

        sb.Append("    private static global::Ravia.VisualEffect ").Append(methodName)
            .AppendLine("(in global::Ravia.VisualEffect fx) => fx with");
        sb.AppendLine("    {");
        if (delta.TranslateX.HasValue)
        {
            sb.Append("        TranslateX = ").Append(FormatFloat(delta.TranslateX.Value)).AppendLine(",");
        }

        if (delta.TranslateY.HasValue)
        {
            sb.Append("        TranslateY = ").Append(FormatFloat(delta.TranslateY.Value)).AppendLine(",");
        }

        if (delta.ScaleX.HasValue)
        {
            sb.Append("        ScaleX = ").Append(FormatFloat(delta.ScaleX.Value)).AppendLine(",");
        }

        if (delta.ScaleY.HasValue)
        {
            sb.Append("        ScaleY = ").Append(FormatFloat(delta.ScaleY.Value)).AppendLine(",");
        }

        if (delta.Opacity.HasValue)
        {
            sb.Append("        Opacity = ").Append(FormatFloat(delta.Opacity.Value)).AppendLine(",");
        }

        if (delta.RotationRadians.HasValue)
        {
            sb.Append("        RotationRadians = ").Append(FormatFloat(delta.RotationRadians.Value)).AppendLine(",");
        }

        if (delta.OriginX.HasValue)
        {
            sb.Append("        OriginX = ").Append(FormatFloat(delta.OriginX.Value)).AppendLine(",");
        }

        if (delta.OriginY.HasValue)
        {
            sb.Append("        OriginY = ").Append(FormatFloat(delta.OriginY.Value)).AppendLine(",");
        }

        sb.AppendLine("    };");
    }

    private static ulong ComputeStyleOverrideMask(StyleDelta d)
    {
        ulong mask = 0UL;
        if (d.Direction is not null) mask |= 1UL << 0;
        if (d.JustifyContent is not null) mask |= 1UL << 1;
        if (d.AlignItems is not null) mask |= 1UL << 2;
        if (d.FlexWrap is not null) mask |= 1UL << 3;
        if (d.Position is not null) mask |= 1UL << 4;
        if (d.Overflow is not null) mask |= 1UL << 5;
        if (d.OverflowY is not null) mask |= 1UL << 6;
        if (d.FontWeight.HasValue) mask |= 1UL << 7;
        if (d.Width.HasValue) mask |= 1UL << 8;
        if (d.Height.HasValue) mask |= 1UL << 9;
        if (d.MinWidth.HasValue) mask |= 1UL << 10;
        if (d.MinHeight.HasValue) mask |= 1UL << 11;
        if (d.MaxWidth.HasValue) mask |= 1UL << 12;
        if (d.MaxHeight.HasValue) mask |= 1UL << 13;
        if (d.PaddingTop.HasValue || d.SafePaddingTop) mask |= 1UL << 14;
        if (d.PaddingRight.HasValue || d.SafePaddingRight) mask |= 1UL << 15;
        if (d.PaddingBottom.HasValue || d.SafePaddingBottomMode != SafeBottomMode.None) mask |= 1UL << 16;
        if (d.PaddingLeft.HasValue || d.SafePaddingLeft) mask |= 1UL << 17;
        if (d.MarginTop.HasValue) mask |= 1UL << 18;
        if (d.MarginRight.HasValue) mask |= 1UL << 19;
        if (d.MarginBottom.HasValue) mask |= 1UL << 20;
        if (d.MarginLeft.HasValue) mask |= 1UL << 21;
        if (d.InsetTop.HasValue) mask |= 1UL << 22;
        if (d.InsetRight.HasValue) mask |= 1UL << 23;
        if (d.InsetBottom.HasValue) mask |= 1UL << 24;
        if (d.InsetLeft.HasValue) mask |= 1UL << 25;
        if (d.FlexGrow.HasValue) mask |= 1UL << 26;
        if (d.FlexShrink.HasValue) mask |= 1UL << 27;
        if (d.FlexBasis.HasValue) mask |= 1UL << 28;
        if (d.GapRow.HasValue) mask |= 1UL << 29;
        if (d.GapColumn.HasValue) mask |= 1UL << 30;
        if (d.RadiusTopLeft.HasValue) mask |= 1UL << 31;
        if (d.RadiusTopRight.HasValue) mask |= 1UL << 32;
        if (d.RadiusBottomRight.HasValue) mask |= 1UL << 33;
        if (d.RadiusBottomLeft.HasValue) mask |= 1UL << 34;
        if (d.BorderWidth.HasValue) mask |= 1UL << 35;
        if (d.FontSize.HasValue) mask |= 1UL << 36;
        if (d.LineHeight.HasValue) mask |= 1UL << 37;
        if (d.Background.HasValue) mask |= 1UL << 38;
        if (d.BorderColor.HasValue) mask |= 1UL << 39;
        if (d.TextColor.HasValue) mask |= 1UL << 40;
        if (d.ShadowOffsetX.HasValue) mask |= 1UL << 41;
        if (d.ShadowOffsetY.HasValue) mask |= 1UL << 42;
        if (d.ShadowBlur.HasValue) mask |= 1UL << 43;
        if (d.ShadowSpread.HasValue) mask |= 1UL << 44;
        if (d.ShadowColor.HasValue) mask |= 1UL << 45;
        if (d.ImageFit is not null) mask |= 1UL << 46;
        if (d.AspectRatio is not null) mask |= 1UL << 47;
        if (d.TextNoWrap.HasValue) mask |= 1UL << 48;
        if (d.TextEllipsis.HasValue) mask |= 1UL << 49;
        if (d.DisplayNone.HasValue) mask |= 1UL << 50;
        if (d.Opacity.HasValue) mask |= 1UL << 51;
        if (d.TranslateX.HasValue) mask |= 1UL << 52;
        if (d.TranslateY.HasValue) mask |= 1UL << 53;
        if (d.ScaleX.HasValue) mask |= 1UL << 54;
        if (d.ScaleY.HasValue) mask |= 1UL << 55;
        if (d.OriginX.HasValue || d.OriginY.HasValue) mask |= 1UL << 56;
        if (d.HasAnyGridLayout) mask |= 1UL << 57;
        if (d.GridColSpan.HasValue) mask |= 1UL << 58;
        if (d.GridRowSpan.HasValue) mask |= 1UL << 59;
        if (d.HasAnyNodeExt || d.CustomAspectRatio.HasValue || d.CustomAspectRatioCleared) mask |= 1UL << 60;
        if (d.RotationRadians.HasValue) mask |= 1UL << 61;
        if (d.HasAnyGradient) mask |= 1UL << 62;
        if (d.HasAnyNodeEffects && TryFormatStaticNodeEffectPatchExpr(d, out _)) mask |= 1UL << 63;
        return mask;
    }

    public static void AppendNodeExtPatchExpr(StringBuilder sb, StyleDelta d)
    {
        ushort patchMask = 0;
        ushort flags = 0;
        if (d.FontFamily is not null) patchMask |= 1 << 0;
        if (d.Italic.HasValue)
        {
            patchMask |= 1 << 1;
            if (d.Italic.Value) flags |= 1 << 0;
        }
        if (d.TabularNums.HasValue)
        {
            patchMask |= 1 << 2;
            if (d.TabularNums.Value) flags |= 1 << 1;
        }
        if (d.IgnoreTextScale.HasValue)
        {
            patchMask |= 1 << 3;
            if (d.IgnoreTextScale.Value) flags |= 1 << 2;
        }
        if (d.TextAlign is not null)
        {
            patchMask |= 1 << 4;
            ushort alignVal = d.TextAlign switch { "Center" => 1, "End" => 2, _ => 0 };
            flags |= (ushort)(alignVal << 3);
        }
        if (d.TextOverflow is not null)
        {
            patchMask |= 1 << 5;
            ushort ovVal = d.TextOverflow switch { "Ellipsis" => 1, "Fade" => 2, _ => 0 };
            flags |= (ushort)(ovVal << 5);
        }
        if (d.Underline.HasValue)
        {
            patchMask |= 1 << 6;
            if (d.Underline.Value) flags |= 1 << 7;
        }
        if (d.Strikethrough.HasValue)
        {
            patchMask |= 1 << 7;
            if (d.Strikethrough.Value) flags |= 1 << 8;
        }
        if (d.LetterSpacingPx.HasValue) patchMask |= 1 << 8;
        if (d.CustomAspectRatio.HasValue || d.CustomAspectRatioCleared)
        {
            patchMask |= 1 << 9;
            if (d.CustomAspectRatio.HasValue) flags |= 1 << 9;
        }

        string familyIdExpr = FormatFontFamilyIdExpr(d.FontFamily);
        sb.Append("new global::Ravia.NodeExtPatch((global::Ravia.NodeExtPatchMask)0x")
            .Append(patchMask.ToString("X", CultureInfo.InvariantCulture))
            .Append("u, ")
            .Append(familyIdExpr)
            .Append(", (global::Ravia.NodeExtFlags)0x")
            .Append(flags.ToString("X", CultureInfo.InvariantCulture))
            .Append("u, ")
            .Append(FormatFloat(d.LetterSpacingPx ?? 0f));
        if (d.CustomAspectRatio.HasValue || d.CustomAspectRatioCleared)
        {
            sb.Append(", ").Append(FormatFloat(d.CustomAspectRatio ?? 0f));
        }

        sb.Append(')');
    }

    public static void AppendRichTextSpanExpr(StringBuilder sb, StyleDelta d, ushort linkSlotId)
    {
        ushort flags = 0;
        if (d.Italic.HasValue) flags |= (ushort)((1 << 0) | (d.Italic.Value ? (1 << 1) : 0));
        if (d.Underline.HasValue) flags |= (ushort)((1 << 2) | (d.Underline.Value ? (1 << 3) : 0));
        if (d.Strikethrough.HasValue) flags |= (ushort)((1 << 4) | (d.Strikethrough.Value ? (1 << 5) : 0));
        if (d.TabularNums.HasValue) flags |= (ushort)((1 << 6) | (d.TabularNums.Value ? (1 << 7) : 0));

        sb.Append("new global::Ravia.RichTextSpan { ");
        if (d.TextColor.HasValue)
        {
            sb.Append("Color = ");
            AppendColorToken(sb, d.TextColor.Value);
            sb.Append(", ");
        }
        if (d.FontSize.HasValue)
        {
            sb.Append("FontSize = ").Append(FormatFloat(d.FontSize.Value)).Append(", ");
        }
        sb.Append("LetterSpacingPx = ").Append(d.LetterSpacingPx.HasValue ? FormatFloat(d.LetterSpacingPx.Value) : "float.NaN").Append(", ");
        if (d.FontWeight.HasValue)
        {
            sb.Append("FontWeight = ").Append(d.FontWeight.Value.ToString(CultureInfo.InvariantCulture)).Append(", ");
        }
        if (d.FontFamily is not null)
        {
            sb.Append("FontFamilyId = ").Append(FormatFontFamilyIdExpr(d.FontFamily)).Append(", ");
        }
        if (flags != 0)
        {
            sb.Append("Flags = (global::Ravia.RichTextSpanFlags)0x").Append(flags.ToString("X", CultureInfo.InvariantCulture)).Append("u, ");
        }
        if (linkSlotId != 0)
        {
            sb.Append("LinkId = ").Append(linkSlotId.ToString(CultureInfo.InvariantCulture)).Append(", ");
        }

        sb.Append('}');
    }

    public static string FormatFontFamilyIdExpr(string? family)
    {
        if (family is null)
        {
            return "0";
        }

        if (family.Equals("sans", StringComparison.OrdinalIgnoreCase))
        {
            return "global::Ravia.RaviaFontRegistry.DefaultSansFamilyId";
        }

        string escaped = family.Replace("\\", "\\\\").Replace("\"", "\\\"");
        return $"global::Ravia.RaviaFontRegistry.GetOrRegisterId(\"{escaped}\")";
    }

    public static void EmitVariantStyleMethod(
        StringBuilder sb,
        string methodName,
        StyleDelta delta)
    {
        string paramList = delta.HasAnySafePadding
            ? "in global::Ravia.Style s, in global::Ravia.SafeAreaInsets safe"
            : "in global::Ravia.Style s";
        if (!delta.HasAnyStyleChanges)
        {
            sb.Append("    private static global::Ravia.Style ").Append(methodName).Append('(').Append(paramList).AppendLine(") => s;");
            return;
        }

        sb.Append("    private static global::Ravia.Style ").Append(methodName).Append('(').Append(paramList).AppendLine(") => s with");
        sb.AppendLine("    {");
        EmitDeltaProperties(sb, delta, isVariantDelta: true);
        sb.AppendLine("    };");
    }

    public static void EmitInheritedTextStyleMethod(
        StringBuilder sb,
        string methodName,
        IReadOnlyList<string> dynamicParamNames,
        float? staticFontSize,
        int dynamicFontSizeParamIndex,
        ushort? staticFontWeight,
        int dynamicFontWeightParamIndex,
        float? staticLineHeight,
        int dynamicLineHeightParamIndex,
        TailwindColor? staticTextColor,
        int dynamicTextColorParamIndex,
        bool? staticTextNoWrap = null,
        int dynamicTextNoWrapParamIndex = -1,
        bool? staticTextEllipsis = null,
        int dynamicTextEllipsisParamIndex = -1)
    {
        sb.Append("    private static global::Ravia.Style ").Append(methodName).Append('(');
        for (int i = 0; i < dynamicParamNames.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(", ");
            }

            sb.Append("in global::Ravia.Style ").Append(dynamicParamNames[i]);
        }

        sb.AppendLine(") => global::Ravia.Style.Default with");
        sb.AppendLine("    {");

        if (dynamicFontSizeParamIndex >= 0)
        {
            sb.Append("        FontSize = ").Append(dynamicParamNames[dynamicFontSizeParamIndex]).AppendLine(".FontSize,");
        }
        else if (staticFontSize.HasValue)
        {
            sb.Append("        FontSize = ").Append(FormatFloat(staticFontSize.Value)).AppendLine(",");
        }

        if (dynamicFontWeightParamIndex >= 0)
        {
            sb.Append("        FontWeight = ").Append(dynamicParamNames[dynamicFontWeightParamIndex]).AppendLine(".FontWeight,");
        }
        else if (staticFontWeight.HasValue)
        {
            sb.Append("        FontWeight = ").Append(staticFontWeight.Value.ToString(CultureInfo.InvariantCulture)).AppendLine(",");
        }

        if (dynamicLineHeightParamIndex >= 0)
        {
            sb.Append("        LineHeight = ").Append(dynamicParamNames[dynamicLineHeightParamIndex]).AppendLine(".LineHeight,");
        }
        else if (staticLineHeight.HasValue)
        {
            sb.Append("        LineHeight = ").Append(FormatFloat(staticLineHeight.Value)).AppendLine(",");
        }

        if (dynamicTextColorParamIndex >= 0)
        {
            sb.Append("        TextColor = ").Append(dynamicParamNames[dynamicTextColorParamIndex]).AppendLine(".TextColor,");
        }
        else if (staticTextColor.HasValue)
        {
            EmitColor(sb, "TextColor", staticTextColor);
        }

        var flagParts = new List<string>(2);
        if (dynamicTextNoWrapParamIndex >= 0)
        {
            flagParts.Add("(" + dynamicParamNames[dynamicTextNoWrapParamIndex] + ".Flags & global::Ravia.StyleFlags.TextNoWrap)");
        }
        else if (staticTextNoWrap == true)
        {
            flagParts.Add("global::Ravia.StyleFlags.TextNoWrap");
        }

        if (dynamicTextEllipsisParamIndex >= 0)
        {
            flagParts.Add("(" + dynamicParamNames[dynamicTextEllipsisParamIndex] + ".Flags & global::Ravia.StyleFlags.TextEllipsis)");
        }
        else if (staticTextEllipsis == true)
        {
            flagParts.Add("global::Ravia.StyleFlags.TextEllipsis");
        }

        if (flagParts.Count > 0)
        {
            sb.Append("        Flags = ").Append(string.Join(" | ", flagParts)).AppendLine(",");
        }

        if (dynamicTextEllipsisParamIndex >= 0)
        {
            sb.Append("        Overflow = (").Append(dynamicParamNames[dynamicTextEllipsisParamIndex])
                .AppendLine(".Flags & global::Ravia.StyleFlags.TextEllipsis) != 0 ? global::Ravia.OverflowMode.Clip : global::Ravia.OverflowMode.Visible,");
        }
        else if (staticTextEllipsis == true)
        {
            sb.AppendLine("        Overflow = global::Ravia.OverflowMode.Clip,");
        }

        sb.AppendLine("    };");
    }

    private static void EmitDeltaProperties(StringBuilder sb, StyleDelta d, bool isVariantDelta)
    {
        if (d.DisplayGrid == true)
        {
            if (d.GridAutoFitMinPx.HasValue)
            {
                ushort minPx = d.GridAutoFitMinPx.Value;
                sb.Append("        Direction = (global::Ravia.FlexDirection)").Append((minPx & 0xFF).ToString(CultureInfo.InvariantCulture)).AppendLine(",");
                sb.Append("        FlexWrap = (global::Ravia.FlexWrap)").Append((minPx >> 8).ToString(CultureInfo.InvariantCulture)).AppendLine(",");
            }
            else
            {
                byte cols = d.GridColumns ?? 1;
                sb.Append("        Direction = (global::Ravia.FlexDirection)").Append(cols.ToString(CultureInfo.InvariantCulture)).AppendLine(",");
                sb.AppendLine("        FlexWrap = global::Ravia.FlexWrap.NoWrap,");
            }
        }
        else
        {
            if (d.Direction is not null)
            {
                sb.Append("        Direction = global::Ravia.FlexDirection.").Append(d.Direction).AppendLine(",");
            }
            else if (isVariantDelta && d.DisplayGrid == false)
            {
                sb.AppendLine("        Direction = (s.Flags & global::Ravia.StyleFlags.DisplayGrid) != 0 ? global::Ravia.FlexDirection.Row : s.Direction,");
            }
        }

        if (d.JustifyContent is not null)
        {
            sb.Append("        JustifyContent = global::Ravia.JustifyContent.").Append(d.JustifyContent).AppendLine(",");
        }

        if (d.AlignItems is not null)
        {
            sb.Append("        AlignItems = global::Ravia.AlignItems.").Append(d.AlignItems).AppendLine(",");
        }

        if (d.DisplayGrid != true)
        {
            if (d.FlexWrap is not null)
            {
                sb.Append("        FlexWrap = global::Ravia.FlexWrap.").Append(d.FlexWrap).AppendLine(",");
            }
            else if (isVariantDelta && d.DisplayGrid == false)
            {
                sb.AppendLine("        FlexWrap = (s.Flags & global::Ravia.StyleFlags.DisplayGrid) != 0 ? global::Ravia.FlexWrap.NoWrap : s.FlexWrap,");
            }
        }

        if (d.Position is not null)
        {
            sb.Append("        Position = global::Ravia.PositionMode.").Append(d.Position).AppendLine(",");
        }

        if (d.Overflow is not null)
        {
            sb.Append("        Overflow = global::Ravia.OverflowMode.").Append(d.Overflow).AppendLine(",");
        }

        if (isVariantDelta && d.Overflow is not null && !d.OverflowYExplicit)
        {
            sb.AppendLine("        OverflowY = s.OverflowY == global::Ravia.OverflowAxis.Inherit ? (s.Overflow switch { global::Ravia.OverflowMode.Clip => global::Ravia.OverflowAxis.Clip, global::Ravia.OverflowMode.Scroll => global::Ravia.OverflowAxis.Scroll, _ => global::Ravia.OverflowAxis.Visible }) : s.OverflowY,");
        }
        else if (d.OverflowY is not null)
        {
            sb.Append("        OverflowY = global::Ravia.OverflowAxis.").Append(d.OverflowY).AppendLine(",");
        }

        if (d.FontWeight.HasValue)
        {
            sb.Append("        FontWeight = ").Append(d.FontWeight.Value.ToString(CultureInfo.InvariantCulture)).AppendLine(",");
        }

        EmitDimension(sb, "Width", d.Width);
        EmitDimension(sb, "Height", d.Height);
        EmitDimension(sb, "MinWidth", d.MinWidth);
        EmitDimension(sb, "MinHeight", d.MinHeight);
        EmitDimension(sb, "MaxWidth", d.MaxWidth);
        EmitDimension(sb, "MaxHeight", d.MaxHeight);

        if (d.HasAnyPadding)
        {
            EmitPaddingEdges(sb, d, isVariantDelta);
        }

        if (d.HasAnyMargin)
        {
            EmitEdges(sb, "Margin", d.MarginTop, d.MarginRight, d.MarginBottom, d.MarginLeft, defaultZero: true, isVariantDelta);
        }

        if (d.HasAnyInset)
        {
            EmitEdges(sb, "Inset", d.InsetTop, d.InsetRight, d.InsetBottom, d.InsetLeft, defaultZero: false, isVariantDelta);
        }

        if (d.FlexGrow.HasValue)
        {
            sb.Append("        FlexGrow = ").Append(FormatFloat(d.FlexGrow.Value)).AppendLine(",");
        }

        if (d.FlexShrink.HasValue)
        {
            sb.Append("        FlexShrink = ").Append(FormatFloat(d.FlexShrink.Value)).AppendLine(",");
        }

        if (d.GridColSpan.HasValue || d.GridRowSpan.HasValue)
        {
            EmitGridItemSpanFlexBasis(sb, d, isVariantDelta);
        }
        else
        {
            EmitDimension(sb, "FlexBasis", d.FlexBasis);
        }

        if (d.GapRow.HasValue)
        {
            sb.Append("        GapRow = ").Append(FormatFloat(d.GapRow.Value)).AppendLine(",");
        }

        if (d.GapColumn.HasValue)
        {
            sb.Append("        GapColumn = ").Append(FormatFloat(d.GapColumn.Value)).AppendLine(",");
        }

        if (d.HasAnyRadius)
        {
            EmitCorners(sb, d.RadiusTopLeft, d.RadiusTopRight, d.RadiusBottomRight, d.RadiusBottomLeft, isVariantDelta);
        }

        if (d.BorderWidth.HasValue)
        {
            sb.Append("        BorderWidth = ").Append(FormatFloat(d.BorderWidth.Value)).AppendLine(",");
        }

        if (d.FontSize.HasValue)
        {
            sb.Append("        FontSize = ").Append(FormatFloat(d.FontSize.Value)).AppendLine(",");
        }

        if (d.LineHeight.HasValue)
        {
            sb.Append("        LineHeight = ").Append(FormatFloat(d.LineHeight.Value)).AppendLine(",");
        }

        if (d.HasAnyFlagsChanges)
        {
            EmitFlagsProperty(sb, d, isVariantDelta);
        }

        EmitColor(sb, "Background", d.Background);
        EmitColor(sb, "BorderColor", d.BorderColor);
        EmitColor(sb, "TextColor", d.TextColor);

        if (d.ShadowOffsetX.HasValue)
        {
            sb.Append("        ShadowOffsetX = ").Append(FormatFloat(d.ShadowOffsetX.Value)).AppendLine(",");
        }

        if (d.ShadowOffsetY.HasValue)
        {
            sb.Append("        ShadowOffsetY = ").Append(FormatFloat(d.ShadowOffsetY.Value)).AppendLine(",");
        }

        if (d.ShadowBlur.HasValue)
        {
            sb.Append("        ShadowBlur = ").Append(FormatFloat(d.ShadowBlur.Value)).AppendLine(",");
        }

        if (d.ShadowSpread.HasValue)
        {
            sb.Append("        ShadowSpread = ").Append(FormatFloat(d.ShadowSpread.Value)).AppendLine(",");
        }

        EmitColor(sb, "ShadowColor", d.ShadowColor);
    }

    private static void EmitDimension(StringBuilder sb, string propertyName, TailwindDimension? dim)
    {
        if (!dim.HasValue)
        {
            return;
        }

        TailwindDimension v = dim.Value;
        sb.Append("        ").Append(propertyName).Append(" = ");
        switch (v.Kind)
        {
            case TailwindDimensionKind.Auto:
                sb.AppendLine("global::Ravia.Dimension.Auto,");
                break;
            case TailwindDimensionKind.Pixels:
                sb.Append("global::Ravia.Dimension.Px(").Append(FormatFloat(v.Value)).AppendLine("),");
                break;
            case TailwindDimensionKind.Percent:
                sb.Append("global::Ravia.Dimension.Percent(").Append(FormatFloat(v.Value)).AppendLine("),");
                break;
        }
    }

    private static void EmitPaddingEdges(
        StringBuilder sb,
        StyleDelta d,
        bool isVariantDelta)
    {
        if (!d.HasAnySafePadding)
        {
            EmitEdges(sb, "Padding", d.PaddingTop, d.PaddingRight, d.PaddingBottom, d.PaddingLeft, defaultZero: true, isVariantDelta);
            return;
        }

        string t = FormatSafePaddingSide(d.PaddingTop, d.SafePaddingTop ? "safe.Top" : null, isVariantDelta, "Top");
        string r = FormatSafePaddingSide(d.PaddingRight, d.SafePaddingRight ? "safe.Right" : null, isVariantDelta, "Right");
        string? bottomSafeExpr = d.SafePaddingBottomMode switch
        {
            SafeBottomMode.Safe => "safe.Bottom",
            SafeBottomMode.Keyboard => "safe.EffectiveBottom",
            _ => null,
        };
        string b = FormatSafePaddingSide(d.PaddingBottom, bottomSafeExpr, isVariantDelta, "Bottom");
        string l = FormatSafePaddingSide(d.PaddingLeft, d.SafePaddingLeft ? "safe.Left" : null, isVariantDelta, "Left");

        sb.Append("        Padding = new global::Ravia.Edges(")
            .Append(t).Append(", ").Append(r).Append(", ").Append(b).Append(", ").Append(l)
            .AppendLine("),");
    }

    private static string FormatSafePaddingSide(float? fixedPx, string? safeExpr, bool isVariantDelta, string sideName)
    {
        if (safeExpr is null)
        {
            return fixedPx.HasValue
                ? FormatFloat(fixedPx.Value)
                : (isVariantDelta ? $"s.Padding.{sideName}" : "0f");
        }

        if (!fixedPx.HasValue || fixedPx.Value == 0f)
        {
            return safeExpr;
        }

        return FormatFloat(fixedPx.Value) + " + " + safeExpr;
    }

    private static void EmitEdges(
        StringBuilder sb,
        string propertyName,
        float? top,
        float? right,
        float? bottom,
        float? left,
        bool defaultZero,
        bool isVariantDelta)
    {
        string Fallback(string side) =>
            isVariantDelta ? $"s.{propertyName}.{side}" : (defaultZero ? "0f" : "float.NaN");

        string t = top.HasValue ? FormatFloat(top.Value) : Fallback("Top");
        string r = right.HasValue ? FormatFloat(right.Value) : Fallback("Right");
        string b = bottom.HasValue ? FormatFloat(bottom.Value) : Fallback("Bottom");
        string l = left.HasValue ? FormatFloat(left.Value) : Fallback("Left");

        sb.Append("        ").Append(propertyName)
            .Append(" = new global::Ravia.Edges(")
            .Append(t).Append(", ").Append(r).Append(", ").Append(b).Append(", ").Append(l)
            .AppendLine("),");
    }

    private static void EmitCorners(
        StringBuilder sb,
        float? tl,
        float? tr,
        float? br,
        float? bl,
        bool isVariantDelta)
    {
        string Fallback(string corner) => isVariantDelta ? $"s.BorderRadius.{corner}" : "0f";

        string cTl = tl.HasValue ? FormatFloat(tl.Value) : Fallback("TopLeft");
        string cTr = tr.HasValue ? FormatFloat(tr.Value) : Fallback("TopRight");
        string cBr = br.HasValue ? FormatFloat(br.Value) : Fallback("BottomRight");
        string cBl = bl.HasValue ? FormatFloat(bl.Value) : Fallback("BottomLeft");

        sb.Append("        BorderRadius = new global::Ravia.Corners(")
            .Append(cTl).Append(", ").Append(cTr).Append(", ").Append(cBr).Append(", ").Append(cBl)
            .AppendLine("),");
    }

    private static void EmitFlagsProperty(StringBuilder sb, StyleDelta d, bool isVariantDelta)
    {
        var setParts = new List<string>(4);
        if (d.ImageFit is not null)
        {
            setParts.Add("((uint)global::Ravia.ImageFit." + d.ImageFit + " << 6)");
        }

        if (d.AspectRatio is not null)
        {
            setParts.Add("((uint)global::Ravia.AspectRatioPreset." + d.AspectRatio + " << 13)");
        }

        if (d.TextNoWrap == true)
        {
            setParts.Add("(uint)global::Ravia.StyleFlags.TextNoWrap");
        }

        if (d.TextEllipsis == true)
        {
            setParts.Add("(uint)global::Ravia.StyleFlags.TextEllipsis");
        }

        if (d.DisplayNone == true)
        {
            setParts.Add("(uint)global::Ravia.StyleFlags.DisplayNone");
        }

        if (d.DisplayGrid == true)
        {
            setParts.Add("(uint)global::Ravia.StyleFlags.DisplayGrid");
            if (d.GridAutoFitMinPx.HasValue)
            {
                setParts.Add("(uint)global::Ravia.StyleFlags.GridAutoFit");
            }
        }

        if (d.GridColSpan.HasValue || d.GridRowSpan.HasValue)
        {
            setParts.Add("(uint)global::Ravia.StyleFlags.GridItemSpan");
        }

        if (!isVariantDelta)
        {
            if (setParts.Count == 0)
            {
                return;
            }

            sb.Append("        Flags = (global::Ravia.StyleFlags)(")
                .Append(string.Join(" | ", setParts))
                .AppendLine("),");
            return;
        }

        var clearParts = new List<string>(8);
        if (d.ImageFit is not null)
        {
            clearParts.Add("(uint)global::Ravia.StyleFlags.ImageFitMask");
        }

        if (d.AspectRatio is not null)
        {
            clearParts.Add("(uint)global::Ravia.StyleFlags.AspectRatioMask");
        }

        if (d.TextNoWrap.HasValue)
        {
            clearParts.Add("(uint)global::Ravia.StyleFlags.TextNoWrap");
        }

        if (d.TextEllipsis.HasValue)
        {
            clearParts.Add("(uint)global::Ravia.StyleFlags.TextEllipsis");
        }

        if (d.DisplayNone.HasValue)
        {
            clearParts.Add("(uint)global::Ravia.StyleFlags.DisplayNone");
        }

        if (d.HasAnyGridLayout)
        {
            clearParts.Add("(uint)(global::Ravia.StyleFlags.DisplayGrid | global::Ravia.StyleFlags.GridAutoFit)");
        }

        if (d.HasAnyGridSpan)
        {
            clearParts.Add("(uint)global::Ravia.StyleFlags.GridItemSpan");
        }

        sb.Append("        Flags = (global::Ravia.StyleFlags)(((uint)s.Flags & ~(")
            .Append(string.Join(" | ", clearParts))
            .Append("))");
        if (setParts.Count > 0)
        {
            sb.Append(" | (").Append(string.Join(" | ", setParts)).Append(')');
        }

        sb.AppendLine("),");
    }

    private static void EmitGridItemSpanFlexBasis(StringBuilder sb, StyleDelta d, bool isVariantDelta)
    {
        if (!isVariantDelta || (d.GridColSpan.HasValue && d.GridRowSpan.HasValue))
        {
            uint packed = (uint)(d.GridColSpan ?? 0) | ((uint)(d.GridRowSpan ?? 0) << 8);
            sb.Append("        FlexBasis = new global::Ravia.Dimension((global::Ravia.DimensionUnit)")
                .Append(packed.ToString(CultureInfo.InvariantCulture))
                .AppendLine("u, 0f),");
            return;
        }

        if (d.GridColSpan.HasValue)
        {
            sb.Append("        FlexBasis = new global::Ravia.Dimension((global::Ravia.DimensionUnit)(")
                .Append(d.GridColSpan.Value.ToString(CultureInfo.InvariantCulture))
                .AppendLine("u | ((s.Flags & global::Ravia.StyleFlags.GridItemSpan) != 0 ? ((uint)s.FlexBasis.Unit & 0xFF00u) : 0u)), 0f),");
        }
        else if (d.GridRowSpan.HasValue)
        {
            uint shiftedRow = (uint)d.GridRowSpan.Value << 8;
            sb.Append("        FlexBasis = new global::Ravia.Dimension((global::Ravia.DimensionUnit)(((s.Flags & global::Ravia.StyleFlags.GridItemSpan) != 0 ? ((uint)s.FlexBasis.Unit & 0xFFu) : 0u) | ")
                .Append(shiftedRow.ToString(CultureInfo.InvariantCulture))
                .AppendLine("u), 0f),");
        }
    }

    public static void AppendColorToken(StringBuilder sb, TailwindColor c)
    {
        if (c.IsLiteral)
        {
            sb.Append("global::Ravia.ColorToken.FromHexRgba(0x")
                .Append(c.LiteralRgba8.ToString("X8", CultureInfo.InvariantCulture))
                .Append("u)");
        }
        else if (c.CustomSlotIndex.HasValue)
        {
            sb.Append("global::Ravia.ColorToken.FromThemeSlot(")
                .Append(c.CustomSlotIndex.Value.ToString(CultureInfo.InvariantCulture));
            if (c.AlphaScale.HasValue)
            {
                sb.Append(", ").Append(c.AlphaScale.Value.ToString(CultureInfo.InvariantCulture));
            }

            sb.Append(')');
        }
        else
        {
            sb.Append("global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.")
                .Append(c.ThemeEnumMember);
            if (c.AlphaScale.HasValue)
            {
                sb.Append(", ").Append(c.AlphaScale.Value.ToString(CultureInfo.InvariantCulture));
            }

            sb.Append(')');
        }
    }

    public static string FormatColorToken(TailwindColor c)
    {
        var sb = new StringBuilder(64);
        AppendColorToken(sb, c);
        return sb.ToString();
    }

    private static void EmitColor(StringBuilder sb, string propertyName, TailwindColor? color)
    {
        if (!color.HasValue)
        {
            return;
        }

        sb.Append("        ").Append(propertyName).Append(" = ");
        AppendColorToken(sb, color.Value);
        sb.AppendLine(",");
    }

    public static string FormatFloat(float value)
    {
        if (float.IsNaN(value))
        {
            return "float.NaN";
        }

        return value.ToString("R", CultureInfo.InvariantCulture) + "f";
    }
}
