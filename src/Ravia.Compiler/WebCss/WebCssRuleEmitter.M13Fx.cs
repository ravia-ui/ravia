using System.Globalization;
using System.Text;
using Ravia.Compiler.Styling;

namespace Ravia.Compiler.WebCss;

[Flags]
internal enum WebCssFxMediaFlags : byte
{
    None = 0,
    ReducedMotionShimmer = 1 << 0,
    ReducedTransparencyGlass = 1 << 1,
}

internal static partial class WebCssRuleEmitter
{
    internal const string TransparentLayer = "linear-gradient(transparent, transparent)";

    internal const string ComposedBgImageExpr =
        "var(--ravia-bg-shimmer), var(--ravia-bg-grain), var(--ravia-bg-fluted), var(--ravia-bg-grad)";

    internal const string ComposedBgSizeExpr =
        "var(--ravia-bg-shimmer-size, auto), auto, auto, auto";

    internal const string ComposedBgPositionExpr =
        "0 0, 0 0, 0 0, 0 0";

    private static void AppendComposedBgImageDecls(StringBuilder sb)
    {
        AppendDecl(sb, "background-image", ComposedBgImageExpr);
        AppendDecl(sb, "background-size", ComposedBgSizeExpr);
        AppendDecl(sb, "background-position", ComposedBgPositionExpr);
    }

    internal static string FormatCssSolidColor(TailwindColor color, CustomThemeModel customTheme)
    {
        if (color.IsLiteral)
        {
            uint rgb = color.LiteralRgba8 >> 8;
            return "#" + rgb.ToString("x6", CultureInfo.InvariantCulture);
        }

        if (color.CustomSlotIndex.HasValue)
        {
            string? tokenName = FindCustomSlotTokenName(color.CustomSlotIndex.Value, customTheme);
            return tokenName is not null ? $"var(--ravia-custom-{tokenName})" : "var(--ravia-surface)";
        }

        if (TryGetBuiltInCssVarName(color.ThemeEnumMember, out string builtInVar))
        {
            return $"var({builtInVar})";
        }

        return "var(--ravia-surface)";
    }

