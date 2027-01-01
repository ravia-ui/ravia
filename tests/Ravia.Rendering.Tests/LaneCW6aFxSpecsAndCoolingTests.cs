using System.Runtime.CompilerServices;
using Ravia.Fx;
using Ravia.Testing;
using Xunit;

namespace Ravia.Rendering.Tests;

public sealed class LaneCW6aFxSpecsAndCoolingTests
{
    private static void RenderFrame(ComponentHost host, FrameArena arena, ComponentId root, bool isHtmlFallback = false)
    {
        host.BeginRenderFrame();
        FrameBuilder b = arena.BeginFrame(800f, 600f, 1f);
        if (isHtmlFallback)
        {
            b.SetHtmlFallback(true);
        }

        b.AttachContext(default, host);
        host.RenderRoot(ref b, root);
        host.PruneUnvisitedChildren();
    }

    // ───────────────────────────── Must-Fail #1 ─────────────────────────────
    [Fact]
    public void MustFail1_All13ProceduralAnd5CoreFxSpecs_MatchWgslPackingDefaultsAndZeroBoxingEquality()
    {
        Assert.Equal(76, Unsafe.SizeOf<FxSpec>());
        Assert.False(RuntimeHelpers.IsReferenceOrContainsReferences<FxSpec>());
        Assert.False(FxSpec.None.IsActive);
        Assert.Equal(RenderCapabilities.None, FxSpec.None.RequiredCapability);
        Assert.Equal(
            RenderCapabilities.BackdropBlur | RenderCapabilities.LiquidGlass | RenderCapabilities.MeshGradient |
            RenderCapabilities.DitherAndGrain | RenderCapabilities.InnerShadow | RenderCapabilities.ShimmerAndBeam |
            RenderCapabilities.ProceduralFx | RenderCapabilities.SdfLighting,
            RaviaFx.RequiredCapabilities);

        // 13 Procedural specs: verify discriminant, capability, defaults, and animation flags.
        FxSpec liquidMetal = FxSpec.LiquidMetal();
        Assert.Equal(GpuFxKind.LiquidMetal, liquidMetal.Kind);
        Assert.Equal(RenderCapabilities.ProceduralFx, liquidMetal.RequiredCapability);
        Assert.True(liquidMetal.IsTimeVarying);
        Assert.Equal(2.0f, liquidMetal.Descriptor.Param0);
        Assert.Equal(1.0f, liquidMetal.Descriptor.Param1);
        Assert.Equal(0.6f, liquidMetal.Descriptor.Param2);
        Assert.Equal(0.85f, liquidMetal.Descriptor.Param3);

        FxSpec aurora = FxSpec.Aurora();
        Assert.Equal(GpuFxKind.Aurora, aurora.Kind);
        Assert.True(aurora.IsTimeVarying);
        Assert.Equal(1.8f, aurora.Descriptor.Param0);
        Assert.Equal(0.6f, aurora.Descriptor.Param1);
        Assert.Equal(0.5f, aurora.Descriptor.Param2);
        Assert.Equal(0.5f, aurora.Descriptor.Param3);

        FxSpec metaballs = FxSpec.Metaballs(count: 12); // clamped to 8
        Assert.Equal(GpuFxKind.Metaballs, metaballs.Kind);
        Assert.Equal(8f, metaballs.Descriptor.Param0);
        Assert.True(metaballs.IsTimeVarying);

        FxSpec voronoi = FxSpec.Voronoi();
        Assert.Equal(GpuFxKind.Voronoi, voronoi.Kind);
        Assert.Equal(5.0f, voronoi.Descriptor.Param0);
        Assert.True(voronoi.IsTimeVarying);

        FxSpec swirl = FxSpec.Swirl();
        Assert.Equal(GpuFxKind.Swirl, swirl.Kind);
        Assert.Equal(3.5f, swirl.Descriptor.Param0);
        Assert.True(swirl.IsTimeVarying);

        FxSpec waves = FxSpec.Waves(layers: 9); // clamped to 5
        Assert.Equal(GpuFxKind.Waves, waves.Kind);
        Assert.Equal(5f, waves.Descriptor.Param3);
        Assert.True(waves.IsTimeVarying);

        // Static procedural shaders: Halftone & Plastic (0 idle ticks) + nz(angle, 0.785) guard for 0 rad!
        FxSpec halftoneZeroAngle = FxSpec.Halftone(angleRadians: 0f);
        Assert.Equal(GpuFxKind.Halftone, halftoneZeroAngle.Kind);
        Assert.False(halftoneZeroAngle.IsTimeVarying);
        Assert.Equal(MathF.Tau, halftoneZeroAngle.Descriptor.Param1, precision: 4);

        FxSpec plasticZeroAngle = FxSpec.Plastic(lightAngleRadians: 0f);
        Assert.Equal(GpuFxKind.Plastic, plasticZeroAngle.Kind);
        Assert.False(plasticZeroAngle.IsTimeVarying);
        Assert.Equal(MathF.Tau, plasticZeroAngle.Descriptor.Param2, precision: 4);

        FxSpec neon = FxSpec.NeonHeatGlow(heat: 3.5f, radiusPx: 20f, coolingRate: 2.0f);
        Assert.Equal(GpuFxKind.NeonHeatGlow, neon.Kind);
        Assert.Equal(NeonHeatCooling.MaxHeat, neon.Descriptor.Param0); // clamped to 2.0
        Assert.Equal(2.0f, neon.CoolingRate);
        Assert.True(neon.IsTimeVarying);

        // Pulses: WithSeed & ToDescriptor(seedOverride) must preserve fract(Seed) == centerY!
        FxSpec pulses = FxSpec.Pulses(centerX: 0.3f, centerY: 0.25f, seed: 2f);
        Assert.Equal(GpuFxKind.Pulses, pulses.Kind);
        Assert.Equal(2.25f, pulses.Descriptor.Seed, precision: 4);
        FxSpec pulsesReseeded = pulses.WithSeed(7f);
        Assert.Equal(7.25f, pulsesReseeded.Descriptor.Seed, precision: 4);
        GpuFxDescriptor pulsesDesc = pulses.ToDescriptor(timeSeconds: 1.5f, seedOverride: 9f);
        Assert.Equal(9.25f, pulsesDesc.Seed, precision: 4);

        FxSpec electric = FxSpec.Electric();
        Assert.Equal(GpuFxKind.Electric, electric.Kind);
        Assert.True(electric.IsTimeVarying);

        FxSpec fire = FxSpec.Fire();
        Assert.Equal(GpuFxKind.Fire, fire.Kind);
        Assert.True(fire.IsTimeVarying);

        FxSpec sparkles = FxSpec.Sparkles();
        Assert.Equal(GpuFxKind.Sparkles, sparkles.Kind);
        Assert.True(sparkles.IsTimeVarying);

        // nz() guard: speed == 0f clears TimeAnimated so shader does not animate!
        FxSpec stoppedAurora = FxSpec.Aurora(speed: 0f);
        Assert.False(stoppedAurora.IsTimeVarying);
        Assert.Equal(0f, stoppedAurora.ToDescriptor(timeSeconds: 5f).TimeSeconds);

        // 5 Tier-1 core specs:
        FxSpec mesh = FxSpec.MeshGradient(
            ColorToken.FromHexRgba(0x112233FFu),
            ColorToken.FromHexRgba(0x445566FFu),
            ColorToken.FromHexRgba(0x778899FFu),
            ColorToken.FromHexRgba(0xAABBCCFFu),
            warp: 0.4f,
            rotationRadians: 0.2f,
            falloff: 1.5f,
            dither: true,
            grainIntensity: 0.25f,
            seed: 4f);
        Assert.Equal(GpuFxKind.MeshGradient, mesh.Kind);
        Assert.Equal(RenderCapabilities.MeshGradient, mesh.RequiredCapability);
        Assert.False(mesh.IsTimeVarying);
        Assert.True((mesh.Descriptor.Flags & (GpuFxFlags.Dither | GpuFxFlags.Grain | GpuFxFlags.ThemeAwareFallback)) ==
                    (GpuFxFlags.Dither | GpuFxFlags.Grain | GpuFxFlags.ThemeAwareFallback));
        Assert.Equal(0.25f, mesh.Descriptor.Param3);
        Assert.Equal(4f, mesh.Descriptor.Seed);

        FxSpec ditherOverlay = FxSpec.DitherGrain(dither: false, grainIntensity: 0f);
        Assert.Equal(GpuFxKind.DitherGrain, ditherOverlay.Kind);
        Assert.Equal(RenderCapabilities.DitherAndGrain, ditherOverlay.RequiredCapability);
        Assert.Equal(GpuFxFlags.None, ditherOverlay.Descriptor.Flags); // no ThemeAwareFallback on Overlay

        FxSpec shimmer = FxSpec.Shimmer(speed: 1.2f);
        Assert.Equal(GpuFxKind.Shimmer, shimmer.Kind);
        Assert.Equal(RenderCapabilities.ShimmerAndBeam, shimmer.RequiredCapability);
        Assert.True(shimmer.IsTimeVarying);

        FxSpec borderBeam = FxSpec.BorderBeam(speed: 0.8f);
        Assert.Equal(GpuFxKind.BorderBeam, borderBeam.Kind);
        Assert.Equal(RenderCapabilities.ShimmerAndBeam, borderBeam.RequiredCapability);
        Assert.True(borderBeam.IsTimeVarying);

        FxSpec staticRing = FxSpec.RingGlow(pulseHz: 0f);
        Assert.Equal(GpuFxKind.RingGlow, staticRing.Kind);
        Assert.False(staticRing.IsTimeVarying);

        FxSpec pulsingRing = FxSpec.RingGlow(pulseHz: 1.5f);
        Assert.True(pulsingRing.IsTimeVarying);
        Assert.Equal(1.5f, pulsingRing.Descriptor.Param3);
        Assert.Equal(0f, pulsingRing.Descriptor.Param2);

        // Zero-boxing RaviaParameterComparer equality on equal AND changed FxSpec, InnerShadow?, and GlassCardVariant:
        FxSpec specA = aurora.WithIntensity(1.2f).WithFallbackColor(ColorToken.FromHexRgba(0x010203FFu));
        FxSpec specB = aurora.WithIntensity(0.8f);
        InnerShadow? shA = new InnerShadow(0f, 2f, 6f, 0f, ColorToken.FromHexRgba(0x00000080u));
        InnerShadow? shB = new InnerShadow(0f, 4f, 8f, 0f, ColorToken.FromHexRgba(0x00000080u));
        GlassCardVariant varA = GlassCardVariant.Liquid;
        GlassCardVariant varB = GlassCardVariant.Fluted;

        ZeroGcAssert.AssertZeroAllocations(() =>
        {
            _ = RaviaParameterComparer.HasChanged(specA, specA);
            _ = RaviaParameterComparer.HasChanged(specA, specB);
            _ = RaviaParameterComparer.HasChanged(shA, shA);
            _ = RaviaParameterComparer.HasChanged(shA, shB);
            _ = RaviaParameterComparer.HasChanged(varA, varA);
            _ = RaviaParameterComparer.HasChanged(varA, varB);
        });
    }

