namespace Ravia.Diagnostics;

/// <summary>
/// Reflection-free, Roslyn-free runtime Tailwind utility and <see cref="StyleOverridePatch"/> parser
/// producing blittable <see cref="StyleOverride"/> values for live hot-tweaking (<c>diagnostics.setStyleOverride</c>).
/// </summary>
public static partial class TailwindStylePatchParser
{
    /// <summary>
    /// Parses a space-separated Tailwind utility list and/or structured <see cref="StyleOverridePatch"/>
    /// into a non-boxing <see cref="StyleOverride"/>.
    /// </summary>
    public static bool TryParse(
        StyleOverridePatch? patch,
        out StyleOverride styleOverride,
        out string? errorMessage)
    {
        styleOverride = StyleOverride.Empty;
        errorMessage = null;
        if (patch is null)
        {
            errorMessage = "StyleOverridePatch cannot be null.";
            return false;
        }

        Style values = Style.Default;
        StyleOverrideMask mask = StyleOverrideMask.None;
        VisualEffect fx = VisualEffect.Identity;
        NodeExtPatch nodeExt = default;
        GradientAccumulator grad = GradientAccumulator.Empty;
        EffectsAccumulator effects = default;
        NodeFxPatch fxPatch = default;

        if (!string.IsNullOrWhiteSpace(patch.TailwindClasses))
        {
            ReadOnlySpan<char> span = patch.TailwindClasses.AsSpan();
            int i = 0;
            while (i < span.Length)
            {
                while (i < span.Length && char.IsWhiteSpace(span[i]))
                {
                    i++;
                }

                if (i >= span.Length)
                {
                    break;
                }

                int start = i;
                while (i < span.Length && !char.IsWhiteSpace(span[i]))
                {
                    i++;
                }

                string token = span[start..i].ToString();
                if (TryApplyM13FxToken(token, ref fxPatch))
                {
                    continue;
                }

                if (TryApplyM6cEffectToken(token, ref effects))
                {
                    if ((effects.Mask & NodeEffectPatchMask.ClearBackdrop) != 0 &&
                        (string.Equals(token, "backdrop-blur-none", StringComparison.Ordinal) ||
                         token.StartsWith("backdrop-blur-[", StringComparison.Ordinal)))
                    {
                        var clearGlass = new NodeFxPatch(NodeFxPatchMask.ClearBackdropGlass);
                        fxPatch = NodeFxPatch.Merge(in fxPatch, in clearGlass);
                    }

                    continue;
                }

                if (!TryApplyToken(token, ref values, ref mask, ref fx, ref nodeExt, ref grad, out errorMessage))
                {
                    styleOverride = StyleOverride.Empty;
                    return false;
                }

                if (string.Equals(token, "shadow-none", StringComparison.Ordinal))
                {
                    effects.Mask |= NodeEffectPatchMask.ClearExtraShadows;
                }
                else if (token is "shadow" or "shadow-sm" or "shadow-md" or "shadow-lg" or "shadow-xl" or "shadow-2xl")
                {
                    effects.Mask &= ~NodeEffectPatchMask.ClearExtraShadows;
                }
            }
        }

        if (!TryApplyExplicitFields(patch, ref values, ref mask, ref fx, out errorMessage))
        {
            styleOverride = StyleOverride.Empty;
            return false;
        }

        if (grad.TryBuild(out GradientSpec builtGrad, out bool gradCleared))
        {
            StyleOverrideMask finalMask = nodeExt.HasAny ? (mask | StyleOverrideMask.NodeExt) : mask;
            styleOverride = new StyleOverride(in values, finalMask | StyleOverrideMask.Gradient, in fx, in nodeExt, in builtGrad, gradCleared);
        }
        else
        {
            styleOverride = nodeExt.HasAny
                ? new StyleOverride(in values, mask | StyleOverrideMask.NodeExt, in fx, in nodeExt)
                : new StyleOverride(in values, mask, in fx);
        }

        if (effects.HasAny)
        {
            NodeEffectPatch builtEffects = effects.Build();
            styleOverride = styleOverride.WithEffectPatch(in builtEffects);
        }

        if (fxPatch.HasAny)
        {
            styleOverride = styleOverride.WithFxPatch(in fxPatch);
        }

        return true;
    }

