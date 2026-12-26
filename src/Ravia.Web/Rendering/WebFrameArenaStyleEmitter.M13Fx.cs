namespace Ravia.Web;

internal static partial class WebFrameArenaStyleEmitter
{
    private static void AppendUnifiedShadowsAndM13Fx(
        WebNodeTree tree,
        FrameArena arena,
        uint nodeIndex,
        in ElementNode el,
        in AccessibilityPreferences prefs)
    {
        ref readonly Style s = ref el.Style;
        RenderCapabilities caps = arena.ActiveCapabilities;
        bool hasNodeEffect = arena.TryGetNodeEffect(nodeIndex, out NodeEffectExt fx);
        ReadOnlySpan<GpuFxDescriptor> fxs = hasNodeEffect ? arena.GetNodeFxDescriptors(nodeIndex) : ReadOnlySpan<GpuFxDescriptor>.Empty;
        ReadOnlySpan<InnerShadow> innerShadows = hasNodeEffect && (caps & RenderCapabilities.InnerShadow) != 0
            ? arena.GetNodeInnerShadows(nodeIndex)
            : ReadOnlySpan<InnerShadow>.Empty;

        GpuFxKind activeGlassKind = GpuFxKind.None;
        GpuFxDescriptor glassDesc = default;
        bool hasMeshDesc = false;
        GpuFxDescriptor meshDesc = default;
        bool hasGrainDesc = false;
        float grainIntensity = 0f;
        bool hasShimmerDesc = false;
        GpuFxDescriptor shimmerDesc = default;
        bool hasRingGlowDesc = false;
        GpuFxDescriptor ringGlowDesc = default;
        bool hasProceduralDesc = false;
        GpuFxDescriptor proceduralDesc = default;

        for (int i = 0; i < fxs.Length; i++)
        {
            GpuFxDescriptor d = fxs[i];
            switch (d.Kind)
            {
                case GpuFxKind.LiquidGlass:
                    activeGlassKind = GpuFxKind.LiquidGlass;
                    glassDesc = d;
                    if (!hasGrainDesc && (d.Flags & GpuFxFlags.Grain) != 0 && d.Seed > 1e-4f)
                    {
                        hasGrainDesc = true;
                        grainIntensity = d.Seed;
                    }

                    break;
                case GpuFxKind.FlutedGlass:
                    activeGlassKind = GpuFxKind.FlutedGlass;
                    glassDesc = d;
                    break;
                case GpuFxKind.MeshGradient:
                    hasMeshDesc = true;
                    meshDesc = d;
                    break;
                case GpuFxKind.DitherGrain:
                    if ((d.Flags & GpuFxFlags.Grain) != 0 && d.Param3 > 1e-4f)
                    {
                        hasGrainDesc = true;
                        grainIntensity = d.Param3;
                    }

                    break;
                case GpuFxKind.Shimmer:
                    hasShimmerDesc = true;
                    shimmerDesc = d;
                    break;
                case GpuFxKind.RingGlow:
                    hasRingGlowDesc = true;
                    ringGlowDesc = d;
                    break;
                default:
                    if ((byte)d.Kind >= (byte)GpuFxKind.LiquidMetal)
                    {
                        hasProceduralDesc = true;
                        proceduralDesc = d;
                    }

                    break;
            }
        }

        bool glassEnabled = activeGlassKind != GpuFxKind.None &&
            FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.LiquidGlass);
        bool activeLiquid = glassEnabled && activeGlassKind == GpuFxKind.LiquidGlass;
        bool activeFluted = glassEnabled && activeGlassKind == GpuFxKind.FlutedGlass;
        bool hasExplicitM6cBlur = hasNodeEffect &&
            (fx.BackdropBlurPx > 1e-3f ||
             ((fx.Flags & NodeEffectFlags.HasBackdropSaturation) != 0 && MathF.Abs(fx.BackdropSaturation - 1f) > 1e-3f));
        bool blurEnabled = hasExplicitM6cBlur &&
            (fx.Flags & NodeEffectFlags.BackdropActive) != 0 &&
            (fx.Flags & NodeEffectFlags.BackdropFallbackSolid) == 0 &&
            FxFallbackPolicy.IsBackdropEffectEnabled(in prefs, caps, RenderCapabilities.BackdropBlur);