    // ───────────────────────────── Must-Fail #2 ─────────────────────────────
    [Fact]
    public void MustFail2_NeonHeatGlow_CoolingMountRetriggerSettleAndSteadyReducedMotion()
    {
        // Analytical math & [0, 2] clamp verification.
        float settle = NeonHeatCooling.ComputeSettleDurationSeconds(5.0f, 2.0f);
        float expectedSettle = MathF.Log(2.0f / FxFallbackPolicy.MinAnimatedIntensity) / 2.0f;
        Assert.Equal(expectedSettle, settle, precision: 4);
        Assert.Equal(0f, NeonHeatCooling.EvaluateHeat(2.0f, 2.0f, settle + 0.01f));
        Assert.Equal(1.2f, NeonHeatCooling.EvaluateHeat(1.2f, 0f, 100f)); // non-cooling stays steady

        using var arena = new FrameArena();
        var host = new ComponentHost();
        var layer = new FxLayer
        {
            Spec = FxSpec.NeonHeatGlow(heat: 1.5f, radiusPx: 20f, coolingRate: 4.0f),
            PulseNonce = 0,
        };
        ComponentId root = host.MountRoot(layer);

        // 1. CoolingRate > 0 with PulseNonce == 0 starts cold/idle (0 leases, descriptor omitted guarding nz(p.x, 1.0)).
        RenderFrame(host, arena, root);
        Assert.Equal(0u, arena.FxDescriptorCount);
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.ActiveCount);

