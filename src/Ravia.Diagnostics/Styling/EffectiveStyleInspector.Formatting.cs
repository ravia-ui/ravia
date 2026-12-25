using System.Globalization;

namespace Ravia.Diagnostics;

public static partial class EffectiveStyleInspector
{
    private static string FormatOriginBucketLabel(
        StyleOrigin origin,
        StyleConditionBucket state,
        StyleBreakpointBucket breakpoint) =>
        $"{origin} ({state}/{breakpoint})";

    private static string FormatPx(float value) =>
        string.Create(CultureInfo.InvariantCulture, $"{(float.IsFinite(value) ? value : 0f):0.##}px");

    private static string FormatFloat(float value) =>
        string.Create(CultureInfo.InvariantCulture, $"{(float.IsFinite(value) ? value : 0f):0.##}");

    private static string FormatUInt(uint value) =>
        value.ToString(CultureInfo.InvariantCulture);

    private static string FormatDimension(Dimension dim) => dim.Unit switch
    {
        DimensionUnit.Pixels => FormatPx(dim.Value),
        DimensionUnit.Percent => string.Create(CultureInfo.InvariantCulture, $"{(float.IsFinite(dim.Value) ? dim.Value : 0f):0.##}%"),
        _ => "auto",
    };

    private static string FormatColorToken(ColorToken token, in ThemePalette palette)
    {
        if (!token.IsVisible)
        {
            return "transparent";
        }

        if (token.IsLiteral)
        {
            uint rgba = token.LiteralRgba8;
            return (rgba & 0xFFu) == 0xFFu
                ? string.Create(CultureInfo.InvariantCulture, $"#{(rgba >> 8) & 0xFFFFFFu:X6}")
                : string.Create(CultureInfo.InvariantCulture, $"#{rgba:X8}");
        }

        string slug = FormatThemeColorSlug((ThemeColorId)token.PaletteIndex);
        ThemeColorRgba resolved = palette.Resolve(token);
        uint resolvedHex = resolved.ToHexRgba();
        if (token.HasThemeAlphaScale)
        {
            int pct = (int)MathF.Round(((token.LiteralRgba8 & ColorToken.ThemeAlphaMask) / 255f) * 100f);
            return string.Create(CultureInfo.InvariantCulture, $"var(--color-{slug})/{pct}% -> #{resolvedHex:X8}");
        }

        return string.Create(CultureInfo.InvariantCulture, $"var(--color-{slug}) -> #{resolvedHex:X8}");
    }

    private static string FormatThemeColorSlug(ThemeColorId id) => id switch
    {
        ThemeColorId.Transparent => "transparent",
        ThemeColorId.AppBackground => "app-bg",
        ThemeColorId.Surface => "surface",
        ThemeColorId.SurfaceElevated => "surface-elevated",
        ThemeColorId.BorderSubtle => "border-subtle",
        ThemeColorId.BorderStrong => "border-strong",
        ThemeColorId.TextPrimary => "text-primary",
        ThemeColorId.TextSecondary => "text-secondary",
        ThemeColorId.TextMuted => "text-muted",
        ThemeColorId.Accent => "accent",
        ThemeColorId.AccentMuted => "accent-muted",
        ThemeColorId.StatusSuccess => "status-success",
        ThemeColorId.Shadow => "shadow",
        ThemeColorId.BadgeBackground => "badge-bg",
        ThemeColorId.BadgeBorder => "badge-border",
        ThemeColorId.BadgeText => "badge-text",
        ThemeColorId.AccentHover => "accent-hover",
        ThemeColorId.AccentPressed => "accent-pressed",
        ThemeColorId.SurfaceHover => "surface-hover",
        ThemeColorId.FocusRing => "focus-ring",
        ThemeColorId.Danger => "danger",
        ThemeColorId.Warning => "warning",
        ThemeColorId.Selection => "selection",
        ThemeColorId.ScrollbarThumb => "scrollbar-thumb",
        _ => string.Create(CultureInfo.InvariantCulture, $"slot-{(ushort)id}"),
    };

    private static string FormatOuterShadow(in Style effective, in Style stepValues, bool cleared, in ThemePalette palette)
    {
        if (cleared)
        {
            return "none (cleared)";
        }

        Style src = effective.ShadowBlur > 0f || effective.ShadowColor.IsVisible ? effective : stepValues;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{FormatPx(src.ShadowOffsetX)} {FormatPx(src.ShadowOffsetY)} {FormatPx(src.ShadowBlur)} {FormatPx(src.ShadowSpread)} {FormatColorToken(src.ShadowColor, in palette)}");
    }