    /// <summary>Parses a space-separated Tailwind utility string directly into a <see cref="StyleOverride"/>.</summary>
    public static bool TryParseClasses(
        string tailwindClasses,
        out StyleOverride styleOverride,
        out string? errorMessage) =>
        TryParse(new StyleOverridePatch { TailwindClasses = tailwindClasses }, out styleOverride, out errorMessage);

    private static bool TryApplyExplicitFields(
        StyleOverridePatch patch,
        ref Style v,
        ref StyleOverrideMask mask,
        ref VisualEffect fx,
        out string? error)
    {
        error = null;
        if (patch.PaddingAll is { } pAll)
        {
            v.Padding = Edges.All(pAll);
            mask |= StyleOverrideMask.PaddingAll;
        }

        if (patch.PaddingX is { } px)
        {
            v.Padding = new Edges(v.Padding.Top, px, v.Padding.Bottom, px);
            mask |= StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight;
        }

        if (patch.PaddingY is { } py)
        {
            v.Padding = new Edges(py, v.Padding.Right, py, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingTop | StyleOverrideMask.PaddingBottom;
        }

        if (patch.PaddingTop is { } pt)
        {
            v.Padding = new Edges(pt, v.Padding.Right, v.Padding.Bottom, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingTop;
        }

        if (patch.PaddingRight is { } pr)
        {
            v.Padding = new Edges(v.Padding.Top, pr, v.Padding.Bottom, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingRight;
        }

        if (patch.PaddingBottom is { } pb)
        {
            v.Padding = new Edges(v.Padding.Top, v.Padding.Right, pb, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingBottom;
        }

        if (patch.PaddingLeft is { } pl)
        {
            v.Padding = new Edges(v.Padding.Top, v.Padding.Right, v.Padding.Bottom, pl);
            mask |= StyleOverrideMask.PaddingLeft;
        }

        if (patch.MarginAll is { } mAll)
        {
            v.Margin = Edges.All(mAll);
            mask |= StyleOverrideMask.MarginAll;
        }

        if (patch.MarginX is { } mx)
        {
            v.Margin = new Edges(v.Margin.Top, mx, v.Margin.Bottom, mx);
            mask |= StyleOverrideMask.MarginLeft | StyleOverrideMask.MarginRight;
        }

        if (patch.MarginY is { } my)
        {
            v.Margin = new Edges(my, v.Margin.Right, my, v.Margin.Left);
            mask |= StyleOverrideMask.MarginTop | StyleOverrideMask.MarginBottom;
        }

        if (patch.MarginTop is { } mt)
        {
            v.Margin = new Edges(mt, v.Margin.Right, v.Margin.Bottom, v.Margin.Left);
            mask |= StyleOverrideMask.MarginTop;
        }

        if (patch.MarginRight is { } mr)
        {
            v.Margin = new Edges(v.Margin.Top, mr, v.Margin.Bottom, v.Margin.Left);
            mask |= StyleOverrideMask.MarginRight;
        }

        if (patch.MarginBottom is { } mb)
        {
            v.Margin = new Edges(v.Margin.Top, v.Margin.Right, mb, v.Margin.Left);
            mask |= StyleOverrideMask.MarginBottom;
        }

        if (patch.MarginLeft is { } ml)
        {
            v.Margin = new Edges(v.Margin.Top, v.Margin.Right, v.Margin.Bottom, ml);
            mask |= StyleOverrideMask.MarginLeft;
        }

        if (patch.Gap is { } gap)
        {
            v.GapRow = gap;
            v.GapColumn = gap;
            mask |= StyleOverrideMask.GapRow | StyleOverrideMask.GapColumn;
        }

        if (patch.Width is { } w)
        {
            v.Width = Dimension.Px(w);
            mask |= StyleOverrideMask.Width;
        }

        if (patch.Height is { } h)
        {
            v.Height = Dimension.Px(h);
            mask |= StyleOverrideMask.Height;
        }

        if (patch.BorderRadius is { } rad)
        {
            v.BorderRadius = Corners.All(rad);
            mask |= StyleOverrideMask.RadiusAll;
        }

        if (patch.BorderWidth is { } bw)
        {
            v.BorderWidth = bw;
            mask |= StyleOverrideMask.BorderWidth;
        }

        if (patch.FontSize is { } fs)
        {
            v.FontSize = fs;
            mask |= StyleOverrideMask.FontSize;
        }

        if (patch.FontWeight is { } fw)
        {
            v.FontWeight = fw;
            mask |= StyleOverrideMask.FontWeight;
        }

        if (patch.Opacity is { } op)
        {
            fx.Opacity = float.IsFinite(op) ? Math.Clamp(op, 0f, 1f) : 1f;
            mask |= StyleOverrideMask.Opacity;
        }

        if (patch.DisplayNone is { } dn)
        {
            v.IsDisplayNone = dn;
            mask |= StyleOverrideMask.DisplayNone;
        }

        if (!string.IsNullOrWhiteSpace(patch.Background))
        {
            if (!TryParseColorSpec(patch.Background.Trim(), ColorUsage.Background, out ColorToken bg))
            {
                error = $"Invalid Background color '{patch.Background}'.";
                return false;
            }

            v.Background = bg;
            mask |= StyleOverrideMask.Background;
        }

        if (!string.IsNullOrWhiteSpace(patch.TextColor))
        {
            if (!TryParseColorSpec(patch.TextColor.Trim(), ColorUsage.Text, out ColorToken fg))
            {
                error = $"Invalid TextColor '{patch.TextColor}'.";
                return false;
            }

            v.TextColor = fg;
            mask |= StyleOverrideMask.TextColor;
        }

        if (!string.IsNullOrWhiteSpace(patch.BorderColor))
        {
            if (!TryParseColorSpec(patch.BorderColor.Trim(), ColorUsage.Border, out ColorToken bc))
            {
                error = $"Invalid BorderColor '{patch.BorderColor}'.";
                return false;
            }

            v.BorderColor = bc;
            mask |= StyleOverrideMask.BorderColor;
        }

        return true;
    }

    private static bool TryApplyToken(
        string token,
        ref Style v,
        ref StyleOverrideMask mask,
        ref VisualEffect fx,
        ref NodeExtPatch nodeExt,
        ref GradientAccumulator grad,
        out string? error)
    {
        error = null;
        switch (token)
        {
            case "flex":
                v.ClearGridLayout();
                mask |= StyleOverrideMask.GridLayout | StyleOverrideMask.DisplayNone;
                v.IsDisplayNone = false;
                return true;
            case "grid":
                v.IsGrid = true;
                v.IsDisplayNone = false;
                mask |= StyleOverrideMask.GridLayout | StyleOverrideMask.DisplayNone;
                return true;
            case "hidden":
                v.IsDisplayNone = true;
                mask |= StyleOverrideMask.DisplayNone;
                return true;
            case "block":
                v.IsDisplayNone = false;
                mask |= StyleOverrideMask.DisplayNone;
                return true;
            case "flex-row":
                v.Direction = FlexDirection.Row;
                mask |= StyleOverrideMask.Direction;
                return true;
            case "flex-col":
                v.Direction = FlexDirection.Column;
                mask |= StyleOverrideMask.Direction;
                return true;
            case "flex-row-reverse":
                v.Direction = FlexDirection.RowReverse;
                mask |= StyleOverrideMask.Direction;
                return true;
            case "flex-col-reverse":
                v.Direction = FlexDirection.ColumnReverse;
                mask |= StyleOverrideMask.Direction;
                return true;
            case "flex-wrap":
                v.FlexWrap = FlexWrap.Wrap;
                mask |= StyleOverrideMask.FlexWrap;
                return true;
            case "flex-nowrap":
                v.FlexWrap = FlexWrap.NoWrap;
                mask |= StyleOverrideMask.FlexWrap;
                return true;
            case "items-start":
                v.AlignItems = AlignItems.FlexStart;
                mask |= StyleOverrideMask.AlignItems;
                return true;
            case "items-end":
                v.AlignItems = AlignItems.FlexEnd;
                mask |= StyleOverrideMask.AlignItems;
                return true;
            case "items-center":
                v.AlignItems = AlignItems.Center;
                mask |= StyleOverrideMask.AlignItems;
                return true;
            case "items-stretch":
                v.AlignItems = AlignItems.Stretch;
                mask |= StyleOverrideMask.AlignItems;
                return true;
            case "justify-start":
                v.JustifyContent = JustifyContent.FlexStart;
                mask |= StyleOverrideMask.JustifyContent;
                return true;
            case "justify-end":
                v.JustifyContent = JustifyContent.FlexEnd;
                mask |= StyleOverrideMask.JustifyContent;
                return true;
            case "justify-center":
                v.JustifyContent = JustifyContent.Center;
                mask |= StyleOverrideMask.JustifyContent;
                return true;
            case "justify-between":
                v.JustifyContent = JustifyContent.SpaceBetween;
                mask |= StyleOverrideMask.JustifyContent;
                return true;
            case "justify-around":
                v.JustifyContent = JustifyContent.SpaceAround;
                mask |= StyleOverrideMask.JustifyContent;
                return true;
            case "justify-evenly":
                v.JustifyContent = JustifyContent.SpaceEvenly;
                mask |= StyleOverrideMask.JustifyContent;
                return true;
            case "relative":
                v.Position = PositionMode.Relative;
                mask |= StyleOverrideMask.Position;
                return true;
            case "absolute":
                v.Position = PositionMode.Absolute;
                mask |= StyleOverrideMask.Position;
                return true;
            case "grow":
                v.FlexGrow = 1f;
                mask |= StyleOverrideMask.FlexGrow;
                return true;
            case "grow-0":
                v.FlexGrow = 0f;
                mask |= StyleOverrideMask.FlexGrow;
                return true;
            case "shrink":
                v.FlexShrink = 1f;
                mask |= StyleOverrideMask.FlexShrink;
                return true;
            case "shrink-0":
                v.FlexShrink = 0f;
                mask |= StyleOverrideMask.FlexShrink;
                return true;
            case "flex-1":
                v.FlexGrow = 1f;
                v.FlexShrink = 1f;
                v.FlexBasis = Dimension.Px(0f);
                mask |= StyleOverrideMask.FlexGrow | StyleOverrideMask.FlexShrink | StyleOverrideMask.FlexBasis;
                return true;
            case "overflow-hidden" or "overflow-clip":
                v.Overflow = OverflowMode.Clip;
                mask |= StyleOverrideMask.Overflow;
                return true;
            case "overflow-visible":
                v.Overflow = OverflowMode.Visible;
                mask |= StyleOverrideMask.Overflow;
                return true;
            case "overflow-scroll" or "overflow-auto":
                v.Overflow = OverflowMode.Scroll;
                mask |= StyleOverrideMask.Overflow;
                return true;
            case "border":
                v.BorderWidth = 1f;
                mask |= StyleOverrideMask.BorderWidth;
                return true;
            case "border-0":
                v.BorderWidth = 0f;
                mask |= StyleOverrideMask.BorderWidth;
                return true;
            case "border-2":
                v.BorderWidth = 2f;
                mask |= StyleOverrideMask.BorderWidth;
                return true;
            case "border-4":
                v.BorderWidth = 4f;
                mask |= StyleOverrideMask.BorderWidth;
                return true;
            case "rounded-none":
                v.BorderRadius = Corners.All(0f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded-sm":
                v.BorderRadius = Corners.All(4f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded":
                v.BorderRadius = Corners.All(6f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded-md":
                v.BorderRadius = Corners.All(8f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded-lg":
                v.BorderRadius = Corners.All(12f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded-xl":
                v.BorderRadius = Corners.All(16f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded-2xl":
                v.BorderRadius = Corners.All(20f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded-3xl":
                v.BorderRadius = Corners.All(24f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "rounded-full":
                v.BorderRadius = Corners.All(9999f);
                mask |= StyleOverrideMask.RadiusAll;
                return true;
            case "font-normal":
                v.FontWeight = 400;
                mask |= StyleOverrideMask.FontWeight;
                return true;
            case "font-medium":
                v.FontWeight = 500;
                mask |= StyleOverrideMask.FontWeight;
                return true;
            case "font-semibold":
                v.FontWeight = 600;
                mask |= StyleOverrideMask.FontWeight;
                return true;
            case "font-bold":
                v.FontWeight = 700;
                mask |= StyleOverrideMask.FontWeight;
                return true;
            case "whitespace-nowrap":
                v.Flags |= StyleFlags.TextNoWrap;
                mask |= StyleOverrideMask.TextNoWrap;
                return true;
            case "whitespace-normal":
                v.Flags &= ~(StyleFlags.TextNoWrap | StyleFlags.TextEllipsis);
                mask |= StyleOverrideMask.TextNoWrap | StyleOverrideMask.TextEllipsis;
                return true;
            case "truncate":
                v.Flags |= StyleFlags.TextNoWrap | StyleFlags.TextEllipsis;
                v.Overflow = OverflowMode.Clip;
                mask |= StyleOverrideMask.TextNoWrap | StyleOverrideMask.TextEllipsis | StyleOverrideMask.Overflow;
                return true;
        }

        if (TryApplySpacingOrSizingToken(token, ref v, ref mask) ||
            TryApplyTypographyOrGridOrEffectToken(token, ref v, ref mask, ref fx, ref nodeExt) ||
            TryApplyM5a2DiagnosticToken(token, ref v, ref mask, ref fx, ref nodeExt, ref grad) ||
            TryApplyColorUtilityToken(token, ref v, ref mask))
        {
            return true;
        }

        error = $"Unsupported or malformed Tailwind style override token '{token}'.";
        return false;
    }

    private static bool TryApplySpacingOrSizingToken(string token, ref Style v, ref StyleOverrideMask mask)
    {
        if (TryMatchPrefix(token, "p-", out string s) && TryParseSpacing(s, out float p))
        {
            v.Padding = Edges.All(p);
            mask |= StyleOverrideMask.PaddingAll;
            return true;
        }

        if (TryMatchPrefix(token, "px-", out s) && TryParseSpacing(s, out float px))
        {
            v.Padding = new Edges(v.Padding.Top, px, v.Padding.Bottom, px);
            mask |= StyleOverrideMask.PaddingLeft | StyleOverrideMask.PaddingRight;
            return true;
        }

        if (TryMatchPrefix(token, "py-", out s) && TryParseSpacing(s, out float py))
        {
            v.Padding = new Edges(py, v.Padding.Right, py, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingTop | StyleOverrideMask.PaddingBottom;
            return true;
        }

        if (TryMatchPrefix(token, "pt-", out s) && TryParseSpacing(s, out float pt))
        {
            v.Padding = new Edges(pt, v.Padding.Right, v.Padding.Bottom, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingTop;
            return true;
        }

        if (TryMatchPrefix(token, "pr-", out s) && TryParseSpacing(s, out float pr))
        {
            v.Padding = new Edges(v.Padding.Top, pr, v.Padding.Bottom, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingRight;
            return true;
        }

        if (TryMatchPrefix(token, "pb-", out s) && TryParseSpacing(s, out float pb))
        {
            v.Padding = new Edges(v.Padding.Top, v.Padding.Right, pb, v.Padding.Left);
            mask |= StyleOverrideMask.PaddingBottom;
            return true;
        }

        if (TryMatchPrefix(token, "pl-", out s) && TryParseSpacing(s, out float pl))
        {
            v.Padding = new Edges(v.Padding.Top, v.Padding.Right, v.Padding.Bottom, pl);
            mask |= StyleOverrideMask.PaddingLeft;
            return true;
        }

        if (TryMatchPrefix(token, "m-", out s) && TryParseSpacing(s, out float m))
        {
            v.Margin = Edges.All(m);
            mask |= StyleOverrideMask.MarginAll;
            return true;
        }

        if (TryMatchPrefix(token, "mx-", out s) && TryParseSpacing(s, out float mx))
        {
            v.Margin = new Edges(v.Margin.Top, mx, v.Margin.Bottom, mx);
            mask |= StyleOverrideMask.MarginLeft | StyleOverrideMask.MarginRight;
            return true;
        }

        if (TryMatchPrefix(token, "my-", out s) && TryParseSpacing(s, out float my))
        {
            v.Margin = new Edges(my, v.Margin.Right, my, v.Margin.Left);
            mask |= StyleOverrideMask.MarginTop | StyleOverrideMask.MarginBottom;
            return true;
        }

        if (TryMatchPrefix(token, "mt-", out s) && TryParseSpacing(s, out float mt))
        {
            v.Margin = new Edges(mt, v.Margin.Right, v.Margin.Bottom, v.Margin.Left);
            mask |= StyleOverrideMask.MarginTop;
            return true;
        }

        if (TryMatchPrefix(token, "mr-", out s) && TryParseSpacing(s, out float mr))
        {
            v.Margin = new Edges(v.Margin.Top, mr, v.Margin.Bottom, v.Margin.Left);
            mask |= StyleOverrideMask.MarginRight;
            return true;
        }

        if (TryMatchPrefix(token, "mb-", out s) && TryParseSpacing(s, out float mb))
        {
            v.Margin = new Edges(v.Margin.Top, v.Margin.Right, mb, v.Margin.Left);
            mask |= StyleOverrideMask.MarginBottom;
            return true;
        }

        if (TryMatchPrefix(token, "ml-", out s) && TryParseSpacing(s, out float ml))
        {
            v.Margin = new Edges(v.Margin.Top, v.Margin.Right, v.Margin.Bottom, ml);
            mask |= StyleOverrideMask.MarginLeft;
            return true;
        }

        if (TryMatchPrefix(token, "gap-x-", out s) && TryParseSpacing(s, out float gx))
        {
            v.GapColumn = gx;
            mask |= StyleOverrideMask.GapColumn;
            return true;
        }

        if (TryMatchPrefix(token, "gap-y-", out s) && TryParseSpacing(s, out float gy))
        {
            v.GapRow = gy;
            mask |= StyleOverrideMask.GapRow;
            return true;
        }

        if (TryMatchPrefix(token, "gap-", out s) && TryParseSpacing(s, out float g))
        {
            v.GapRow = g;
            v.GapColumn = g;
            mask |= StyleOverrideMask.GapRow | StyleOverrideMask.GapColumn;
            return true;
        }

        if (TryMatchPrefix(token, "w-", out s) && TryParseDimension(s, out Dimension wDim))
        {
            v.Width = wDim;
            mask |= StyleOverrideMask.Width;
            return true;
        }

        if (TryMatchPrefix(token, "h-", out s) && TryParseDimension(s, out Dimension hDim))
        {
            v.Height = hDim;
            mask |= StyleOverrideMask.Height;
            return true;
        }

        if (TryMatchPrefix(token, "size-", out s) && TryParseDimension(s, out Dimension szDim))
        {
            v.Width = szDim;
            v.Height = szDim;
            mask |= StyleOverrideMask.Width | StyleOverrideMask.Height;
            return true;
        }

        if (TryMatchPrefix(token, "min-w-", out s) && TryParseDimension(s, out Dimension minW))
        {
            v.MinWidth = minW;
            mask |= StyleOverrideMask.MinWidth;
            return true;
        }

        if (TryMatchPrefix(token, "min-h-", out s) && TryParseDimension(s, out Dimension minH))
        {
            v.MinHeight = minH;
            mask |= StyleOverrideMask.MinHeight;
            return true;
        }

        if (TryMatchPrefix(token, "max-w-", out s) && TryParseDimension(s, out Dimension maxW))
        {
            v.MaxWidth = maxW;
            mask |= StyleOverrideMask.MaxWidth;
            return true;
        }

        if (TryMatchPrefix(token, "max-h-", out s) && TryParseDimension(s, out Dimension maxH))
        {
            v.MaxHeight = maxH;
            mask |= StyleOverrideMask.MaxHeight;
            return true;
        }

        if (TryMatchPrefix(token, "rounded-", out s) && TryParseBracketPx(s, out float radPx) && radPx >= 0f)
        {
            v.BorderRadius = Corners.All(radPx);
            mask |= StyleOverrideMask.RadiusAll;
            return true;
        }

        if (TryMatchPrefix(token, "border-", out s) && TryParseBracketPx(s, out float bwPx) && bwPx >= 0f)
        {
            v.BorderWidth = bwPx;
            mask |= StyleOverrideMask.BorderWidth;
            return true;
        }

        return false;
    }
}