        // 2. Trigger pulse -> active descriptor at H0 = 1.5f and 1 cooling animation lease.
        layer.PulseNonce = 1;
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.FxDescriptorCount);
        float heat0 = arena.ActiveFxDescriptors[0].Param0;
        Assert.Equal(1.5f, heat0, precision: 3);
        Assert.True(host.Animations.HasActiveAnimations);

        // 3. Step animation -> heat decays monotonically along exp(-4 * dt).
        Assert.True(host.Animations.Step(0.05f, host));
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.FxDescriptorCount);
        float heat1 = arena.ActiveFxDescriptors[0].Param0;
        Assert.True(heat1 < heat0 && heat1 > 1.0f, $"Expected monotonic decay from {heat0}, got {heat1}.");

        // 4. Same-tick double retrigger (PulseNonce increments twice before prune) resets cleanly back to peak 1.5f.
        layer.TriggerHeatPulse(1.5f);
        layer.TriggerHeatPulse(1.5f);
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.Equal(1.5f, arena.ActiveFxDescriptors[0].Param0, precision: 3);

        // 5. Advance past settle duration -> heat drops <= 1e-3f -> descriptor omitted (never Param0 == 0 active!) and lease released.
        for (int i = 0; i < 60; i++)
        {
            _ = host.Animations.Step(0.05f, host);
            RenderFrame(host, arena, root);
        }

        Assert.Equal(0u, arena.FxDescriptorCount);
        Assert.False(host.Animations.HasActiveAnimations);
        Assert.Equal(0, host.Animations.ActiveCount);

        // 6. Explicit TimeSeconds evaluates deterministically with 0 animation leases and preserves flicker timestamp.
        layer.TimeSeconds = 0.25f;
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.Equal(NeonHeatCooling.EvaluateHeat(1.5f, 4.0f, 0.25f), arena.ActiveFxDescriptors[0].Param0, precision: 4);
        Assert.Equal(0.25f, arena.ActiveFxDescriptors[0].TimeSeconds, precision: 4);
        Assert.False(host.Animations.HasActiveAnimations);

        // Under PrefersReducedMotion, explicit TimeSeconds still evaluates heat deterministically but freezes flicker TimeSeconds to 0.
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.Equal(0f, arena.ActiveFxDescriptors[0].TimeSeconds);
        Assert.False(host.Animations.HasActiveAnimations);

        // 7. Mid-pulse M14 capability disable cancels cooling cleanly so re-enabling does NOT replay a phantom pulse.
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        layer.TimeSeconds = null;
        layer.PulseNonce = 2;
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.True(host.Animations.HasActiveAnimations);

        arena.SetRenderCapabilities(RenderCapabilities.None);
        RenderFrame(host, arena, root);
        Assert.Equal(0u, arena.FxDescriptorCount);
        Assert.False(host.Animations.HasActiveAnimations);

        arena.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        RenderFrame(host, arena, root);
        Assert.Equal(0u, arena.FxDescriptorCount);
        Assert.False(host.Animations.HasActiveAnimations);

        // 8. Steady non-cooling NeonHeatGlow (CoolingRate == 0) freezes at full heat under ReducedMotion (does NOT vanish!).
        layer.TimeSeconds = null;
        layer.Spec = FxSpec.NeonHeatGlow(heat: 1.25f, radiusPx: 18f, coolingRate: 0f);
        _ = host.SetAccessibilityPreferences(new AccessibilityPreferences(prefersReducedMotion: true));
        host.MarkComponentDirty(root);
        RenderFrame(host, arena, root);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.Equal(1.25f, arena.ActiveFxDescriptors[0].Param0, precision: 3);
        Assert.Equal(0f, arena.ActiveFxDescriptors[0].TimeSeconds);
        Assert.False(host.Animations.HasActiveAnimations);
    }
}