    private static string FormatTransformOrigin(float ox, float oy) =>
        string.Create(CultureInfo.InvariantCulture, $"{(ox * 100f):0.#}% {(oy * 100f):0.#}%");

    private static string FormatRotation(float radians)
    {
        float deg = radians * (180f / MathF.PI);
        return string.Create(CultureInfo.InvariantCulture, $"{(float.IsFinite(deg) ? deg : 0f):0.##}deg");
    }

    private static string FormatGridLayout(in Style s)
    {
        if (!s.IsGrid)
        {
            return "none (flex)";
        }

        return s.IsGridAutoFit
            ? string.Create(CultureInfo.InvariantCulture, $"repeat(auto-fit, minmax({FormatPx(s.GridAutoFitMinPx)}, 1fr))")
            : string.Create(CultureInfo.InvariantCulture, $"repeat({s.GridColumns}, minmax(0, 1fr))");
    }

    private static string FormatGridSpan(byte span) =>
        span == 0 ? "auto" : string.Create(CultureInfo.InvariantCulture, $"span {span}");

    private static string FormatGradient(in GradientSpec g, in ThemePalette palette)
    {
        if (!g.IsActive)
        {
            return "none";
        }

        string c0 = FormatColorToken(g.Stop0, in palette);
        string c1 = FormatColorToken(g.Stop1, in palette);
        if (g.Kind == GradientKind.Linear)
        {
            float deg = g.Param0 * (180f / MathF.PI);
            return g.StopCount == 3
                ? string.Create(CultureInfo.InvariantCulture, $"linear-gradient({deg:0.#}deg, {c0}, {c1}, {FormatColorToken(g.Stop2, in palette)})")
                : string.Create(CultureInfo.InvariantCulture, $"linear-gradient({deg:0.#}deg, {c0}, {c1})");
        }

        return g.StopCount == 3
            ? $"radial-gradient({c0}, {c1}, {FormatColorToken(g.Stop2, in palette)})"
            : $"radial-gradient({c0}, {c1})";
    }

    private static string FormatBackdropBlur(in NodeEffectPatch eff, in ThemePalette palette)
    {
        string blurPart = string.Create(CultureInfo.InvariantCulture, $"backdrop-blur({FormatPx(eff.BackdropBlurPx)})");
        if ((eff.Mask & NodeEffectPatchMask.BackdropSaturation) != 0)
        {
            blurPart += string.Create(CultureInfo.InvariantCulture, $" saturate({eff.BackdropSaturation:0.##})");
        }

        if ((eff.Mask & NodeEffectPatchMask.BackdropFallbackColor) != 0 && eff.BackdropFallbackColor.IsVisible)
        {
            blurPart += $" fallback={FormatColorToken(eff.BackdropFallbackColor, in palette)}";
        }

        return blurPart;
    }

    private static string FormatRing(in ExtraShadow ring, in ThemePalette palette) =>
        string.Create(CultureInfo.InvariantCulture, $"{FormatPx(ring.SpreadPx)} {FormatColorToken(ring.Color, in palette)}");

    private static string FormatBackdropGlass(in NodeFxPatch fx)
    {
        if (fx.BackdropFxKind == GpuFxKind.FlutedGlass)
        {
            return string.Create(
                CultureInfo.InvariantCulture,
                $"fluted-glass(freq={fx.GlassParam0:0.##}, amp={fx.GlassParam1:0.##}, angle={fx.GlassParam2:0.##}rad)");
        }

        return string.Create(
            CultureInfo.InvariantCulture,
            $"liquid-glass(bevel={FormatPx(fx.GlassParam0)}, refract={fx.GlassParam1:0.##}, disp={fx.GlassParam2:0.##}, fresnel={fx.GlassParam3:0.##})");
    }