        // If any backdrop glass/blur is requested but degraded/disabled, emit an opaque fallback fill so content stays readable.
        bool backdropRequested = activeGlassKind != GpuFxKind.None ||
            (hasNodeEffect && (fx.Flags & NodeEffectFlags.BackdropActive) != 0);
        if (backdropRequested && !glassEnabled && !blurEnabled)
        {
            ColorToken fallbackFill = FxFallbackPolicy.ResolveFallbackFill(
                hasNodeEffect ? fx.BackdropFallbackColor : ColorToken.Transparent,
                s.Background,
                ColorToken.FromTheme(ThemeColorId.Surface),
                in arena.ActivePalette);
            _ = tree.AppendUtf8("background-color:"u8);
            AppendColorToken(tree, fallbackFill, fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(";"u8);
        }

        // 1. Unified single box-shadow: outer Style.Shadow + M6c ExtraShadows + M13 InnerShadows + RingGlow + Glass Fresnel rim.
        AppendUnifiedBoxShadow(tree, arena, in s, hasNodeEffect, in fx, innerShadows, hasRingGlowDesc, in ringGlowDesc, glassEnabled, in glassDesc);

        // 2. Backdrop-filter (M6c blur/saturation + M13 Liquid/Fluted Glass).
        if (glassEnabled || blurEnabled)
        {
            float blurPx = blurEnabled && fx.BackdropBlurPx > 0f
                ? fx.BackdropBlurPx
                : (activeLiquid ? Math.Clamp(glassDesc.Param0, 8f, 32f) : (activeFluted ? 10f : 0f));
            float sat = blurEnabled && (fx.Flags & NodeEffectFlags.HasBackdropSaturation) != 0
                ? fx.BackdropSaturation
                : (activeLiquid ? Math.Clamp(1.25f + (glassDesc.Param0 / 64f), 1.25f, 1.75f) : (activeFluted ? 1.25f : 1f));
            if (blurPx > 0f || MathF.Abs(sat - 1f) > 1e-3f)
            {
                _ = tree.AppendUtf8("backdrop-filter:blur("u8);
                tree.AppendFloatUtf8(blurPx);
                _ = tree.AppendUtf8("px) saturate("u8);
                tree.AppendFloatUtf8(sat);
                _ = tree.AppendUtf8(");-webkit-backdrop-filter:blur("u8);
                tree.AppendFloatUtf8(blurPx);
                _ = tree.AppendUtf8("px) saturate("u8);
                tree.AppendFloatUtf8(sat);
                _ = tree.AppendUtf8(");"u8);
            }
        }

        // 3. Foreground subtree blur (M6c).
        if (hasNodeEffect && fx.ForegroundBlurPx > 0f && (caps & RenderCapabilities.BackdropBlur) != 0)
        {
            _ = tree.AppendUtf8("filter:blur("u8);
            tree.AppendFloatUtf8(fx.ForegroundBlurPx);
            _ = tree.AppendUtf8("px);"u8);
        }

        // 4. Unified single 4-layer background-image: Shimmer + Grain + FlutedGlass + MeshGradient / Procedural fallback.
        bool shimmerCap = hasShimmerDesc && (caps & RenderCapabilities.ShimmerAndBeam) != 0;
        bool shimmerAnimate = shimmerCap && FxFallbackPolicy.ShouldAnimateFx(in prefs, caps, RenderCapabilities.ShimmerAndBeam, shimmerDesc.Intensity);
        bool grainEnabled = hasGrainDesc && (caps & RenderCapabilities.DitherAndGrain) != 0;
        bool flutedEnabled = activeFluted;
        bool meshEnabled = hasMeshDesc && (caps & RenderCapabilities.MeshGradient) != 0;
        bool proceduralEnabled = hasProceduralDesc && (caps & RenderCapabilities.ProceduralFx) != 0;

        if (shimmerCap || grainEnabled || flutedEnabled || meshEnabled || proceduralEnabled)
        {
            AppendUnifiedBackgroundImage(
                tree,
                arena,
                shimmerCap,
                shimmerAnimate,
                in shimmerDesc,
                grainEnabled,
                grainIntensity,
                flutedEnabled,
                in glassDesc,
                meshEnabled,
                in meshDesc,
                proceduralEnabled,
                in proceduralDesc);
        }
        else if (hasProceduralDesc && proceduralDesc.Color0.IsVisible && !s.Background.IsVisible)
        {
            // Capability-disabled Tier-2 procedural FX falls back to readable solid tint.
            ColorToken procFallback = FxFallbackPolicy.ResolveFallbackFill(
                proceduralDesc.Color0,
                s.Background,
                ColorToken.FromTheme(ThemeColorId.Surface),
                in arena.ActivePalette);
            _ = tree.AppendUtf8("background-color:"u8);
            AppendColorToken(tree, procFallback, fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(";"u8);
        }
    }

    private static void AppendUnifiedBoxShadow(
        WebNodeTree tree,
        FrameArena arena,
        in Style s,
        bool hasNodeEffect,
        in NodeEffectExt fx,
        ReadOnlySpan<InnerShadow> innerShadows,
        bool hasRingGlow,
        in GpuFxDescriptor ringGlow,
        bool glassEnabled,
        in GpuFxDescriptor glassDesc)
    {
        bool hasPrimaryOuter = s.ShadowColor.IsVisible &&
            (s.ShadowBlur > 0f || MathF.Abs(s.ShadowOffsetX) > 0.01f || MathF.Abs(s.ShadowOffsetY) > 0.01f || MathF.Abs(s.ShadowSpread) > 0.01f);
        ReadOnlySpan<ExtraShadow> allExtra = hasNodeEffect && fx.ExtraShadowCount > 0 ? arena.ActiveExtraShadows : ReadOnlySpan<ExtraShadow>.Empty;
        int extraStart = hasNodeEffect ? fx.ExtraShadowStart : 0;
        int extraCount = hasNodeEffect && (uint)extraStart + fx.ExtraShadowCount <= (uint)allExtra.Length ? fx.ExtraShadowCount : 0;
        bool hasGlassRim = glassEnabled && (glassDesc.Flags & GpuFxFlags.FresnelRim) != 0 && glassDesc.Param3 > 1e-3f;

        if (!hasPrimaryOuter && extraCount == 0 && innerShadows.IsEmpty && !hasRingGlow && !hasGlassRim)
        {
            return;
        }

        bool first = true;

        if (hasRingGlow)
        {
            BeginShadowEntry(tree, ref first);
            float radius = MathF.Max(0f, ringGlow.Param0);
            float spread = MathF.Max(1f, MathF.Round(radius * 0.25f * MathF.Max(0.25f, ringGlow.Intensity)));
            _ = tree.AppendUtf8("0 0 "u8);
            tree.AppendFloatUtf8(radius);
            _ = tree.AppendUtf8("px "u8);
            tree.AppendFloatUtf8(spread);
            _ = tree.AppendUtf8("px "u8);
            AppendColorToken(tree, ringGlow.Color0.IsVisible ? ringGlow.Color0 : ColorToken.FromTheme(ThemeColorId.FocusRing), fallbackSurfaceForUnknownSlot: false, arena);
        }

        if (hasPrimaryOuter)
        {
            BeginShadowEntry(tree, ref first);
            AppendShadowSegment(tree, arena, isInset: false, s.ShadowOffsetX, s.ShadowOffsetY, MathF.Max(0f, s.ShadowBlur), s.ShadowSpread, s.ShadowColor);
        }

        for (int i = 0; i < extraCount; i++)
        {
            ExtraShadow es = allExtra[extraStart + i];
            if (!es.Color.IsVisible) continue;
            BeginShadowEntry(tree, ref first);
            AppendShadowSegment(tree, arena, isInset: false, es.OffsetX, es.OffsetY, MathF.Max(0f, es.BlurPx), es.SpreadPx, es.Color);
        }

        for (int i = 0; i < innerShadows.Length; i++)
        {
            InnerShadow ins = innerShadows[i];
            if (!ins.Color.IsVisible) continue;
            BeginShadowEntry(tree, ref first);
            AppendShadowSegment(tree, arena, isInset: true, ins.OffsetX, ins.OffsetY, MathF.Max(0f, ins.BlurPx), ins.SpreadPx, ins.Color);
        }

        if (hasGlassRim)
        {
            BeginShadowEntry(tree, ref first);
            float rimAlpha = Math.Clamp(glassDesc.Param3 * 0.7f, 0.12f, 0.65f);
            _ = tree.AppendUtf8("inset 0 1px 0 0 rgba(255,255,255,"u8);
            tree.AppendFloatUtf8(rimAlpha);
            _ = tree.AppendUtf8(")"u8);
        }

        if (!first)
        {
            _ = tree.AppendUtf8(";"u8);
        }
    }

    private static void BeginShadowEntry(WebNodeTree tree, ref bool first)
    {
        if (first)
        {
            _ = tree.AppendUtf8("box-shadow:"u8);
            first = false;
        }
        else
        {
            _ = tree.AppendUtf8(","u8);
        }
    }

    private static void AppendShadowSegment(
        WebNodeTree tree,
        FrameArena arena,
        bool isInset,
        float ox,
        float oy,
        float blur,
        float spread,
        ColorToken color)
    {
        if (isInset) _ = tree.AppendUtf8("inset "u8);
        tree.AppendFloatUtf8(ox);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(oy);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(blur);
        _ = tree.AppendUtf8("px "u8);
        tree.AppendFloatUtf8(spread);
        _ = tree.AppendUtf8("px "u8);
        AppendColorToken(tree, color, fallbackSurfaceForUnknownSlot: false, arena);
    }

    private static void AppendUnifiedBackgroundImage(
        WebNodeTree tree,
        FrameArena arena,
        bool shimmerCap,
        bool shimmerAnimate,
        in GpuFxDescriptor shimmerDesc,
        bool grainEnabled,
        float grainIntensity,
        bool flutedEnabled,
        in GpuFxDescriptor glassDesc,
        bool meshEnabled,
        in GpuFxDescriptor meshDesc,
        bool proceduralEnabled,
        in GpuFxDescriptor proceduralDesc)
    {
        _ = tree.AppendUtf8("background-image:"u8);

        // Layer 1: Shimmer
        if (shimmerCap)
        {
            _ = tree.AppendUtf8("linear-gradient(110deg,transparent 25%,"u8);
            AppendColorToken(tree, shimmerDesc.Color0.IsVisible ? shimmerDesc.Color0 : ColorToken.FromHexRgba(0xFFFFFF44u), fallbackSurfaceForUnknownSlot: false, arena);
            _ = tree.AppendUtf8(" 50%,transparent 75%),"u8);
        }
        else
        {
            _ = tree.AppendUtf8("linear-gradient(transparent,transparent),"u8);
        }

        // Layer 2: Film grain (strictly 1 <image>)
        if (grainEnabled)
        {
            float a1 = Math.Clamp(grainIntensity * 0.65f, 0.01f, 0.45f);
            float a2 = Math.Clamp(grainIntensity * 0.55f, 0.01f, 0.40f);
            _ = tree.AppendUtf8("repeating-radial-gradient(circle at 0 0,rgba(255,255,255,"u8);
            tree.AppendFloatUtf8(a1);
            _ = tree.AppendUtf8(") 0 1px,transparent 1px 2px,rgba(0,0,0,"u8);
            tree.AppendFloatUtf8(a2);
            _ = tree.AppendUtf8(") 2px 3px,transparent 3px 4px),"u8);
        }
        else
        {
            _ = tree.AppendUtf8("linear-gradient(transparent,transparent),"u8);
        }

        // Layer 3: Fluted glass stripes
        if (flutedEnabled)
        {
            float periodPx = Math.Clamp(240f / MathF.Max(1f, glassDesc.Param0), 4f, 24f);
            float halfPx = periodPx * 0.5f;
            _ = tree.AppendUtf8(MathF.Abs(glassDesc.Param2) > 0.7f
                ? "repeating-linear-gradient(0deg,rgba(255,255,255,0.1) 0px,rgba(255,255,255,0.02) "u8
                : "repeating-linear-gradient(90deg,rgba(255,255,255,0.1) 0px,rgba(255,255,255,0.02) "u8);
            tree.AppendFloatUtf8(halfPx);
            _ = tree.AppendUtf8("px,rgba(0,0,0,0.06) "u8);
            tree.AppendFloatUtf8(periodPx);
            _ = tree.AppendUtf8("px),"u8);
        }
        else
        {
            _ = tree.AppendUtf8("linear-gradient(transparent,transparent),"u8);
        }

        // Layer 4: 2D Mesh Gradient (multi-radial CSS approximation) or Tier-2 procedural FX gradient fallback
        if (meshEnabled)
        {
            // Keep Layer 4 as a single conic/linear/radial gradient image so the 4-layer stack stays strictly 4-for-4.
            _ = tree.AppendUtf8("conic-gradient(from 315deg at 50% 50%,"u8);
            AppendColorToken(tree, meshDesc.Color0, fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(" 0deg,"u8);
            AppendColorToken(tree, meshDesc.Color1, fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(" 90deg,"u8);
            AppendColorToken(tree, meshDesc.Color2, fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(" 180deg,"u8);
            AppendColorToken(tree, meshDesc.Color3, fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(" 270deg,"u8);
            AppendColorToken(tree, meshDesc.Color0, fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(" 360deg)"u8);
        }
        else if (proceduralEnabled)
        {
            _ = tree.AppendUtf8("radial-gradient(circle at 30% 30%,"u8);
            AppendColorToken(tree, proceduralDesc.Color0.IsVisible ? proceduralDesc.Color0 : ColorToken.FromTheme(ThemeColorId.Accent), fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(","u8);
            AppendColorToken(tree, proceduralDesc.Color1.IsVisible ? proceduralDesc.Color1 : ColorToken.FromTheme(ThemeColorId.Surface), fallbackSurfaceForUnknownSlot: true, arena);
            _ = tree.AppendUtf8(")"u8);
        }
        else
        {
            _ = tree.AppendUtf8("linear-gradient(transparent,transparent)"u8);
        }

        _ = tree.AppendUtf8(";background-size:"u8);
        _ = tree.AppendUtf8(shimmerCap ? "200% 100%,auto,auto,auto;"u8 : "auto,auto,auto,auto;"u8);
        _ = tree.AppendUtf8(shimmerCap && !shimmerAnimate
            ? "background-position:50% 0,0 0,0 0,0 0;"u8
            : "background-position:0 0,0 0,0 0,0 0;"u8);

        if (shimmerAnimate)
        {
            float speed = MathF.Max(0.05f, shimmerDesc.Param2);
            float periodSec = Math.Clamp(2.0f / speed, 0.2f, 20f);
            _ = tree.AppendUtf8("animation:ravia-shimmer "u8);
            tree.AppendFloatUtf8(periodSec);
            _ = tree.AppendUtf8("s linear infinite;"u8);
        }
    }
}