    private static bool TryBuildM13FxRule(
        string fullToken,
        string bare,
        StyleDelta d,
        CustomThemeModel customTheme,
        TailwindBreakpoint bp,
        WebCssVariantState state,
        out WebCssRuleEntry entry,
        bool emitBgLayerVars = false)
    {
        entry = default;
        if (!d.HasAnyNodeFx)
        {
            return false;
        }

        var sb = new StringBuilder(256);
        WebCssRequiredKeyframes keyframes = WebCssRequiredKeyframes.None;
        WebCssFxMediaFlags fxMedia = WebCssFxMediaFlags.None;
        byte rank = 0;

        // 1. Backdrop Liquid / Fluted Glass
        if (d.BackdropGlassCleared)
        {
            rank = 1;
            AppendDecl(sb, "--ravia-bd-blur", "0px");
            AppendDecl(sb, "--ravia-bd-sat", "1");
            AppendDecl(sb, "--ravia-bd-contrast", "1");
            AppendDecl(sb, "--ravia-glass-rim-val", "0 0 #0000");
            AppendDecl(sb, "--ravia-bg-fluted", TransparentLayer);
            AppendDecl(sb, "--ravia-glass-fallback-bg", "initial");
            AppendDecl(sb, "backdrop-filter", "none");
            AppendDecl(sb, "-webkit-backdrop-filter", "none");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
            if (emitBgLayerVars)
            {
                AppendComposedBgImageDecls(sb);
            }
        }
        else if (string.Equals(d.BackdropFxKind, "LiquidGlass", StringComparison.Ordinal))
        {
            float bevel = d.GlassParam0 ?? 14f;
            float fresnel = d.GlassParam3 ?? 0.45f;
            float blurPx = ClampFloat(bevel, 8f, 32f);
            float sat = ClampFloat(1.25f + (bevel / 64f), 1.25f, 1.75f);
            float rimAlpha = ClampFloat(fresnel * 0.7f, 0.12f, 0.65f);
            float rimInner = ClampFloat(fresnel * 0.35f, 0.08f, 0.35f);
            AppendDecl(sb, "--ravia-bd-blur", FormatPx(blurPx));
            AppendDecl(sb, "--ravia-bd-sat", FormatFloat(sat));
            AppendDecl(sb, "--ravia-bd-contrast", "1.04");
            AppendDecl(sb, "--ravia-glass-rim-val",
                $"inset 0 1px 0 0 rgba(255, 255, 255, {FormatFloat(rimAlpha)}), inset 0 0 0 1px rgba(255, 255, 255, {FormatFloat(rimInner)})");
            AppendDecl(sb, "--ravia-glass-fallback-bg", "var(--ravia-bg-solid, var(--ravia-material-fallback, var(--ravia-surface)))");
            AppendDecl(sb, "backdrop-filter", ComposedBackdropExpr);
            AppendDecl(sb, "-webkit-backdrop-filter", ComposedBackdropExpr);
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
            fxMedia |= WebCssFxMediaFlags.ReducedTransparencyGlass;
        }
        else if (string.Equals(d.BackdropFxKind, "FlutedGlass", StringComparison.Ordinal))
        {
            float freq = ClampFloat(d.GlassParam0 ?? 24f, 1f, 256f);
            float angleRad = d.GlassParam2 ?? 0f;
            float fresnel = d.GlassParam3 ?? 0.25f;
            float periodPx = ClampFloat(240f / freq, 4f, 24f);
            float halfPx = periodPx * 0.5f;
            string angleCss = Math.Abs(angleRad) > 0.7f ? "0deg" : "90deg";
            float rimAlpha = ClampFloat(fresnel * 0.8f, 0.10f, 0.45f);
            AppendDecl(sb, "--ravia-bd-blur", "10px");
            AppendDecl(sb, "--ravia-bd-sat", "1.25");
            AppendDecl(sb, "--ravia-bd-contrast", "1.02");
            AppendDecl(sb, "--ravia-glass-rim-val", $"inset 0 1px 0 0 rgba(255, 255, 255, {FormatFloat(rimAlpha)})");
            AppendDecl(sb, "--ravia-bg-fluted",
                $"repeating-linear-gradient({angleCss}, rgba(255, 255, 255, 0.1) 0px, rgba(255, 255, 255, 0.02) {FormatPx(halfPx)}, rgba(0, 0, 0, 0.06) {FormatPx(periodPx)})");
            AppendDecl(sb, "--ravia-glass-fallback-bg", "var(--ravia-bg-solid, var(--ravia-material-fallback, var(--ravia-surface)))");
            AppendDecl(sb, "backdrop-filter", ComposedBackdropExpr);
            AppendDecl(sb, "-webkit-backdrop-filter", ComposedBackdropExpr);
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
            AppendComposedBgImageDecls(sb);
            fxMedia |= WebCssFxMediaFlags.ReducedTransparencyGlass;
        }

        // 2. Analytic Gaussian Inner Shadow
        if (d.InnerShadowCleared)
        {
            rank = 1;
            AppendDecl(sb, "--ravia-inner-shadow-val", "0 0 #0000");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }
        else if (d.HasInnerShadowPreset)
        {
            string ox = FormatPx(d.InnerShadowOffsetX ?? 0f);
            string oy = FormatPx(d.InnerShadowOffsetY ?? 2f);
            string blur = FormatPx(d.InnerShadowBlur ?? 6f);
            string spread = FormatPx(d.InnerShadowSpread ?? 0f);
            AppendDecl(sb, "--ravia-inner-shadow-val",
                $"inset {ox} {oy} {blur} {spread} var(--ravia-inner-shadow-color, var(--ravia-shadow))");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }

        if (d.InnerShadowColorExplicit && d.InnerShadowColor.HasValue)
        {
            rank = 3;
            AppendDecl(sb, "--ravia-inner-shadow-color", FormatCssColor(d.InnerShadowColor.Value, customTheme));
        }

        // 3. Anti-banding IGN Dither
        if (d.DitherEnabled.HasValue)
        {
            if (!d.DitherEnabled.Value)
            {
                rank = 1;
            }

            AppendDecl(sb, "--ravia-dither", d.DitherEnabled.Value ? "1" : "0");
        }

        // 4. Procedural Film Grain (strictly 1 <image> so 4-layer stack never wraps)
        if (d.GrainCleared)
        {
            rank = 1;
            AppendDecl(sb, "--ravia-bg-grain", TransparentLayer);
            if (emitBgLayerVars)
            {
                AppendComposedBgImageDecls(sb);
            }
        }
        else if (d.GrainIntensity.HasValue)
        {
            float intensity = ClampFloat(d.GrainIntensity.Value, 0f, 1f);
            float a1 = ClampFloat(intensity * 0.65f, 0.01f, 0.45f);
            float a2 = ClampFloat(intensity * 0.55f, 0.01f, 0.40f);
            AppendDecl(sb, "--ravia-bg-grain",
                $"repeating-radial-gradient(circle at 0 0, rgba(255, 255, 255, {FormatFloat(a1)}) 0 1px, transparent 1px 2px, rgba(0, 0, 0, {FormatFloat(a2)}) 2px 3px, transparent 3px 4px)");
            AppendComposedBgImageDecls(sb);
        }

        // 5. Instanced Specular Shimmer
        if (d.ShimmerCleared)
        {
            rank = 1;
            AppendDecl(sb, "--ravia-bg-shimmer", TransparentLayer);
            AppendDecl(sb, "--ravia-bg-shimmer-size", "auto");
            AppendDecl(sb, "animation", "none");
            if (emitBgLayerVars)
            {
                AppendComposedBgImageDecls(sb);
            }
        }
        else if (d.HasShimmerPreset)
        {
            float speed = Math.Max(0.05f, d.ShimmerSpeed ?? 1f);
            float periodSec = ClampFloat(2.0f / speed, 0.2f, 20f);
            AppendDecl(sb, "--ravia-bg-shimmer",
                "linear-gradient(110deg, transparent 25%, var(--ravia-shimmer-color, rgba(255, 255, 255, 0.27)) 50%, transparent 75%)");
            AppendDecl(sb, "--ravia-bg-shimmer-size", "200% 100%");
            AppendComposedBgImageDecls(sb);
            AppendDecl(sb, "animation", $"ravia-shimmer {FormatFloat(periodSec)}s linear infinite");
            keyframes |= WebCssRequiredKeyframes.Shimmer;
            fxMedia |= WebCssFxMediaFlags.ReducedMotionShimmer;
        }

        if (d.ShimmerColorExplicit && d.ShimmerColor.HasValue)
        {
            rank = 3;
            AppendDecl(sb, "--ravia-shimmer-color", FormatCssColor(d.ShimmerColor.Value, customTheme));
        }

        // 6. Outer SDF Ring Glow
        if (d.RingGlowCleared)
        {
            rank = 1;
            AppendDecl(sb, "--ravia-ring-glow-val", "0 0 #0000");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }
        else if (d.HasRingGlowPreset)
        {
            float radius = d.RingGlowRadiusPx ?? 8f;
            float intensity = d.RingGlowIntensity ?? 1f;
            float spread = Math.Max(1f, (float)Math.Round(radius * 0.25f * intensity));
            AppendDecl(sb, "--ravia-ring-glow-val",
                $"0 0 {FormatPx(radius)} {FormatPx(spread)} var(--ravia-ring-glow-color, var(--ravia-focus-ring))");
            AppendDecl(sb, "box-shadow", ComposedBoxShadowExpr);
        }

        if (d.RingGlowColorExplicit && d.RingGlowColor.HasValue)
        {
            rank = 3;
            AppendDecl(sb, "--ravia-ring-glow-color", FormatCssColor(d.RingGlowColor.Value, customTheme));
        }

        _ = bare;
        if (sb.Length == 0)
        {
            return false;
        }

        entry = new WebCssRuleEntry(fullToken, bp, state, rank, sb.ToString(), keyframes, fxMedia);
        return true;
    }

    private static float ClampFloat(float value, float min, float max) =>
        value < min ? min : (value > max ? max : value);
}