    private static string FormatInnerShadow(in InnerShadow s, in ThemePalette palette) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"inner-shadow({FormatPx(s.OffsetX)} {FormatPx(s.OffsetY)} {FormatPx(s.BlurPx)} {FormatPx(s.SpreadPx)} {FormatColorToken(s.Color, in palette)})");

    private static string FormatShimmer(in NodeFxPatch fx, in ThemePalette palette) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"shimmer(speed={fx.ShimmerSpeed:0.##}x, color={FormatColorToken(fx.ShimmerColor, in palette)})");

    private static string FormatRingGlow(in NodeFxPatch fx, in ThemePalette palette) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"ring-glow(radius={FormatPx(fx.RingGlowRadiusPx)}, intensity={fx.RingGlowIntensity:0.##}, color={FormatColorToken(fx.RingGlowColor, in palette)})");

    private static string FormatFlexDirection(FlexDirection d) => d switch
    {
        FlexDirection.Row => "row",
        FlexDirection.Column => "column",
        FlexDirection.RowReverse => "row-reverse",
        FlexDirection.ColumnReverse => "column-reverse",
        _ => d.ToString(),
    };

    private static string FormatJustifyContent(JustifyContent j) => j switch
    {
        JustifyContent.FlexStart => "flex-start",
        JustifyContent.FlexEnd => "flex-end",
        JustifyContent.Center => "center",
        JustifyContent.SpaceBetween => "space-between",
        JustifyContent.SpaceAround => "space-around",
        JustifyContent.SpaceEvenly => "space-evenly",
        _ => j.ToString(),
    };

    private static string FormatAlignItems(AlignItems a) => a switch
    {
        AlignItems.Stretch => "stretch",
        AlignItems.FlexStart => "flex-start",
        AlignItems.FlexEnd => "flex-end",
        AlignItems.Center => "center",
        _ => a.ToString(),
    };

    private static string FormatFlexWrap(FlexWrap w) => w switch
    {
        FlexWrap.NoWrap => "nowrap",
        FlexWrap.Wrap => "wrap",
        FlexWrap.WrapReverse => "wrap-reverse",
        _ => w.ToString(),
    };

    private static string FormatPositionMode(PositionMode p) => p switch
    {
        PositionMode.Relative => "relative",
        PositionMode.Absolute => "absolute",
        _ => p.ToString(),
    };

    private static string FormatOverflowMode(OverflowMode o) => o switch
    {
        OverflowMode.Visible => "visible",
        OverflowMode.Clip => "clip",
        OverflowMode.Scroll => "scroll",
        _ => o.ToString(),
    };

    private static string FormatOverflowAxis(OverflowAxis o) => o switch
    {
        OverflowAxis.Inherit => "inherit",
        OverflowAxis.Visible => "visible",
        OverflowAxis.Clip => "clip",
        OverflowAxis.Scroll => "scroll",
        _ => o.ToString(),
    };

    private static string FormatImageFit(ImageFit fit) => fit switch
    {
        ImageFit.Fill => "fill",
        ImageFit.Cover => "cover",
        ImageFit.Contain => "contain",
        ImageFit.None => "none",
        _ => fit.ToString(),
    };

    private static string FormatAspectRatioPreset(AspectRatioPreset preset) => preset switch
    {
        AspectRatioPreset.Square => "1/1",
        AspectRatioPreset.Video => "16/9",
        AspectRatioPreset.Photo => "4/3",
        AspectRatioPreset.Portrait => "9/16",
        _ => "auto",
    };

    private static string FormatTextAlign(TextAlign align) => align switch
    {
        TextAlign.Start => "start",
        TextAlign.Center => "center",
        TextAlign.End => "end",
        _ => align.ToString(),
    };

    private static string FormatTextOverflow(TextOverflow ov) => ov switch
    {
        TextOverflow.Ellipsis => "ellipsis",
        TextOverflow.Fade => "fade",
        _ => "clip",
    };

    private static string FormatTextDirection(TextDirection dir) => dir switch
    {
        TextDirection.Ltr => "ltr",
        TextDirection.Rtl => "rtl",
        TextDirection.Auto => "auto",
        _ => "inherit",
    };

    private static string FormatCursorStyle(CursorStyle cursor) => cursor switch
    {
        CursorStyle.Auto => "auto",
        CursorStyle.Default => "default",
        CursorStyle.Pointer => "pointer",
        CursorStyle.Text => "text",
        CursorStyle.Grab => "grab",
        CursorStyle.Grabbing => "grabbing",
        CursorStyle.Move => "move",
        CursorStyle.Crosshair => "crosshair",
        CursorStyle.NotAllowed => "not-allowed",
        CursorStyle.ResizeEw => "ew-resize",
        CursorStyle.ResizeNs => "ns-resize",
        CursorStyle.ResizeNwse => "nwse-resize",
        CursorStyle.ResizeNesw => "nesw-resize",
        _ => "auto",
    };
}
