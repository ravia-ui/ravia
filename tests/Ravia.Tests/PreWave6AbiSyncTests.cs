using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Fx;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests;

public sealed unsafe class PreWave6AbiSyncTests
{
    // Must-Fail Row #1
    [Fact]
    public void AbiLayoutParity_M13StructsAndNodeEffectExt_ZeroGrowthExactOffsets()
    {
        Assert.Equal(256, sizeof(ElementNode));
        Assert.Equal(32, sizeof(NodeEffectExt));
        Assert.Equal(40, sizeof(RaviaSurfaceDesc));
        Assert.Equal(280, sizeof(FramePacket));
        Assert.Equal(64, sizeof(GpuFxDescriptor));
        Assert.Equal(24, sizeof(InnerShadow));
        Assert.Equal(32, sizeof(LightSceneDesc));
        Assert.Equal(48, sizeof(LightSource));
        Assert.Equal(32, sizeof(LightOccluder));
        Assert.Equal(8, sizeof(GpuComputePipelineHandle));
        Assert.Equal(40, sizeof(RaviaGpuComputePipelineDescNative));
        Assert.Equal(64, sizeof(GpuComputeDispatchCommand));

        Assert.Equal(0, FrameArena.FxDescriptorsSectionOffset % 64);
        Assert.Equal(0, FrameArena.InnerShadowsSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightScenesSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightSourcesSectionOffset % 64);
        Assert.Equal(0, FrameArena.LightOccludersSectionOffset % 64);
        Assert.Equal(0, FrameArena.Utf8SectionOffset % 64);

        Assert.Equal((nint)17, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.InnerShadowCount)));
        Assert.Equal((nint)18, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.InnerShadowStart)));
        Assert.Equal((nint)28, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.FxDescriptorStart)));
        Assert.Equal((nint)30, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.FxDescriptorCount)));
        Assert.Equal((nint)31, Marshal.OffsetOf<NodeEffectExt>(nameof(NodeEffectExt.LightSceneIndex)));
        Assert.Equal((nint)36, Marshal.OffsetOf<RaviaSurfaceDesc>(nameof(RaviaSurfaceDesc.Flags)));

        // Verify Ravia.Fx stub metadata and Bridge / Host default hooks.
        Assert.True((RaviaFx.RequiredCapabilities & RenderCapabilities.LiquidGlass) != 0);
        Assert.True((RaviaFx.RequiredCapabilities & RenderCapabilities.SdfLighting) != 0);
        var windowOpts = new WindowOptions("M13 Test");
        Assert.Equal(WindowMaterial.None, windowOpts.Material);
        Assert.False(windowOpts.EnableEdr);
        var createOpts = new WindowCreateOptions { Title = "M13 Bridge" };
        Assert.Equal(WindowMaterial.None, createOpts.Material);
        Assert.False(createOpts.EnableEdr);
        IDeviceInfo deviceInfo = new DefaultDeviceInfoStub();
        Assert.False(deviceInfo.IsLowPowerModeEnabled);
    }

    // Must-Fail Row #3
    [Fact]
    public void NodeFxPatch_FluentMergeClearsAndM6cInterleaving_PreservesStateAndOrderIndependence()
    {
        var inner = new InnerShadow(0f, 2f, 6f, 1f, ColorToken.FromHexRgba(0x00000055u));
        StyleOverride chained = StyleOverride.Empty
            .WithLiquidGlass(bevelWidthPx: 16f, refractionStrength: 0.4f, dispersion: 0.15f, fresnelIntensity: 0.5f)
            .WithInnerShadow(in inner)
            .WithDither(true)
            .WithGrain(0.08f)
            .WithShimmer(speed: 1.5f, angleRadians: 0.5f, highlightColor: ColorToken.FromHexRgba(0xFFFFFF66u))
            .WithRingGlow(radiusPx: 10f, intensity: 0.9f, color: ColorToken.FromHexRgba(0x38BDF8FFu))
            .WithPadding(Edges.All(8f))
            .WithBorderBottom(2f)
            .WithBackdropBlur(12f);

        Assert.True(chained.HasFxPatch);
        Assert.True(chained.HasEffects);
        Assert.True(chained.HasLayoutPatch);
        Assert.Equal(GpuFxKind.LiquidGlass, chained.FxPatch.BackdropFxKind);
        Assert.Equal(16f, chained.FxPatch.GlassParam0);
        Assert.Equal(inner, chained.FxPatch.InnerShadow);
        Assert.Equal(0.08f, chained.FxPatch.GrainIntensity);
        Assert.Equal(1.5f, chained.FxPatch.ShimmerSpeed);
        Assert.Equal(10f, chained.FxPatch.RingGlowRadiusPx);

        // Chaining clears removes targeted channels while preserving untouched channels.
        StyleOverride cleared = chained
            .ClearBackdropGlass()
            .ClearInnerShadow()
            .WithDither(false)
            .WithGrain(0f)
            .ClearShimmer()
            .ClearRingGlow();
        Assert.True((cleared.FxPatch.Mask & NodeFxPatchMask.ClearBackdropGlass) != 0);
        Assert.True((cleared.FxPatch.Mask & NodeFxPatchMask.ClearInnerShadow) != 0);
        Assert.True((cleared.FxPatch.Mask & NodeFxPatchMask.ClearDither) != 0);
        Assert.True((cleared.FxPatch.Mask & NodeFxPatchMask.ClearGrain) != 0);
        Assert.True((cleared.FxPatch.Mask & NodeFxPatchMask.ClearShimmer) != 0);
        Assert.True((cleared.FxPatch.Mask & NodeFxPatchMask.ClearRingGlow) != 0);

        // Order A: M6c effect patch first, then M13 FX patch + light scene.
        using var arenaA = new FrameArena();
        var lightScene = new LightSceneDesc
        {
            AmbientColor = ColorToken.FromHexRgba(0x112233FFu),
            AmbientIntensity = 0.25f,
            ShadowSoftness = 1.2f,
            MaxSteps = 16,
            Flags = LightSceneFlags.EnableShadows | LightSceneFlags.EnableSpecular,
            ElevationScale = 1f,
        };
        ReadOnlySpan<LightSource> lights =
        [
            LightSource.Point(100f, 80f, ColorToken.FromHexRgba(0xFFFFFFFFu), z: 120f, radius: 240f, intensity: 1f),
        ];

        FrameBuilder bA = arenaA.BeginFrame(400f, 300f, 1f);
        _ = bA.OpenBox(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) });
        uint nodeA = bA.Box(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(80f) });
        var heroBase = new NodeEffectExt { Flags = NodeEffectFlags.HeroOverlay };
        bA.AttachNodeEffect(nodeA, in heroBase);
        bA.ApplyStyleOverrideEffects(nodeA, in chained);
        bA.ApplyStyleOverrideFx(nodeA, in chained);
        bA.AttachLightScene(nodeA, in lightScene, lights);

        // Order B: M13 FX patch + light scene first, then M6c effect patch (with HeroOverlay preserved).
        using var arenaB = new FrameArena();
        FrameBuilder bB = arenaB.BeginFrame(400f, 300f, 1f);
        uint nodeB = bB.Box(Style.Default with { Width = Dimension.Px(120f), Height = Dimension.Px(80f) });
        bB.AttachNodeEffect(nodeB, in heroBase);
        bB.ApplyStyleOverrideFx(nodeB, in chained);
        bB.AttachLightScene(nodeB, in lightScene, lights);
        bB.ApplyStyleOverrideEffects(nodeB, in chained);

        Assert.True(arenaA.TryGetNodeEffect(nodeA, out NodeEffectExt extA));
        Assert.True(arenaB.TryGetNodeEffect(nodeB, out NodeEffectExt extB));

        Assert.True((extA.Flags & NodeEffectFlags.HeroOverlay) != 0);
        Assert.True((extB.Flags & NodeEffectFlags.HeroOverlay) != 0);
        Assert.Equal(extA.BackdropBlurPx, extB.BackdropBlurPx);
        Assert.Equal(extA.InnerShadowCount, extB.InnerShadowCount);
        Assert.Equal(extA.FxDescriptorCount, extB.FxDescriptorCount);
        Assert.Equal(extA.LightSceneIndex, extB.LightSceneIndex);
        Assert.Equal((byte)1, extA.InnerShadowCount);
        Assert.Equal((byte)4, extA.FxDescriptorCount); // LiquidGlass + DitherGrain + Shimmer + RingGlow
        Assert.Equal((byte)1, extA.LightSceneIndex);
        GpuFxDescriptor glassFxA = arenaA.ActiveFxDescriptors[extA.FxDescriptorStart];
        Assert.Equal(GpuFxKind.LiquidGlass, glassFxA.Kind);
        Assert.Equal(0.5f, glassFxA.Param3);
        GpuFxDescriptor grainFxA = arenaA.ActiveFxDescriptors[extA.FxDescriptorStart + 1];
        Assert.Equal(GpuFxKind.DitherGrain, grainFxA.Kind);
        Assert.True((grainFxA.Flags & (GpuFxFlags.Dither | GpuFxFlags.Grain)) == (GpuFxFlags.Dither | GpuFxFlags.Grain));
        Assert.Equal(0.08f, grainFxA.Param3);

        // M6c ClearBackdrop clears backdrop blur AND backdrop glass, while keeping overlay FX, inner shadow, and light scene.
        StyleOverride clearBackdrop = StyleOverride.Empty.WithEffectPatch(new NodeEffectPatch(NodeEffectPatchMask.ClearBackdrop));
        bA.ApplyStyleOverrideEffects(nodeA, in clearBackdrop);
        Assert.True(arenaA.TryGetNodeEffect(nodeA, out NodeEffectExt afterClear));
        Assert.Equal(0f, afterClear.BackdropBlurPx);
        Assert.True((afterClear.Flags & NodeEffectFlags.HeroOverlay) != 0);
        Assert.Equal((byte)1, afterClear.InnerShadowCount);
        Assert.Equal((byte)1, afterClear.LightSceneIndex);
        Assert.Equal((byte)3, afterClear.FxDescriptorCount);
        for (int i = 0; i < afterClear.FxDescriptorCount; i++)
        {
            GpuFxDescriptor fx = arenaA.ActiveFxDescriptors[afterClear.FxDescriptorStart + i];
            Assert.NotEqual(GpuFxLayerMode.Backdrop, fx.LayerMode);
        }

        // Case where node ONLY had backdrop glass (no other FX): ClearBackdrop must drop FxDescriptorCount to 0.
        uint glassOnly = bA.Box(Style.Default with { Width = Dimension.Px(60f), Height = Dimension.Px(40f) });
        StyleOverride glassPatch = StyleOverride.Empty.WithFlutedGlass(20f, 0.3f, 0.1f, fresnelRim: true);
        bA.ApplyStyleOverrideFx(glassOnly, in glassPatch);
        Assert.True(arenaA.TryGetNodeEffect(glassOnly, out NodeEffectExt glassExt));
        Assert.Equal((byte)1, glassExt.FxDescriptorCount);
        bA.ApplyStyleOverrideEffects(glassOnly, in clearBackdrop);
        Assert.False(arenaA.TryGetNodeEffect(glassOnly, out _));

        // RaviaStyleMerge.ApplyNodeFx helper parity.
        StyleOverride ditherOnly = StyleOverride.Empty.WithDither();
        uint ditherNode = bA.Box(Style.Default with { Width = Dimension.Px(40f), Height = Dimension.Px(40f) });
        RaviaStyleMerge.ApplyNodeFx(ref bA, ditherNode, in ditherOnly);
        Assert.True(arenaA.TryGetNodeEffect(ditherNode, out NodeEffectExt ditherExt));
        Assert.Equal((byte)1, ditherExt.FxDescriptorCount);
        Assert.Equal(GpuFxKind.DitherGrain, arenaA.ActiveFxDescriptors[ditherExt.FxDescriptorStart].Kind);
        bA.CloseBox();
    }

    // Must-Fail Row #4
    [Fact]
    public void FrameArena_MemoizationCapabilitiesEpochAndErrorBoundaryRollback_ExactFidelity()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var root = new MemoizedM13RootComponent();
        ComponentId rootId = host.MountRoot(root);

        // Frame 1: initial full render with FX, inner shadow, and LightScene (node-bound occluder).
        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b1 = arena.BeginFrame(500f, 400f, 1f, in empty, host);
        host.RenderRoot(ref b1, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(1, root.ChildRenderCount);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.Equal(1u, arena.InnerShadowCount);
        Assert.Equal(1u, arena.LightSceneCount);
        Assert.Equal(1u, arena.LightSourceCount);
        Assert.Equal(1u, arena.LightOccluderCount);
        uint initialTargetNode = arena.ActiveLightOccluders[0].TargetNodeIndex;
        Assert.True(initialTargetNode < arena.NodeCount);

        // Frame 2: prepend a sibling box in root so child subtree shifts by +1 node index, while child stays clean (memoized copy!).
        root.PrependSpacer = true;
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(500f, 400f, 1f, in empty, host);
        host.RenderRoot(ref b2, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(1, root.ChildRenderCount); // Memoized hit!
        Assert.Equal(1L, host.MemoizedSubtreeHitCount);
        Assert.Equal(1u, arena.FxDescriptorCount);
        Assert.Equal(1u, arena.InnerShadowCount);
        Assert.Equal(1u, arena.LightSceneCount);
        Assert.Equal(1u, arena.LightSourceCount);
        Assert.Equal(1u, arena.LightOccluderCount);
        // LightOccluder.TargetNodeIndex must be rebased by +1!
        Assert.Equal(initialTargetNode + 1u, arena.ActiveLightOccluders[0].TargetNodeIndex);

        // Frame 3: bump CapabilitiesEpoch -> memoized child MUST invalidate and re-render!
        arena.SetRenderCapabilities(RenderCapabilities.None);
        host.MarkComponentDirty(rootId);
        host.BeginRenderFrame();
        FrameBuilder b3 = arena.BeginFrame(500f, 400f, 1f, in empty, host);
        host.RenderRoot(ref b3, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(2, root.ChildRenderCount);
        FramePacket pkt = arena.BuildPacket();
        Assert.True((pkt.FrameFlags & FramePacketFlags.CapabilityMaskValid) != 0);
        Assert.Equal(RenderCapabilities.None, pkt.CapabilityMask);

        // External occluder target pointing outside copied subtree must fall back cleanly with 0 partial mutation.
        using var extArena = new FrameArena();
        FrameBuilder eb1 = extArena.BeginFrame(400f, 300f, 1f);
        _ = eb1.OpenBox(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) });
        uint externalTarget = eb1.Box(Style.Default with { Width = Dimension.Px(20f), Height = Dimension.Px(20f) });
        uint subStart = eb1.NodeCount;
        uint subNode = eb1.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(100f) });
        uint subCount = eb1.NodeCount - subStart;
        Assert.Equal(1u, subCount);
        var sceneDesc = new LightSceneDesc
        {
            AmbientColor = ColorToken.FromHexRgba(0x000000FFu),
            AmbientIntensity = 0.2f,
            ShadowSoftness = 1f,
            MaxSteps = 16,
            Flags = LightSceneFlags.EnableShadows,
            ElevationScale = 1f,
        };
        ReadOnlySpan<LightSource> oneLight = [LightSource.Point(10f, 10f, ColorToken.FromHexRgba(0xFFFFFFFFu), z: 50f, radius: 100f, intensity: 1f)];
        ReadOnlySpan<LightOccluder> extOcc = [LightOccluder.FromNode(externalTarget, elevation: 4f)];
        eb1.AttachLightScene(subNode, in sceneDesc, oneLight, extOcc);
        eb1.CloseBox();
        uint prevGen = extArena.ActiveGeneration;

        FrameBuilder eb2 = extArena.BeginFrame(400f, 300f, 1f);
        _ = eb2.OpenBox(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) });
        _ = eb2.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) });
        Assert.False(eb2.TryCopySubtreeFromPreviousHalf(prevGen, subStart, subCount, 0u, 0u, out _, out _));
        eb2.CloseBox();
        Assert.Equal(2u, extArena.NodeCount);
        Assert.Equal(0u, extArena.LightSceneCount);
        Assert.Equal(0u, extArena.LightSourceCount);
        Assert.Equal(0u, extArena.LightOccluderCount);

        // ErrorBoundary rollback must restore all 5 M13 counts cleanly!
        using var errArena = new FrameArena();
        var errHost = new ComponentHost();
        var errRoot = new ErrorBoundaryM13RootComponent();
        ComponentId errRootId = errHost.MountRoot(errRoot);
        errHost.BeginRenderFrame();
        FrameBuilder errB = errArena.BeginFrame(400f, 300f, 1f, in empty, errHost);
        errHost.RenderRoot(ref errB, errRootId);
        errHost.PruneUnvisitedChildren();
        Assert.True(errRoot.CaughtFault);
        Assert.Equal(0u, errArena.FxDescriptorCount);
        Assert.Equal(0u, errArena.InnerShadowCount);
        Assert.Equal(0u, errArena.LightSceneCount);
        Assert.Equal(0u, errArena.LightSourceCount);
        Assert.Equal(0u, errArena.LightOccluderCount);
    }

    // Must-Fail Row #5
    [Fact]
    public void FxFallbackPolicy_CapabilitiesReducedMotionAndLowPower_DisablesTicksAndPreservesWithHelpers()
    {
        AccessibilityPreferences basePrefs = AccessibilityPreferences.Default;
        Assert.True(FxFallbackPolicy.ShouldAnimateFx(in basePrefs, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam, 1f));
        Assert.False(FxFallbackPolicy.ShouldAnimateFx(in basePrefs, RenderCapabilities.None, RenderCapabilities.ShimmerAndBeam, 1f));
        Assert.False(FxFallbackPolicy.ShouldAnimateFx(in basePrefs, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam, 1e-3f));
        Assert.False(FxFallbackPolicy.ShouldAnimateFx(in basePrefs, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam, float.NaN));

        AccessibilityPreferences reducedMotion = new(
            prefersReducedMotion: true,
            prefersReducedTransparency: false,
            prefersHighContrast: false,
            invertColors: false,
            systemColorScheme: SystemColorScheme.Dark,
            osTextScale: 1f);
        Assert.False(FxFallbackPolicy.ShouldAnimateFx(in reducedMotion, RenderCapabilities.AllGpu, RenderCapabilities.ProceduralFx, 1f));

        AccessibilityPreferences lowPower = basePrefs.WithLowPowerMode(true);
        Assert.True(lowPower.LowPowerMode);
        Assert.False(FxFallbackPolicy.ShouldAnimateFx(in lowPower, RenderCapabilities.AllGpu, RenderCapabilities.ProceduralFx, 1f));

        // LowPowerMode survives WithOsTextScale & WithSystemColorScheme and emits FramePacketFlags.LowPowerMode.
        AccessibilityPreferences scaled = lowPower.WithOsTextScale(1.5f).WithSystemColorScheme(SystemColorScheme.Light);
        Assert.True(scaled.LowPowerMode);
        Assert.Equal(1.5f, scaled.OsTextScale);
        Assert.Equal(SystemColorScheme.Light, scaled.SystemColorScheme);
        Assert.True((scaled.ToFramePacketFlags() & FramePacketFlags.LowPowerMode) != 0);
        Assert.NotEqual(basePrefs, lowPower);

        // Backdrop degradation check.
        Assert.True(FxFallbackPolicy.IsBackdropEffectEnabled(in basePrefs, RenderCapabilities.AllGpu, RenderCapabilities.LiquidGlass));
        Assert.False(FxFallbackPolicy.IsBackdropEffectEnabled(in basePrefs, RenderCapabilities.None, RenderCapabilities.LiquidGlass));
        AccessibilityPreferences reducedTransparency = new(
            prefersReducedMotion: false,
            prefersReducedTransparency: true,
            prefersHighContrast: false,
            invertColors: false,
            systemColorScheme: SystemColorScheme.Dark,
            osTextScale: 1f);
        Assert.False(FxFallbackPolicy.IsBackdropEffectEnabled(in reducedTransparency, RenderCapabilities.AllGpu, RenderCapabilities.LiquidGlass));

        // ResolveFallbackFill priority: explicit -> base -> default -> ThemeColorId.Surface.
        ColorToken explicitCol = ColorToken.FromHexRgba(0x223344FFu);
        ColorToken baseCol = ColorToken.FromHexRgba(0x556677FFu);
        ColorToken defaultCol = ColorToken.FromTheme(ThemeColorId.SurfaceElevated);
        Assert.Equal(explicitCol, FxFallbackPolicy.ResolveFallbackFill(explicitCol, baseCol, defaultCol));
        Assert.Equal(baseCol, FxFallbackPolicy.ResolveFallbackFill(ColorToken.Transparent, baseCol, defaultCol));
        Assert.Equal(defaultCol, FxFallbackPolicy.ResolveFallbackFill(ColorToken.Transparent, ColorToken.Transparent, defaultCol));
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), FxFallbackPolicy.ResolveFallbackFill(ColorToken.Transparent, ColorToken.Transparent, ColorToken.Transparent));

        // ComponentHost invalidates root when LowPowerMode or ShouldDegradeGlass changes and syncs arena BEFORE Render.
        using var arena = new FrameArena();
        var host = new ComponentHost();
        var probe = new AccessibilityBeforeRenderProbeComponent();
        ComponentId rootId = host.MountRoot(probe);
        host.BeginRenderFrame();
        InteractionSnapshot empty = default;
        FrameBuilder b1 = arena.BeginFrame(300f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b1, rootId);
        Assert.False(probe.SawLowPowerOnArena);
        Assert.False(host.HasDirtyComponents);

        Assert.True(host.SetAccessibilityPreferences(in lowPower));
        Assert.True(host.HasDirtyComponents);
        host.BeginRenderFrame();
        FrameBuilder b2 = arena.BeginFrame(300f, 200f, 1f, in empty, host);
        host.RenderRoot(ref b2, rootId);
        Assert.True(probe.SawLowPowerOnArena);
        Assert.True((arena.BuildPacket().FrameFlags & FramePacketFlags.LowPowerMode) != 0);
    }

    // Must-Fail Row #6
    [Fact]
    public void SystemMaterial_PreconditionGateAndComputeForwarding_NoUnbackedHoleAndSafeComputeApi()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        using var nativeHostManager = new NativeHostManager(new FakeNativeHostBackend());
        host.AttachNativeHostManager(nativeHostManager);
        var provider = new FakeSystemMaterialProvider { IsSupported = true, ShouldReturnSurface = true };
        host.AttachSystemMaterialProvider(provider);
        InteractionSnapshot empty = default;

        // 1. All 5 preconditions met -> ElementKind.NativeHost.
        arena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        host.BeginRenderFrame();
        FrameBuilder b1 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        uint okNode = b1.OpenSystemMaterial(
            Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f), Background = ColorToken.Transparent },
            WindowMaterial.Sidebar,
            ColorToken.FromHexRgba(0x1E293BFFu),
            componentId: 1u,
            stableKey: 7u);
        b1.CloseSystemMaterial();
        Assert.Equal(ElementKind.NativeHost, arena.ActiveNodes[(int)okNode].Kind);

        // 2. Missing SystemMaterial capability -> ElementKind.Container with opaque fallback.
        arena.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        FrameBuilder b2 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        uint noCapNode = b2.OpenSystemMaterial(
            Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) },
            WindowMaterial.Sidebar,
            ColorToken.FromHexRgba(0x1E293BFFu),
            componentId: 1u,
            stableKey: 7u);
        b2.CloseSystemMaterial();
        Assert.Equal(ElementKind.Container, arena.ActiveNodes[(int)noCapNode].Kind);
        Assert.Equal(ColorToken.FromHexRgba(0x1E293BFFu), arena.ActiveNodes[(int)noCapNode].Style.Background);

        // 3. ShouldDegradeGlass == true -> ElementKind.Container.
        arena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        AccessibilityPreferences degrade = new(false, true, false, false, SystemColorScheme.Dark, 1f);
        arena.SetAccessibilityPreferences(in degrade);
        FrameBuilder b3 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        uint degradedNode = b3.OpenSystemMaterial(
            Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) },
            WindowMaterial.Sidebar,
            ColorToken.FromHexRgba(0x222222FFu),
            componentId: 1u,
            stableKey: 7u);
        b3.CloseSystemMaterial();
        Assert.Equal(ElementKind.Container, arena.ActiveNodes[(int)degradedNode].Kind);

        // 4. componentId == 0 or stableKey == 0 -> ElementKind.Container.
        AccessibilityPreferences normal = AccessibilityPreferences.Default;
        arena.SetAccessibilityPreferences(in normal);
        FrameBuilder b4 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        uint unkeyedNode = b4.OpenSystemMaterial(
            Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) },
            WindowMaterial.Sidebar,
            ColorToken.FromHexRgba(0x333333FFu),
            componentId: 0u,
            stableKey: 7u);
        b4.CloseSystemMaterial();
        Assert.Equal(ElementKind.Container, arena.ActiveNodes[(int)unkeyedNode].Kind);

        // 5. Opaque RGBA background -> ElementKind.Container.
        FrameBuilder b5 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        uint opaqueNode = b5.OpenSystemMaterial(
            Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f), Background = ColorToken.FromHexRgba(0x445566FFu) },
            WindowMaterial.Sidebar,
            ColorToken.FromHexRgba(0x333333FFu),
            componentId: 1u,
            stableKey: 7u);
        b5.CloseSystemMaterial();
        Assert.Equal(ElementKind.Container, arena.ActiveNodes[(int)opaqueNode].Kind);
        Assert.Equal(ColorToken.FromHexRgba(0x445566FFu), arena.ActiveNodes[(int)opaqueNode].Style.Background);

        // 6. Provider returns false -> ElementKind.Container.
        provider.ShouldReturnSurface = false;
        FrameBuilder b6 = arena.BeginFrame(400f, 300f, 1f, in empty, host);
        using (b6.ScopeSystemMaterial(
            Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) },
            WindowMaterial.HudWindow,
            ColorToken.FromHexRgba(0x555555FFu),
            componentId: 1u,
            stableKey: 8u))
        {
            _ = b6.Text(Style.Default, "Fallback"u8);
        }

        Assert.Equal(ElementKind.Container, arena.ActiveNodes[0].Kind);

        // 7. Declarative <SystemMaterial> component mounts via ComponentScene.AttachSystemMaterialProvider.
        provider.ShouldReturnSurface = true;
        var sysMatComp = new SystemMaterial
        {
            Material = WindowMaterial.Glass,
            FallbackColor = ColorToken.FromHexRgba(0x101828FFu),
            Style = StyleOverride.Empty.WithWidth(Dimension.Px(180f)).WithHeight(Dimension.Px(80f)).WithDither(),
        };
        var scene = new ComponentScene<SystemMaterial>(sysMatComp);
        scene.AttachNativeHostManager(nativeHostManager);
        scene.AttachSystemMaterialProvider(provider);
        arena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        FrameBuilder b7 = arena.BeginFrame(400f, 300f, 1f, in empty, scene.Host);
        scene.Host.BeginRenderFrame();
        scene.Host.RenderRoot(ref b7, scene.RootId);
        Assert.Equal(ElementKind.NativeHost, arena.ActiveNodes[0].Kind);
        Assert.Equal(1u, arena.FxDescriptorCount);
        scene.AttachNativeHostManager(null);

        // 8. GpuViewportRenderContext compute forwarding to IGpuViewportBackend.
        var computeBackend = new FakeComputeViewportBackend();
        using var vpManager = new GpuViewportManager(computeBackend);
        vpManager.BindSlotTable(host.ViewportSlots);
        var computeViewport = new FakeComputeViewport();

        FrameBuilder bVp = arena.BeginFrame(300f, 200f, 1f, in empty, host);
        uint vpNode = bVp.OpenGpuViewport(
            Style.Default with { Width = Dimension.Px(128f), Height = Dimension.Px(128f) },
            computeViewport,
            componentId: 1u,
            stableKey: 99u);
        bVp.CloseGpuViewport();
        arena.GetActiveLayoutBoxesPointer()[vpNode] = new LayoutBox(0f, 0f, 128f, 128f, 128f, 128f);
        vpManager.PrepareViewports(arena, host.ViewportSlots);

        Assert.True(computeViewport.SawSupportsCompute);
        Assert.Equal(1, computeBackend.CreatedComputePipelines);
        Assert.Equal(2, computeBackend.DispatchedComputes);
        Assert.Equal(1, computeBackend.DestroyedComputePipelines);
        Assert.Equal(2u, computeBackend.LastDispatch.StorageBufferCount);
        Assert.Equal(0u, computeBackend.LastDispatch.UniformOffset);
        Assert.Equal(16u, computeBackend.LastDispatch.UniformLength);
        Assert.Equal(16, computeBackend.LastUniformBytes.Length);
        Assert.Equal(8u, computeBackend.LastDispatch.WorkgroupsX);
        Assert.Equal(4u, computeBackend.LastDispatch.WorkgroupsY);
        Assert.Equal(1u, computeBackend.LastDispatch.WorkgroupsZ);
    }

    // Must-Fail Row #7
    [Fact]
    public void PreWave6_SteadyStateFrameWithFxInnerShadowLightScene_AllocatesZeroBytesGc()
    {
        using var arena = new FrameArena();
        var host = new ComponentHost();
        using var nativeHostManager = new NativeHostManager(new FakeNativeHostBackend());
        host.AttachNativeHostManager(nativeHostManager);
        var provider = new FakeSystemMaterialProvider { IsSupported = true, ShouldReturnSurface = true };
        host.AttachSystemMaterialProvider(provider);
        arena.SetRenderCapabilities(RenderCapabilities.AllGpu);

        Style boxStyle = Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(120f) };
        var inner = new InnerShadow(0f, 2f, 8f, 0f, ColorToken.FromHexRgba(0x00000044u));
        StyleOverride fxOverride = StyleOverride.Empty
            .WithLiquidGlass(12f, 0.3f, 0.1f, 0.4f)
            .WithInnerShadow(in inner)
            .WithDither()
            .WithShimmer(1f);
        GpuFxDescriptor procFx = GpuFxDescriptor.MeshGradient(
            ColorToken.FromHexRgba(0xFF0055FFu),
            ColorToken.FromHexRgba(0x00AAFFFFu),
            ColorToken.FromHexRgba(0x22CC88FFu),
            ColorToken.FromHexRgba(0x5522AAFFu),
            warp: 0.5f,
            dither: true);
        var lightScene = new LightSceneDesc
        {
            AmbientColor = ColorToken.FromHexRgba(0x101020FFu),
            AmbientIntensity = 0.2f,
            ShadowSoftness = 1f,
            MaxSteps = 16,
            Flags = LightSceneFlags.EnableShadows,
            ElevationScale = 1f,
        };
        LightSource light = LightSource.Point(100f, 60f, ColorToken.FromHexRgba(0xFFFFFFFFu), z: 90f, radius: 220f, intensity: 1f);
        InteractionSnapshot empty = default;

        void RunOneFrame()
        {
            host.BeginRenderFrame();
            FrameBuilder b = arena.BeginFrame(800f, 600f, 2f, in empty, host);
            uint matIdx = b.OpenSystemMaterial(in boxStyle, WindowMaterial.Sidebar, ColorToken.FromTheme(ThemeColorId.Surface), componentId: 1u, stableKey: 1u);
            b.ApplyStyleOverrideFx(matIdx, in fxOverride);
            uint childIdx = b.Box(in boxStyle, componentId: 1u, stableKey: 2u);
            b.AttachFxDescriptor(childIdx, in procFx);
            ReadOnlySpan<InnerShadow> innerSpan = [inner];
            b.AttachInnerShadows(childIdx, innerSpan);
            ReadOnlySpan<LightSource> lightSpan = [light];
            ReadOnlySpan<LightOccluder> occSpan = [LightOccluder.FromNode(childIdx, elevation: 6f)];
            b.AttachLightScene(matIdx, in lightScene, lightSpan, occSpan);
            b.CloseSystemMaterial();
            _ = arena.BuildPacket();
        }

        // Warm up JIT and tables.
        for (int i = 0; i < 10; i++)
        {
            RunOneFrame();
        }

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            RunOneFrame();
        }

        long after = GC.GetAllocatedBytesForCurrentThread();
        Assert.Equal(0L, after - before);
    }

    [Fact]
    public void M13ValueTypesAndComputeOverloads_EqualitySanitizationAndDefaults_AreConsistent()
    {
        GpuFxDescriptor lg = GpuFxDescriptor.LiquidGlass(bevelWidthPx: -5f, refractionStrength: 5f, dispersion: 2f, fresnelIntensity: 3f, grainIntensity: 2f).Sanitize();
        Assert.True(lg.IsActive);
        Assert.Equal(GpuFxKind.LiquidGlass, lg.Kind);
        Assert.Equal(lg, lg);
        Assert.True(lg.Equals((object)lg));
        Assert.Equal(lg.GetHashCode(), lg.GetHashCode());

        GpuFxDescriptor fg = GpuFxDescriptor.FlutedGlass(frequency: -1f, amplitude: 9f, angleRadians: float.NaN, fresnelIntensity: 0f).Sanitize();
        Assert.NotEqual(lg, fg);
        Assert.Equal(GpuFxKind.FlutedGlass, fg.Kind);

        GpuFxDescriptor mg = GpuFxDescriptor.MeshGradient(
            ColorToken.FromHexRgba(0x112233FFu),
            ColorToken.FromHexRgba(0x445566FFu),
            ColorToken.FromHexRgba(0x778899FFu),
            ColorToken.FromHexRgba(0xAABBCCFFu),
            warp: 0.25f,
            dither: false).Sanitize();
        Assert.Equal(GpuFxKind.MeshGradient, mg.Kind);

        var is1 = new InnerShadow(1f, 2f, 4f, 0.5f, ColorToken.FromHexRgba(0x00000080u));
        var is2 = new InnerShadow(1f, 2f, 4f, 0.5f, ColorToken.FromHexRgba(0x00000080u));
        Assert.Equal(is1, is2);
        Assert.True(is1.Equals((object)is2));
        Assert.Equal(is1.GetHashCode(), is2.GetHashCode());

        LightSceneDesc ls1 = LightSceneDesc.Default;
        LightSceneDesc ls2 = LightSceneDesc.Default;
        Assert.Equal(ls1, ls2);
        Assert.True(ls1.Equals((object)ls2));
        Assert.Equal(ls1.GetHashCode(), ls2.GetHashCode());

        LightSource pt1 = LightSource.Point(10f, 20f, ColorToken.FromHexRgba(0xFFFFFFFFu));
        LightSource pt2 = LightSource.Point(10f, 20f, ColorToken.FromHexRgba(0xFFFFFFFFu));
        Assert.Equal(pt1, pt2);
        Assert.True(pt1.Equals((object)pt2));
        Assert.Equal(pt1.GetHashCode(), pt2.GetHashCode());

        LightOccluder occ1 = LightOccluder.FromRect(1f, 2f, 30f, 40f, cornerRadius: 4f, elevation: 6f, opacity: 0.8f);
        LightOccluder occ2 = LightOccluder.FromRect(1f, 2f, 30f, 40f, cornerRadius: 4f, elevation: 6f, opacity: 0.8f);
        Assert.Equal(occ1, occ2);
        Assert.True(occ1.Equals((object)occ2));
        Assert.Equal(occ1.GetHashCode(), occ2.GetHashCode());

        NodeFxPatch p1 = StyleOverride.Empty.WithLiquidGlass().WithGrain(0.05f).WithShimmer(1f).WithRingGlow(6f).FxPatch;
        NodeFxPatch p2 = StyleOverride.Empty.WithLiquidGlass().WithGrain(0.05f).WithShimmer(1f).WithRingGlow(6f).FxPatch;
        Assert.Equal(p1, p2);
        Assert.True(p1.Equals((object)p2));
        Assert.Equal(p1.GetHashCode(), p2.GetHashCode());
        Assert.True(p1 == p2);
        Assert.False(p1 != p2);

        var h1 = new GpuComputePipelineHandle(3u, 7u);
        var h2 = new GpuComputePipelineHandle(3u, 7u);
        Assert.True(h1.IsValid);
        Assert.False(GpuComputePipelineHandle.None.IsValid);
        Assert.Equal(h1, h2);
        Assert.True(h1.Equals((object)h2));
        Assert.Equal(h1.GetHashCode(), h2.GetHashCode());
        Assert.True(h1 == h2);
        Assert.False(h1 != h2);

        // Default IGpuViewportBackend compute methods throw NotSupportedException / no-op cleanly.
        IGpuViewportBackend defaultBackend = new DefaultNoComputeBackend();
        Assert.False(defaultBackend.SupportsCompute);
        GpuComputePipelineDescriptor cDesc = GpuComputePipelineDescriptor.Create("@compute fn cs_main() {}");
        Assert.Throws<NotSupportedException>(() => defaultBackend.CreateComputePipeline(in cDesc));
        defaultBackend.DestroyComputePipeline(h1);
        GpuComputeDispatchCommand cCmd = default;
        Assert.Throws<NotSupportedException>(() => defaultBackend.DispatchCompute(in cCmd, ReadOnlySpan<byte>.Empty));

        // 1-, 3-, and 4-buffer DispatchCompute overloads + direct command overload.
        var computeBackend = new FakeComputeViewportBackend();
        using var vpManager = new GpuViewportManager(computeBackend);
        using var arena = new FrameArena();
        var host = new ComponentHost();
        vpManager.BindSlotTable(host.ViewportSlots);
        var vp = new AllComputeOverloadsViewport();
        InteractionSnapshot empty = default;
        FrameBuilder b = arena.BeginFrame(200f, 200f, 1f, in empty, host);
        uint vpNode = b.OpenGpuViewport(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) }, vp, 1u, 11u);
        b.CloseGpuViewport();
        arena.GetActiveLayoutBoxesPointer()[vpNode] = new LayoutBox(0f, 0f, 64f, 64f, 64f, 64f);
        vpManager.PrepareViewports(arena, host.ViewportSlots);
        Assert.Equal(5, computeBackend.DispatchedComputes);
        Assert.Equal(4u, computeBackend.LastDispatch.StorageBufferCount);

        // Theme alpha-scale opacity checks on FxFallbackPolicy.
        Assert.False(FxFallbackPolicy.IsOpaqueLiteralOrFullTheme(ColorToken.FromThemeOpacity(ThemeColorId.Surface, 50)));
        Assert.True(FxFallbackPolicy.IsOpaqueLiteralOrFullTheme(ColorToken.FromTheme(ThemeColorId.Surface)));
        Assert.False(FxFallbackPolicy.IsOpaqueLiteralOrFullTheme(ColorToken.Transparent));
    }

    [Fact]
    public void Round1ReviewRegressions_BackdropActiveOrderIndependence_ProviderMemoization_SanitizeKind_GrainOnFlutedGlass_AndDiagnosticsSymmetry()
    {
        // 1. BackdropActive survives M6c BackdropSaturation(1f), BackdropBlur(0f) (via patch), and AttachNodeEffect on glass nodes.
        using var arena = new FrameArena();
        FrameBuilder b = arena.BeginFrame(400f, 300f, 1f);
        _ = b.OpenBox(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) });
        uint n1 = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(80f) });
        StyleOverride glass = StyleOverride.Empty.WithLiquidGlass(12f, 0.3f, 0.1f, 0.6f);
        StyleOverride neutralSat = StyleOverride.Empty.WithBackdropSaturation(1f);
        StyleOverride zeroBlurPatch = StyleOverride.Empty.WithEffectPatch(new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: 0f));
        b.ApplyStyleOverrideFx(n1, in glass);
        b.ApplyStyleOverrideEffects(n1, in neutralSat);
        b.ApplyStyleOverrideEffects(n1, in zeroBlurPatch);
        Assert.True(arena.TryGetNodeEffect(n1, out NodeEffectExt eff1));
        Assert.True((eff1.Flags & NodeEffectFlags.BackdropActive) != 0);
        Assert.Equal(0.6f, arena.ActiveFxDescriptors[eff1.FxDescriptorStart].Param3);

        // AttachNodeEffect with preserveExistingM13 keeps BackdropActive when preserving glass descriptors.
        var fgOnly = new NodeEffectExt { ForegroundBlurPx = 2f, Flags = NodeEffectFlags.ForegroundBlurDecal };
        b.AttachNodeEffect(n1, in fgOnly);
        Assert.True(arena.TryGetNodeEffect(n1, out NodeEffectExt eff1AfterAttach));
        Assert.True((eff1AfterAttach.Flags & NodeEffectFlags.BackdropActive) != 0);
        Assert.Equal((byte)1, eff1AfterAttach.FxDescriptorCount);

        // 2. StyleOverride.Merge(withLiquidGlass, withClearBackdrop) & .WithLiquidGlass().WithEffectPatch(ClearBackdrop) clear glass.
        StyleOverride clearBackdrop = StyleOverride.Empty.WithEffectPatch(new NodeEffectPatch(NodeEffectPatchMask.ClearBackdrop));
        StyleOverride mergedClear = StyleOverride.Merge(in glass, in clearBackdrop);
        Assert.True((mergedClear.FxPatch.Mask & NodeFxPatchMask.ClearBackdropGlass) != 0);
        Assert.Equal(NodeFxPatchMask.None, mergedClear.FxPatch.Mask & NodeFxPatchMask.BackdropGlass);
        StyleOverride chainedClear = glass.WithEffectPatch(new NodeEffectPatch(NodeEffectPatchMask.ClearBackdrop));
        Assert.True((chainedClear.FxPatch.Mask & NodeFxPatchMask.ClearBackdropGlass) != 0);
        Assert.Equal(NodeFxPatchMask.None, chainedClear.FxPatch.Mask & NodeFxPatchMask.BackdropGlass);

        // 3. FlutedGlass + WithGrain(0.08f) preserves FlutedGlass Fresnel intensity AND emits dedicated DitherGrain with 0.08f;
        //    ClearGrain / ClearDither sweep all descriptors cleanly (including ClearDither + SetGrain and LiquidGlass grain dedup).
        uint n2 = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(80f) });
        StyleOverride flutedGrain = StyleOverride.Empty.WithFlutedGlass(20f, 0.25f, 0f, fresnelRim: true).WithGrain(0.08f);
        b.ApplyStyleOverrideFx(n2, in flutedGrain);
        Assert.True(arena.TryGetNodeEffect(n2, out NodeEffectExt eff2));
        Assert.Equal((byte)2, eff2.FxDescriptorCount);
        Assert.Equal(GpuFxKind.FlutedGlass, arena.ActiveFxDescriptors[eff2.FxDescriptorStart].Kind);
        Assert.Equal(0.25f, arena.ActiveFxDescriptors[eff2.FxDescriptorStart].Param3);
        Assert.Equal(GpuFxKind.DitherGrain, arena.ActiveFxDescriptors[eff2.FxDescriptorStart + 1].Kind);
        Assert.Equal(0.08f, arena.ActiveFxDescriptors[eff2.FxDescriptorStart + 1].Param3);

        // ClearGrain on FlutedGlass + DitherGrain removes the trailing DitherGrain descriptor while keeping FlutedGlass.
        StyleOverride clearGrainOnly = StyleOverride.Empty.WithGrain(0f);
        b.ApplyStyleOverrideFx(n2, in clearGrainOnly);
        Assert.True(arena.TryGetNodeEffect(n2, out NodeEffectExt eff2AfterClearGrain));
        Assert.Equal((byte)1, eff2AfterClearGrain.FxDescriptorCount);
        Assert.Equal(GpuFxKind.FlutedGlass, arena.ActiveFxDescriptors[eff2AfterClearGrain.FxDescriptorStart].Kind);

        // LiquidGlass + Dither + Grain -> ClearDither clears Dither on DitherGrain while keeping Grain.
        uint n3 = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(80f) });
        StyleOverride glassDitherGrain = StyleOverride.Empty.WithLiquidGlass().WithDither(true).WithGrain(0.07f);
        b.ApplyStyleOverrideFx(n3, in glassDitherGrain);
        StyleOverride clearDitherOnly = StyleOverride.Empty.WithDither(false);
        b.ApplyStyleOverrideFx(n3, in clearDitherOnly);
        Assert.True(arena.TryGetNodeEffect(n3, out NodeEffectExt eff3));
        Assert.Equal((byte)2, eff3.FxDescriptorCount);
        GpuFxDescriptor dg3 = arena.ActiveFxDescriptors[eff3.FxDescriptorStart + 1];
        Assert.Equal(GpuFxKind.DitherGrain, dg3.Kind);
        Assert.Equal(GpuFxFlags.Grain, dg3.Flags);
        Assert.Equal(0.07f, dg3.Param3);

        // ClearDither + SetGrain on LiquidGlass(Dither) clears Dither on LiquidGlass and adds DitherGrain(Grain).
        uint n4 = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(80f) });
        StyleOverride glassDitherOnly = StyleOverride.Empty.WithLiquidGlass().WithDither(true);
        b.ApplyStyleOverrideFx(n4, in glassDitherOnly);
        StyleOverride clearDitherSetGrain = StyleOverride.Empty.WithDither(false).WithGrain(0.09f);
        b.ApplyStyleOverrideFx(n4, in clearDitherSetGrain);
        Assert.True(arena.TryGetNodeEffect(n4, out NodeEffectExt eff4));
        Assert.Equal((byte)2, eff4.FxDescriptorCount);
        Assert.Equal(GpuFxFlags.None, arena.ActiveFxDescriptors[eff4.FxDescriptorStart].Flags & GpuFxFlags.Dither);
        Assert.Equal(GpuFxFlags.Grain, arena.ActiveFxDescriptors[eff4.FxDescriptorStart + 1].Flags);

        // Direct AttachFxDescriptor(LiquidGlass with grainIntensity) followed by SetGrain deduplicates grain on LiquidGlass.
        uint n5 = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(80f) });
        GpuFxDescriptor lgWithGrain = GpuFxDescriptor.LiquidGlass(grainIntensity: 0.12f);
        b.AttachFxDescriptor(n5, in lgWithGrain);
        StyleOverride setGrainOnly = StyleOverride.Empty.WithGrain(0.05f);
        b.ApplyStyleOverrideFx(n5, in setGrainOnly);
        Assert.True(arena.TryGetNodeEffect(n5, out NodeEffectExt eff5));
        Assert.Equal((byte)2, eff5.FxDescriptorCount);
        Assert.Equal(GpuFxFlags.None, arena.ActiveFxDescriptors[eff5.FxDescriptorStart].Flags & GpuFxFlags.Grain);
        Assert.Equal(0f, arena.ActiveFxDescriptors[eff5.FxDescriptorStart].Seed);
        Assert.Equal(0.05f, arena.ActiveFxDescriptors[eff5.FxDescriptorStart + 1].Param3);

        // NodeFxPatch canonical unmasked defaults produce identical equality across clear/empty paths.
        Assert.Equal(NodeFxPatch.Empty, new NodeFxPatch(NodeFxPatchMask.None));
        Assert.Equal(StyleOverride.Empty.ClearShimmer(), StyleOverride.Empty.WithShimmer().ClearShimmer());
        Assert.Equal(StyleOverride.Empty.ClearRingGlow(), StyleOverride.Empty.WithRingGlow().ClearRingGlow());

        // 4. Invalid GpuFxKind is sanitized to None and rejected by AttachFxDescriptor; +Infinity never sets feature flags.
        var badKind = new GpuFxDescriptor { Kind = (GpuFxKind)99, LayerMode = GpuFxLayerMode.Overlay, Intensity = 1f };
        Assert.Equal(GpuFxKind.None, badKind.Sanitize().Kind);
        uint fxBefore = arena.FxDescriptorCount;
        b.AttachFxDescriptor(n2, in badKind);
        Assert.Equal(fxBefore, arena.FxDescriptorCount);

        GpuFxDescriptor infGlass = GpuFxDescriptor.LiquidGlass(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity, default, float.PositiveInfinity);
        Assert.Equal(0f, infGlass.Param0);
        Assert.Equal(0f, infGlass.Param1);
        Assert.Equal(0f, infGlass.Param2);
        Assert.Equal(0f, infGlass.Param3);
        Assert.Equal(0f, infGlass.Seed);
        Assert.Equal(GpuFxFlags.ThemeAwareFallback, infGlass.Flags);
        b.CloseBox();

        // 5. AttachSystemMaterialProvider attach/detach invalidates memoized child <SystemMaterial> (no stale NativeHost hole).
        using var matArena = new FrameArena();
        matArena.SetRenderCapabilities(RenderCapabilities.AllGpu);
        var host = new ComponentHost();
        using var matNhMgr = new NativeHostManager(new FakeNativeHostBackend());
        host.AttachNativeHostManager(matNhMgr);
        var provider = new FakeSystemMaterialProvider { IsSupported = true, ShouldReturnSurface = true };
        host.AttachSystemMaterialProvider(provider);
        var root = new MemoizedSystemMaterialRoot();
        ComponentId rootId = host.MountRoot(root);
        InteractionSnapshot empty = default;

        host.BeginRenderFrame();
        FrameBuilder mb1 = matArena.BeginFrame(300f, 200f, 1f, in empty, host);
        host.RenderRoot(ref mb1, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(ElementKind.NativeHost, matArena.ActiveNodes[1].Kind);

        // Detach provider -> memoized child MUST invalidate and emit opaque Container (zero unbacked transparent hole).
        host.AttachSystemMaterialProvider(null);
        host.BeginRenderFrame();
        FrameBuilder mb2 = matArena.BeginFrame(300f, 200f, 1f, in empty, host);
        host.RenderRoot(ref mb2, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(ElementKind.Container, matArena.ActiveNodes[1].Kind);

        // Re-attach provider -> memoized child MUST invalidate and upgrade back to NativeHost.
        host.AttachSystemMaterialProvider(provider);
        host.BeginRenderFrame();
        FrameBuilder mb3 = matArena.BeginFrame(300f, 200f, 1f, in empty, host);
        host.RenderRoot(ref mb3, rootId);
        host.PruneUnvisitedChildren();
        Assert.Equal(ElementKind.NativeHost, matArena.ActiveNodes[1].Kind);

        // 6. Symmetric diagnostics override preservation across ApplyStyleOverrideEffects and ApplyStyleOverrideFx.
        using var diagArena = new FrameArena();
        var diagHost = new ComponentHost();
        var diagRoot = new DiagnosticsSymmetryProbeComponent();
        ComponentId diagRootId = diagHost.MountRoot(diagRoot);

        // Direction A: diagnostics sets WithLiquidGlass(); component calls ClearBackdrop -> diagnostics LiquidGlass survives.
        StyleOverride diagGlass = StyleOverride.Empty.WithLiquidGlass(18f, 0.4f, 0.1f, 0.5f);
        diagHost.SetDiagnosticsStyleOverride(diagRootId, 101u, in diagGlass);
        diagHost.BeginRenderFrame();
        FrameBuilder db1 = diagArena.BeginFrame(300f, 200f, 1f, in empty, diagHost);
        diagHost.RenderRoot(ref db1, diagRootId);
        Assert.True(diagArena.TryGetNodeEffect(0u, out NodeEffectExt diagEffA));
        Assert.Equal((byte)1, diagEffA.FxDescriptorCount);
        Assert.Equal(GpuFxKind.LiquidGlass, diagArena.ActiveFxDescriptors[diagEffA.FxDescriptorStart].Kind);
        Assert.True((diagEffA.Flags & NodeEffectFlags.BackdropActive) != 0);

        // Direction B: diagnostics sets ClearBackdrop; component calls WithLiquidGlass() -> diagnostics ClearBackdrop wins.
        diagRoot.ApplyGlassInsteadOfClear = true;
        diagHost.SetDiagnosticsStyleOverride(diagRootId, 101u, in clearBackdrop);
        diagHost.BeginRenderFrame();
        FrameBuilder db2 = diagArena.BeginFrame(300f, 200f, 1f, in empty, diagHost);
        diagHost.RenderRoot(ref db2, diagRootId);
        Assert.False(diagArena.TryGetNodeEffect(0u, out _));
    }

    private sealed class DiagnosticsSymmetryProbeComponent : RaviaComponent
    {
        public bool ApplyGlassInsteadOfClear;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint idx = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(60f) }, selfId.Value, stableKey: 101u);
            if (ApplyGlassInsteadOfClear)
            {
                StyleOverride glass = StyleOverride.Empty.WithLiquidGlass();
                b.ApplyStyleOverrideFx(idx, in glass);
            }
            else
            {
                StyleOverride clear = StyleOverride.Empty.WithEffectPatch(new NodeEffectPatch(NodeEffectPatchMask.ClearBackdrop));
                b.ApplyStyleOverrideEffects(idx, in clear);
            }
        }
    }

    private sealed class MemoizedSystemMaterialRoot : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenBox(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 0u, out SystemMaterial? child, out ComponentId childId))
            {
                child = new SystemMaterial
                {
                    Material = WindowMaterial.Sidebar,
                    FallbackColor = ColorToken.FromHexRgba(0x1E293BFFu),
                    Style = StyleOverride.Empty.WithWidth(Dimension.Px(120f)).WithHeight(Dimension.Px(120f)),
                };
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 0u, child);
            }

            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class DefaultNoComputeBackend : IGpuViewportBackend
    {
        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => default;
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => default;
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => default;
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) { }
        public void DestroyBuffer(GpuBufferHandle handle) { }
        public void ExecuteViewportPass(GpuViewportHandle handle, ReadOnlySpan<GpuDrawCommand> commands, ReadOnlySpan<byte> inlineUniformBytes, float clearR, float clearG, float clearB, float clearA, float clearDepth, GpuLoadOp loadOp, GpuDepthLoadOp depthLoadOp) { }
    }

    private sealed class AllComputeOverloadsViewport : IGpuViewport
    {
        public void Render(ref GpuViewportRenderContext context)
        {
            GpuComputePipelineDescriptor desc = GpuComputePipelineDescriptor.Create("@compute fn cs_main() {}", storageBufferCount: 4);
            GpuComputePipelineHandle pipe = context.CreateComputePipeline(in desc);
            GpuBufferHandle b0 = context.CreateBuffer(GpuBufferUsage.Storage, 64u);
            GpuBufferHandle b1 = context.CreateBuffer(GpuBufferUsage.Storage, 64u);
            GpuBufferHandle b2 = context.CreateBuffer(GpuBufferUsage.Storage, 64u);
            GpuBufferHandle b3 = context.CreateBuffer(GpuBufferUsage.Storage, 64u);
            context.DispatchCompute(pipe, workgroupsX: 1u);
            context.DispatchCompute(pipe, b0, workgroupsX: 1u);
            context.DispatchCompute(pipe, b0, b1, b2, workgroupsX: 1u);
            context.DispatchCompute(pipe, b0, b1, b2, b3, workgroupsX: 1u);
            var direct = new GpuComputeDispatchCommand
            {
                Pipeline = pipe,
                StorageBuffer0 = b0,
                StorageBuffer1 = b1,
                StorageBuffer2 = b2,
                StorageBuffer3 = b3,
                StorageBufferCount = 4u,
                WorkgroupsX = 2u,
                WorkgroupsY = 1u,
                WorkgroupsZ = 1u,
            };
            context.DispatchCompute(in direct);
            context.DestroyComputePipeline(pipe);
        }
    }

    private sealed class DefaultDeviceInfoStub : IDeviceInfo
    {
        public bool IsSupported => true;
        public string Model => "TestModel";
        public string Manufacturer => "TestManufacturer";
        public string Name => "TestDevice";
        public string VersionString => "1.0";
        public DevicePlatformKind Platform => DevicePlatformKind.MacOS;
        public DeviceIdiomKind Idiom => DeviceIdiomKind.Desktop;
        public DeviceTypeKind DeviceType => DeviceTypeKind.Physical;
    }

    private sealed class MemoizedM13ChildComponent : RaviaComponent
    {
        public int RenderCount;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            uint container = b.OpenBox(Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(120f) }, selfId.Value, 1u);
            uint occluderNode = b.Box(Style.Default with { Width = Dimension.Px(80f), Height = Dimension.Px(40f) }, selfId.Value, 2u);
            StyleOverride fx = StyleOverride.Empty
                .WithLiquidGlass()
                .WithInnerShadow(new InnerShadow(0f, 1f, 4f, 0f, ColorToken.FromHexRgba(0x00000044u)));
            b.ApplyStyleOverrideFx(container, in fx);
            var scene = new LightSceneDesc
            {
                AmbientColor = ColorToken.FromHexRgba(0x111111FFu),
                AmbientIntensity = 0.2f,
                ShadowSoftness = 1f,
                MaxSteps = 16,
                Flags = LightSceneFlags.EnableShadows,
                ElevationScale = 1f,
            };
            ReadOnlySpan<LightSource> lights = [LightSource.Point(50f, 50f, ColorToken.FromHexRgba(0xFFFFFFFFu), z: 80f, radius: 150f, intensity: 1f)];
            ReadOnlySpan<LightOccluder> occluders = [LightOccluder.FromNode(occluderNode, elevation: 4f)];
            b.AttachLightScene(container, in scene, lights, occluders);
            b.CloseBox();
        }
    }

    private sealed class MemoizedM13RootComponent : RaviaComponent
    {
        private MemoizedM13ChildComponent? _child;
        public bool PrependSpacer;
        public int ChildRenderCount => _child?.RenderCount ?? 0;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenBox(Style.Default with { Width = Dimension.Px(400f), Height = Dimension.Px(300f) }, selfId.Value, 1u);
            if (PrependSpacer)
            {
                _ = b.Box(Style.Default with { Width = Dimension.Px(10f), Height = Dimension.Px(10f) }, selfId.Value, 2u);
            }

            if (!b.TryGetChild(selfId, callSiteId: 10u, stableKey: 0u, out MemoizedM13ChildComponent? child, out ComponentId childId))
            {
                child = new MemoizedM13ChildComponent();
                childId = b.MountChild(selfId, callSiteId: 10u, stableKey: 0u, child);
            }

            _child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class FaultingM13Child : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            uint n = b.Box(Style.Default with { Width = Dimension.Px(100f), Height = Dimension.Px(50f) }, selfId.Value, 1u);
            StyleOverride fx = StyleOverride.Empty
                .WithLiquidGlass()
                .WithInnerShadow(new InnerShadow(0f, 1f, 3f, 0f, ColorToken.FromHexRgba(0x00000044u)));
            b.ApplyStyleOverrideFx(n, in fx);
            var scene = new LightSceneDesc
            {
                AmbientColor = ColorToken.FromHexRgba(0x111111FFu),
                AmbientIntensity = 0.2f,
                ShadowSoftness = 1f,
                MaxSteps = 16,
                Flags = LightSceneFlags.EnableShadows,
                ElevationScale = 1f,
            };
            ReadOnlySpan<LightSource> lights = [LightSource.Point(10f, 10f, ColorToken.FromHexRgba(0xFFFFFFFFu), z: 40f, radius: 80f, intensity: 1f)];
            ReadOnlySpan<LightOccluder> occluders = [LightOccluder.FromNode(n, elevation: 2f)];
            b.AttachLightScene(n, in scene, lights, occluders);
            throw new InvalidOperationException("Simulated M13 child fault");
        }
    }

    private sealed class ErrorBoundaryM13RootComponent : RaviaComponent
    {
        public bool CaughtFault;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 0u, out ErrorBoundary? boundary, out ComponentId boundaryId))
            {
                boundary = new ErrorBoundary
                {
                    ChildContent = new RenderFragment(this, selfId, static (object target, scoped ref FrameBuilder fb, ComponentId ownerId, uint _) =>
                    {
                        if (!fb.TryGetChild(ownerId, callSiteId: 2u, stableKey: 0u, out FaultingM13Child? child, out ComponentId childId))
                        {
                            child = new FaultingM13Child();
                            childId = fb.MountChild(ownerId, callSiteId: 2u, stableKey: 0u, child);
                        }

                        fb.RenderChild(child, childId, paramsChanged: false);
                    }),
                    OnError = new RaviaCallback<Exception>(this, static (object target, Exception _) =>
                    {
                        ((ErrorBoundaryM13RootComponent)target).CaughtFault = true;
                    }),
                };
                boundaryId = b.MountChild(selfId, callSiteId: 1u, stableKey: 0u, boundary);
            }

            b.RenderChild(boundary, boundaryId, paramsChanged: false);
        }
    }

    private sealed class AccessibilityBeforeRenderProbeComponent : RaviaComponent
    {
        public bool SawLowPowerOnArena;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            SawLowPowerOnArena = b.Arena is { AccessibilityPreferences.LowPowerMode: true };
            _ = b.Box(Style.Default with { Width = Dimension.Px(50f), Height = Dimension.Px(50f) }, selfId.Value, 1u);
        }
    }

    private sealed class FakeNativeHostSurface : INativeHostSurface
    {
        public nint NativeViewHandle => (nint)0x1234;
    }

    [Fact]
    public void CodeReviewRegressions_DepthTruncationUnderlayBackendOpacityTailGrowthMemoAndComputeOrder()
    {
        InteractionSnapshot empty = default;

        // 1. OpenNativeHost, OpenVideo, and OpenSystemMaterial safely return NoneIndex on MaxDepth truncation (no OOB crash).
        using (var depthArena = new FrameArena())
        {
            var depthHost = new ComponentHost();
            using var depthNhMgr = new NativeHostManager(new FakeNativeHostBackend());
            depthHost.AttachNativeHostManager(depthNhMgr);
            depthHost.AttachSystemMaterialProvider(new FakeSystemMaterialProvider { IsSupported = true, ShouldReturnSurface = true });
            FrameBuilder b = depthArena.BeginFrame(400f, 300f, 1f, in empty, depthHost);
            for (int d = 0; d < FrameBuilder.MaxDepth; d++)
            {
                _ = b.OpenBox(Style.Default);
            }

            Assert.Equal(ElementNode.NoneIndex, b.OpenNativeHost(Style.Default, host: null, componentId: 1u, stableKey: 1u));
            b.CloseNativeHost();
            Assert.Equal(ElementNode.NoneIndex, b.OpenVideo(Style.Default, default, componentId: 1u, stableKey: 2u));
            b.CloseVideo();
            Assert.Equal(
                ElementNode.NoneIndex,
                b.OpenSystemMaterial(Style.Default, WindowMaterial.Sidebar, ColorToken.FromHexRgba(0x222222FFu), componentId: 1u, stableKey: 3u, ariaLabel: "Truncated"));
            b.CloseSystemMaterial();
            Assert.True(b.Truncated);
            for (int d = 0; d < FrameBuilder.MaxDepth; d++)
            {
                b.CloseBox();
            }
        }

        // 2. SystemMaterial requires an attached NativeHostManager with a live backend; missing manager or null backend degrades cleanly.
        using (var nhArena = new FrameArena())
        {
            var nhHost = new ComponentHost();
            var provider = new FakeSystemMaterialProvider { IsSupported = true, ShouldReturnSurface = true };
            nhHost.AttachSystemMaterialProvider(provider);
            nhArena.SetRenderCapabilities(RenderCapabilities.AllGpu);

            // No NativeHostManager attached -> degrades to opaque Container.
            FrameBuilder bNoMgr = nhArena.BeginFrame(300f, 200f, 1f, in empty, nhHost);
            uint n0 = bNoMgr.OpenSystemMaterial(Style.Default, WindowMaterial.Sidebar, ColorToken.FromHexRgba(0x112233FFu), 1u, 10u);
            bNoMgr.CloseSystemMaterial();
            Assert.Equal(ElementKind.Container, nhArena.ActiveNodes[(int)n0].Kind);
            Assert.Equal(ColorToken.FromHexRgba(0x112233FFu), nhArena.ActiveNodes[(int)n0].Style.Background);

            // NativeHostManager with null backend (headless) -> degrades to opaque Container.
            using var headlessNhMgr = new NativeHostManager(backend: null);
            nhHost.AttachNativeHostManager(headlessNhMgr);
            FrameBuilder bNullBackend = nhArena.BeginFrame(300f, 200f, 1f, in empty, nhHost);
            uint n1 = bNullBackend.OpenSystemMaterial(Style.Default, WindowMaterial.Sidebar, ColorToken.FromHexRgba(0x112233FFu), 1u, 10u);
            bNullBackend.CloseSystemMaterial();
            Assert.Equal(ElementKind.Container, nhArena.ActiveNodes[(int)n1].Kind);

            // Rebinding a live backend enables NativeHost; rebinding back to null degrades cleanly.
            var liveBackend = new FakeNativeHostBackend();
            headlessNhMgr.RebindBackend(liveBackend);
            FrameBuilder bLive = nhArena.BeginFrame(300f, 200f, 1f, in empty, nhHost);
            uint n2 = bLive.OpenSystemMaterial(Style.Default, WindowMaterial.Sidebar, ColorToken.FromHexRgba(0x112233FFu), 1u, 10u);
            bLive.CloseSystemMaterial();
            Assert.Equal(ElementKind.NativeHost, nhArena.ActiveNodes[(int)n2].Kind);

            headlessNhMgr.RebindBackend(null);
            FrameBuilder bDetached = nhArena.BeginFrame(300f, 200f, 1f, in empty, nhHost);
            uint n3 = bDetached.OpenSystemMaterial(Style.Default, WindowMaterial.Sidebar, ColorToken.FromHexRgba(0x112233FFu), 1u, 10u);
            bDetached.CloseSystemMaterial();
            Assert.Equal(ElementKind.Container, nhArena.ActiveNodes[(int)n3].Kind);
            nhHost.AttachNativeHostManager(null);
        }

        // 3 & 4. ResolveFallbackFill rejects translucent fills and evaluates active ThemePalette alpha accurately.
        ColorToken translucentLiteral = ColorToken.FromHexRgba(0xFFFFFF20u);
        ColorToken translucentTheme = ColorToken.FromThemeOpacity(ThemeColorId.Surface, 50);
        ColorToken opaqueSurface = ColorToken.FromTheme(ThemeColorId.SurfaceElevated);
        Assert.Equal(opaqueSurface, FxFallbackPolicy.ResolveFallbackFill(translucentLiteral, translucentTheme, opaqueSurface));
        Assert.Equal(ColorToken.FromTheme(ThemeColorId.Surface), FxFallbackPolicy.ResolveFallbackFill(translucentLiteral, translucentTheme, translucentLiteral));

        ThemePalette dark = ThemePalettes.Dark;
        Assert.False(FxFallbackPolicy.IsOpaque(ColorToken.FromTheme(ThemeColorId.Shadow), in dark));
        Assert.True(FxFallbackPolicy.IsOpaque(ColorToken.FromTheme(ThemeColorId.Surface), in dark));
        Assert.Equal(
            ColorToken.FromTheme(ThemeColorId.Surface),
            FxFallbackPolicy.ResolveFallbackFill(
                ColorToken.FromTheme(ThemeColorId.Shadow),
                ColorToken.FromTheme(ThemeColorId.Selection),
                ColorToken.FromTheme(ThemeColorId.ScrollbarThumb),
                in dark));

        // Even if Surface itself is translucent in a custom palette, palette-aware fallback produces a guaranteed-opaque literal.
        ThemePalette customTranslucentPalette = ThemePalettes.Dark;
        customTranslucentPalette.SetColor(ThemeColorId.Surface, new ThemeColorRgba(0.2f, 0.3f, 0.4f, 0.5f));
        ColorToken guaranteedOpaque = FxFallbackPolicy.ResolveFallbackFill(
            translucentLiteral,
            ColorToken.FromTheme(ThemeColorId.Surface),
            ColorToken.FromTheme(ThemeColorId.Surface),
            in customTranslucentPalette);
        Assert.True(FxFallbackPolicy.IsOpaque(guaranteedOpaque, in customTranslucentPalette));

        // Translucent theme slot (Selection) permits SystemMaterial NativeHost emission when active, and falls back to opaque when degraded.
        using (var palArena = new FrameArena())
        {
            var palHost = new ComponentHost();
            using var palMgr = new NativeHostManager(new FakeNativeHostBackend());
            palHost.AttachNativeHostManager(palMgr);
            palHost.AttachSystemMaterialProvider(new FakeSystemMaterialProvider { IsSupported = true, ShouldReturnSurface = true });
            palArena.SetActivePalette(in dark);
            palArena.SetRenderCapabilities(RenderCapabilities.AllGpu);
            FrameBuilder bActive = palArena.BeginFrame(300f, 200f, 1f, in empty, palHost);
            uint nActive = bActive.OpenSystemMaterial(
                Style.Default with { Background = ColorToken.FromTheme(ThemeColorId.Selection) },
                WindowMaterial.Sidebar,
                translucentLiteral,
                1u,
                20u);
            bActive.CloseSystemMaterial();
            Assert.Equal(ElementKind.NativeHost, palArena.ActiveNodes[(int)nActive].Kind);

            palArena.SetRenderCapabilities(RenderCapabilities.None);
            FrameBuilder bDegraded = palArena.BeginFrame(300f, 200f, 1f, in empty, palHost);
            uint nDeg = bDegraded.OpenSystemMaterial(
                Style.Default with { Background = ColorToken.FromTheme(ThemeColorId.Selection) },
                WindowMaterial.Sidebar,
                translucentLiteral,
                1u,
                20u);
            bDegraded.CloseSystemMaterial();
            Assert.Equal(ElementKind.Container, palArena.ActiveNodes[(int)nDeg].Kind);
            Assert.True(FxFallbackPolicy.IsOpaque(palArena.ActiveNodes[(int)nDeg].Style.Background, in dark));
            palHost.AttachNativeHostManager(null);
        }

        // 6. FrameLoopController.SetRenderCapabilities wakes an idle demand-driven loop and avoids spurious redraws on identical masks.
        using (var loopArena = new FrameArena())
        {
            var loopScene = new ComponentScene<SystemMaterial>(new SystemMaterial { Material = WindowMaterial.Glass });
            var mockRenderer = new RecordingFrameRenderer();
            var controller = new FrameLoopController(loopScene, loopArena, mockRenderer, ViewportMetrics.FromLogical(300f, 200f, 1f));
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.False(controller.IsDirty);
            Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);

            Assert.True(controller.SetRenderCapabilities(RenderCapabilities.None));
            Assert.True(controller.IsDirty);
            Assert.Equal(FrameStepKind.FullRender, controller.StepIfDirty().Kind);
            Assert.Equal(RenderCapabilities.None, mockRenderer.LastCapabilityMask);
            Assert.False(controller.IsDirty);
            Assert.False(controller.SetRenderCapabilities(RenderCapabilities.None));
            Assert.False(controller.IsDirty);
        }

        // 7. Same-instance provider state mutations (IsSupported / AvailabilityEpoch / InvalidateSystemMaterialProvider) invalidate memoized subtrees.
        using (var memoArena = new FrameArena())
        {
            var memoHost = new ComponentHost();
            using var memoMgr = new NativeHostManager(new FakeNativeHostBackend());
            memoHost.AttachNativeHostManager(memoMgr);
            var provider = new FakeSystemMaterialProvider { IsSupported = true, ShouldReturnSurface = true };
            memoHost.AttachSystemMaterialProvider(provider);
            var root = new MemoizedSystemMaterialRootComponent();
            ComponentId rootId = memoHost.MountRoot(root);
            memoArena.SetRenderCapabilities(RenderCapabilities.AllGpu);

            // Frame 1: initial render -> NativeHost.
            memoHost.BeginRenderFrame();
            FrameBuilder f1 = memoArena.BeginFrame(300f, 200f, 1f, in empty, memoHost);
            memoHost.RenderRoot(ref f1, rootId);
            Assert.Equal(1, root.ChildRenderCount);
            Assert.Equal(ElementKind.NativeHost, memoArena.ActiveNodes[1].Kind);

            // Frame 2: dirty root only with unchanged provider -> child hits memoization.
            memoHost.MarkComponentDirty(rootId);
            memoHost.BeginRenderFrame();
            FrameBuilder f2 = memoArena.BeginFrame(300f, 200f, 1f, in empty, memoHost);
            memoHost.RenderRoot(ref f2, rootId);
            Assert.Equal(1, root.ChildRenderCount);

            // Frame 3: flip IsSupported on the SAME provider instance -> child MUST re-render and degrade to Container.
            provider.IsSupported = false;
            memoHost.MarkComponentDirty(rootId);
            memoHost.BeginRenderFrame();
            FrameBuilder f3 = memoArena.BeginFrame(300f, 200f, 1f, in empty, memoHost);
            memoHost.RenderRoot(ref f3, rootId);
            Assert.Equal(2, root.ChildRenderCount);
            Assert.Equal(ElementKind.Container, memoArena.ActiveNodes[1].Kind);

            // Frame 4: restore IsSupported and bump AvailabilityEpoch with ShouldReturnSurface=false -> child MUST re-render.
            provider.IsSupported = true;
            provider.ShouldReturnSurface = false;
            provider.AvailabilityEpoch = 2u;
            memoHost.InvalidateSystemMaterialProvider();
            Assert.True(memoHost.HasDirtyComponents);
            memoHost.BeginRenderFrame();
            FrameBuilder f4 = memoArena.BeginFrame(300f, 200f, 1f, in empty, memoHost);
            memoHost.RenderRoot(ref f4, rootId);
            Assert.Equal(3, root.ChildRenderCount);
            Assert.Equal(ElementKind.Container, memoArena.ActiveNodes[1].Kind);

            // Frame 5: bump AvailabilityEpoch again with ShouldReturnSurface=true -> child MUST re-render back to NativeHost.
            provider.ShouldReturnSurface = true;
            provider.AvailabilityEpoch = 3u;
            memoHost.MarkComponentDirty(rootId);
            memoHost.BeginRenderFrame();
            FrameBuilder f5 = memoArena.BeginFrame(300f, 200f, 1f, in empty, memoHost);
            memoHost.RenderRoot(ref f5, rootId);
            Assert.Equal(4, root.ChildRenderCount);
            Assert.Equal(ElementKind.NativeHost, memoArena.ActiveNodes[1].Kind);
            memoHost.AttachNativeHostManager(null);
        }

        // 8. Sequential AttachFxDescriptor grows the tail slice in place (4 attachments consume 4 slots, not 10, and fill exact capacity 256).
        using (var fxArena = new FrameArena())
        {
            FrameBuilder bf = fxArena.BeginFrame(400f, 300f, 1f);
            _ = bf.OpenBox(Style.Default);
            var ditherFx = new GpuFxDescriptor { Kind = GpuFxKind.DitherGrain, LayerMode = GpuFxLayerMode.Overlay, Flags = GpuFxFlags.Dither | GpuFxFlags.Grain, Intensity = 1f, Param3 = 0.05f };
            var shimmerFx = new GpuFxDescriptor { Kind = GpuFxKind.Shimmer, LayerMode = GpuFxLayerMode.Overlay, Intensity = 1f, Param0 = 1f, Param1 = 0.3f, Color0 = ColorToken.FromHexRgba(0xFFFFFF44u) };
            var ringFx = new GpuFxDescriptor { Kind = GpuFxKind.RingGlow, LayerMode = GpuFxLayerMode.Overlay, Intensity = 1f, Param0 = 8f, Color0 = ColorToken.FromHexRgba(0x38BDF8FFu) };
            for (int i = 0; i < 63; i++)
            {
                uint n = bf.Box(Style.Default);
                bf.AttachFxDescriptor(n, GpuFxDescriptor.LiquidGlass(8f, 0.2f, 0f, 0.2f));
                bf.AttachFxDescriptor(n, in ditherFx);
                bf.AttachFxDescriptor(n, in shimmerFx);
                bf.AttachFxDescriptor(n, in ringFx);
            }

            Assert.Equal(252u, fxArena.FxDescriptorCount);
            uint tailNode = bf.Box(Style.Default);
            bf.AttachFxDescriptor(tailNode, GpuFxDescriptor.LiquidGlass(8f, 0.2f, 0f, 0.2f));
            bf.AttachFxDescriptor(tailNode, in ditherFx);
            bf.AttachFxDescriptor(tailNode, in shimmerFx);
            bf.AttachFxDescriptor(tailNode, in ringFx);
            Assert.Equal((uint)FrameArena.MaxFxDescriptors, fxArena.FxDescriptorCount);
            Assert.Equal(4, fxArena.GetNodeFxDescriptors(tailNode).Length);

            // InnerShadow tail update reuses slot in place without leaking capacity.
            var inner1 = new InnerShadow(0f, 1f, 4f, 0f, ColorToken.FromHexRgba(0x00000044u));
            var inner2 = new InnerShadow(1f, 2f, 6f, 0f, ColorToken.FromHexRgba(0x11223388u));
            bf.AttachInnerShadows(tailNode, [inner1]);
            Assert.Equal(1u, fxArena.InnerShadowCount);
            bf.AttachInnerShadows(tailNode, [inner1, inner2]);
            Assert.Equal(2u, fxArena.InnerShadowCount);
            bf.CloseBox();
        }

        // 10. Compute dispatch before Draw succeeds; interleaving DispatchCompute AFTER Draw throws InvalidOperationException.
        using (var compArena = new FrameArena())
        {
            var compHost = new ComponentHost();
            var backend = new FakeComputeViewportBackend();
            using var vpMgr = new GpuViewportManager(backend);
            vpMgr.BindSlotTable(compHost.ViewportSlots);

            var validPreDrawVp = new OrderedComputeThenDrawViewport(interleaveAfterDraw: false);
            FrameBuilder bOk = compArena.BeginFrame(200f, 200f, 1f, in empty, compHost);
            uint vpOk = bOk.OpenGpuViewport(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) }, validPreDrawVp, 1u, 1u);
            bOk.CloseGpuViewport();
            compArena.GetActiveLayoutBoxesPointer()[vpOk] = new LayoutBox(0f, 0f, 64f, 64f, 64f, 64f);
            vpMgr.PrepareViewports(compArena, compHost.ViewportSlots);
            Assert.Equal(1, backend.DispatchedComputes);

            var invalidInterleaveVp = new OrderedComputeThenDrawViewport(interleaveAfterDraw: true);
            FrameBuilder bBad = compArena.BeginFrame(200f, 200f, 1f, in empty, compHost);
            uint vpBad = bBad.OpenGpuViewport(Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) }, invalidInterleaveVp, 1u, 2u);
            bBad.CloseGpuViewport();
            compArena.GetActiveLayoutBoxesPointer()[vpBad] = new LayoutBox(0f, 0f, 64f, 64f, 64f, 64f);
            Assert.Throws<InvalidOperationException>(() => vpMgr.PrepareViewports(compArena, compHost.ViewportSlots));
        }
    }

    private sealed class FakeNativeHostBackend : INativeHostBackend
    {
        public void SetUnderlayModeActive(bool active) { }
        public void AttachUnderlay(uint hostId, INativeHostSurface surface) { }
        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement) { }
        public void DetachUnderlay(uint hostId, INativeHostSurface surface) { }
    }

    private sealed class RecordingFrameRenderer : IFrameRenderer
    {
        public RenderCapabilities LastCapabilityMask { get; private set; } = RenderCapabilities.AllGpu;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            LastCapabilityMask = arena.BuildPacket().CapabilityMask;
            return default;
        }
        public RaviaRenderStats RedrawCached() => default;
    }

    private sealed class MemoizedSystemMaterialRootComponent : RaviaComponent
    {
        private MemoizedSystemMaterialChildComponent? _child;
        public int ChildRenderCount => _child?.RenderCount ?? 0;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            _ = b.OpenBox(Style.Default with { Width = Dimension.Px(300f), Height = Dimension.Px(200f) }, selfId.Value, 1u);
            if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 1u, out MemoizedSystemMaterialChildComponent? child, out ComponentId childId))
            {
                child = new MemoizedSystemMaterialChildComponent();
                childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 1u, child);
            }

            _child = child;
            b.RenderChild(child, childId, paramsChanged: false);
            b.CloseBox();
        }
    }

    private sealed class MemoizedSystemMaterialChildComponent : RaviaComponent
    {
        public int RenderCount;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            RenderCount++;
            _ = b.OpenSystemMaterial(
                Style.Default with { Width = Dimension.Px(200f), Height = Dimension.Px(100f) },
                WindowMaterial.Sidebar,
                ColorToken.FromHexRgba(0x223344FFu),
                selfId.Value,
                stableKey: 77u);
            b.CloseSystemMaterial();
        }
    }

    private sealed class OrderedComputeThenDrawViewport(bool interleaveAfterDraw) : IGpuViewport
    {
        public void Render(ref GpuViewportRenderContext context)
        {
            context.Clear(0f, 0f, 0f, 1f);
            var desc = GpuComputePipelineDescriptor.Create("@compute @workgroup_size(1) fn main() {}", entryPoint: "main");
            GpuComputePipelineHandle csPipe = context.CreateComputePipeline(in desc);
            if (!interleaveAfterDraw)
            {
                context.DispatchCompute(csPipe, workgroupsX: 1u);
                context.Draw(3u);
            }
            else
            {
                context.Draw(3u);
                context.DispatchCompute(csPipe, workgroupsX: 1u);
            }

            context.DestroyComputePipeline(csPipe);
        }
    }

    private sealed class FakeSystemMaterialProvider : ISystemMaterialProvider
    {
        private readonly FakeNativeHostSurface _surface = new();
        public bool IsSupported { get; set; }
        public uint AvailabilityEpoch { get; set; }
        public bool ShouldReturnSurface { get; set; }

        public bool TryAcquireMaterialSurface(
            ComponentId componentId,
            uint stableKey,
            WindowMaterial material,
            [MaybeNullWhen(false)] out INativeHostSurface surface)
        {
            if (IsSupported && ShouldReturnSurface)
            {
                surface = _surface;
                return true;
            }

            surface = null;
            return false;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ComputeUniform16
    {
        public float Time;
        public float Dt;
        public uint Count;
        public uint Seed;
    }

    private sealed class FakeComputeViewport : IGpuViewport
    {
        public bool SawSupportsCompute;

        public void Render(ref GpuViewportRenderContext context)
        {
            SawSupportsCompute = context.SupportsCompute;
            GpuComputePipelineDescriptor desc = GpuComputePipelineDescriptor.Create<ComputeUniform16>(
                "@compute @workgroup_size(64) fn cs_main() {}",
                entryPoint: "cs_main",
                storageBufferCount: 2,
                storageBufferReadOnlyMask: 0b01u);
            GpuComputePipelineHandle pipe = context.CreateComputePipeline(in desc);
            GpuBufferHandle buf0 = context.CreateBuffer(GpuBufferUsage.Storage | GpuBufferUsage.CopyDst, 256u);
            GpuBufferHandle buf1 = context.CreateBuffer(GpuBufferUsage.Storage | GpuBufferUsage.Vertex, 256u);

            var uniform = new ComputeUniform16 { Time = 1.5f, Dt = 0.016f, Count = 64u, Seed = 7u };
            context.SetUniform(in uniform);
            context.DispatchCompute(pipe, buf0, buf1, workgroupsX: 4u);
            context.DispatchCompute(pipe, buf0, buf1, workgroupsX: 8u, workgroupsY: 4u);
            context.DestroyComputePipeline(pipe);
            context.DestroyBuffer(buf0);
            context.DestroyBuffer(buf1);
        }
    }

    private sealed class FakeComputeViewportBackend : IGpuViewportBackend
    {
        private uint _nextId = 1;
        public int CreatedComputePipelines;
        public int DestroyedComputePipelines;
        public int DispatchedComputes;
        public GpuComputeDispatchCommand LastDispatch;
        public byte[] LastUniformBytes = [];

        public bool SupportsCompute => true;
        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(_nextId++, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => new(_nextId++, 1u);
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => new(_nextId++, 1u);
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) { }
        public void DestroyBuffer(GpuBufferHandle handle) { }
        public void ExecuteViewportPass(
            GpuViewportHandle handle,
            ReadOnlySpan<GpuDrawCommand> commands,
            ReadOnlySpan<byte> inlineUniformBytes,
            float clearR,
            float clearG,
            float clearB,
            float clearA,
            float clearDepth,
            GpuLoadOp loadOp,
            GpuDepthLoadOp depthLoadOp)
        {
        }

        public GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor)
        {
            CreatedComputePipelines++;
            return new GpuComputePipelineHandle(_nextId++, 1u);
        }

        public void DestroyComputePipeline(GpuComputePipelineHandle handle) => DestroyedComputePipelines++;

        public void DispatchCompute(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
        {
            DispatchedComputes++;
            LastDispatch = command;
            LastUniformBytes = inlineUniformBytes.ToArray();
        }
    }
}
