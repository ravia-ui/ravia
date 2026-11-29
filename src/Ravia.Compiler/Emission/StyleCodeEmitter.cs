using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.Emission;

internal static class StyleCodeEmitter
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

        if (!delta.HasAnyChanges)
        {
            sb.Append("    private static global::Ravia.Style ").Append(methodName).Append("() => ").Append(baseExpr).AppendLine(";");
            return;
        }

        sb.Append("    private static global::Ravia.Style ").Append(methodName).Append("() => ").Append(baseExpr).AppendLine(" with");
        sb.AppendLine("    {");
        EmitDeltaProperties(sb, delta, isVariantDelta: false);
        sb.AppendLine("    };");
    }

    public static void EmitVariantStyleMethod(
        StringBuilder sb,
        string methodName,
        StyleDelta delta)
    {
        sb.Append("    private static global::Ravia.Style ").Append(methodName).AppendLine("(in global::Ravia.Style s) => s with");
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
        int dynamicTextColorParamIndex)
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

        sb.AppendLine("    };");
    }

    private static void EmitDeltaProperties(StringBuilder sb, StyleDelta d, bool isVariantDelta)
    {
        if (d.Direction is not null)
        {
            sb.Append("        Direction = global::Ravia.FlexDirection.").Append(d.Direction).AppendLine(",");
        }

        if (d.JustifyContent is not null)
        {
            sb.Append("        JustifyContent = global::Ravia.JustifyContent.").Append(d.JustifyContent).AppendLine(",");
        }

        if (d.AlignItems is not null)
        {
            sb.Append("        AlignItems = global::Ravia.AlignItems.").Append(d.AlignItems).AppendLine(",");
        }

        if (d.FlexWrap is not null)
        {
            sb.Append("        FlexWrap = global::Ravia.FlexWrap.").Append(d.FlexWrap).AppendLine(",");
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
            EmitEdges(sb, "Padding", d.PaddingTop, d.PaddingRight, d.PaddingBottom, d.PaddingLeft, defaultZero: true, isVariantDelta);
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

        EmitDimension(sb, "FlexBasis", d.FlexBasis);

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

        if (d.ImageFit is not null)
        {
            if (isVariantDelta)
            {
                sb.Append("        Flags = (global::Ravia.StyleFlags)(((uint)s.Flags & ~(uint)global::Ravia.StyleFlags.ImageFitMask) | ((uint)global::Ravia.ImageFit.")
                    .Append(d.ImageFit)
                    .AppendLine(" << 6)),");
            }
            else
            {
                sb.Append("        Flags = (global::Ravia.StyleFlags)((uint)global::Ravia.ImageFit.")
                    .Append(d.ImageFit)
                    .AppendLine(" << 6),");
            }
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

    private static void EmitColor(StringBuilder sb, string propertyName, TailwindColor? color)
    {
        if (!color.HasValue)
        {
            return;
        }

        TailwindColor c = color.Value;
        sb.Append("        ").Append(propertyName).Append(" = ");
        if (c.IsLiteral)
        {
            sb.Append("global::Ravia.ColorToken.FromHexRgba(0x")
                .Append(c.LiteralRgba8.ToString("X8", CultureInfo.InvariantCulture))
                .AppendLine("u),");
        }
        else
        {
            sb.Append("global::Ravia.ColorToken.FromTheme(global::Ravia.ThemeColorId.")
                .Append(c.ThemeEnumMember)
                .AppendLine("),");
        }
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
