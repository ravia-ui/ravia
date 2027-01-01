using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;
using static Ravia.Tests.PreWave6AbiSyncTestsSupport;

namespace Ravia.Portable.Tests;

public sealed unsafe class PreWave6AbiSyncTests
{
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
}
