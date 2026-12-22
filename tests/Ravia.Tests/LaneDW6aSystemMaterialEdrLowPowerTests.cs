using System.Diagnostics.CodeAnalysis;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.MacOS;
using Xunit;

namespace Ravia.Tests;

public sealed class LaneDW6aSystemMaterialEdrLowPowerTests
{
    // MF-1: MacOsMaterialPolicy maps all materials, probes NSGlassEffectView with fallback, masks corners, and sanitizes EDR.
    [Fact]
    public void MF1_MacOsMaterialPolicy_MapsMaterials_ProbesGlass_CornerMasks_AndSanitizesEdr()
    {
        // Glass routes to NSGlassEffectView on macOS 26+ and falls back to NSVisualEffectView HUDWindow on macOS < 26.
        MacOsMaterialResolution glass26 = MacOsMaterialPolicy.Resolve(
            WindowMaterial.Glass,
            glassClassAvailable: true,
            systemMaterialCapabilityEnabled: true,
            degradeGlass: false);
        Assert.True(glass26.IsActive);
        Assert.Equal(MacOsMaterialViewKind.GlassEffectView, glass26.ViewKind);
        Assert.Equal(MacOsMaterialPolicy.NsGlassEffectViewStyleRegular, glass26.NsGlassEffectStyle);

        MacOsMaterialResolution glassLegacy = MacOsMaterialPolicy.Resolve(
            WindowMaterial.Glass,
            glassClassAvailable: false,
            systemMaterialCapabilityEnabled: true,
            degradeGlass: false);
        Assert.True(glassLegacy.IsActive);
        Assert.Equal(MacOsMaterialViewKind.VisualEffectView, glassLegacy.ViewKind);
        Assert.Equal(MacOsMaterialPolicy.NsVisualEffectMaterialHudWindow, glassLegacy.NsVisualEffectMaterial);

        // Semantic AppKit materials stay on NSVisualEffectView even when NSGlassEffectView exists.
        AssertVisualEffect(WindowMaterial.Sidebar, MacOsMaterialPolicy.NsVisualEffectMaterialSidebar);
        AssertVisualEffect(WindowMaterial.Header, MacOsMaterialPolicy.NsVisualEffectMaterialHeaderView);
        AssertVisualEffect(WindowMaterial.Popover, MacOsMaterialPolicy.NsVisualEffectMaterialPopover);
        AssertVisualEffect(WindowMaterial.HudWindow, MacOsMaterialPolicy.NsVisualEffectMaterialHudWindow);
        AssertVisualEffect(WindowMaterial.UnderWindowBackground, MacOsMaterialPolicy.NsVisualEffectMaterialUnderWindowBackground);

        // Disabled capability, ReducedTransparency/degradeGlass, or None always yield Inactive.
        Assert.False(MacOsMaterialPolicy.Resolve(WindowMaterial.None, true, true, false).IsActive);
        Assert.False(MacOsMaterialPolicy.Resolve(WindowMaterial.Glass, true, systemMaterialCapabilityEnabled: false, degradeGlass: false).IsActive);
        Assert.False(MacOsMaterialPolicy.Resolve(WindowMaterial.Sidebar, true, systemMaterialCapabilityEnabled: true, degradeGlass: true).IsActive);
        Assert.False(MacOsMaterialPolicy.Resolve((WindowMaterial)99, true, true, false).IsActive);

        // Corner mask: uniform all-four vs partial maskedCorners vs mixed asymmetric min fallback.
        MacOsCornerMask uniformAll = MacOsMaterialPolicy.ResolveCornerMask(Corners.All(12f));
        Assert.Equal(12.0, uniformAll.CornerRadius, 3);
        Assert.Equal(MacOsCornerMask.AllCornersMask, uniformAll.CaMaskedCorners);
        Assert.True(uniformAll.IsAllFourUniform);

        MacOsCornerMask leftOnly = MacOsMaterialPolicy.ResolveCornerMask(new Corners(16f, 0f, 0f, 16f));
        Assert.Equal(16.0, leftOnly.CornerRadius, 3);
        Assert.Equal(MacOsCornerMask.TopLeftMask | MacOsCornerMask.BottomLeftMask, leftOnly.CaMaskedCorners);
        Assert.False(leftOnly.IsAllFourUniform);

        MacOsCornerMask mixedAsymmetric = MacOsMaterialPolicy.ResolveCornerMask(new Corners(20f, 8f, 4f, 12f));
        Assert.Equal(4.0, mixedAsymmetric.CornerRadius, 3);
        Assert.Equal(MacOsCornerMask.AllCornersMask, mixedAsymmetric.CaMaskedCorners);
        Assert.False(mixedAsymmetric.IsAllFourUniform);

        MacOsCornerMask zeroCorners = MacOsMaterialPolicy.ResolveCornerMask(Corners.Zero);
        Assert.Equal(0.0, zeroCorners.CornerRadius, 3);
        Assert.True(zeroCorners.IsAllFourUniform);

        // EDR headroom sanitization and surface flags.
        Assert.Equal(1.0f, MacOsMaterialPolicy.SanitizeEdrHeadroom(double.NaN));
        Assert.Equal(1.0f, MacOsMaterialPolicy.SanitizeEdrHeadroom(double.PositiveInfinity));
        Assert.Equal(1.0f, MacOsMaterialPolicy.SanitizeEdrHeadroom(-2.0));
        Assert.Equal(1.0f, MacOsMaterialPolicy.SanitizeEdrHeadroom(0.5));
        Assert.Equal(1.0f, MacOsMaterialPolicy.SanitizeEdrHeadroom(1.0));
        Assert.Equal(2.5f, MacOsMaterialPolicy.SanitizeEdrHeadroom(2.5));
        Assert.Equal(MacOsMaterialPolicy.MaxEdrHeadroom, MacOsMaterialPolicy.SanitizeEdrHeadroom(64.0));

        Assert.Equal(RaviaSurfaceFlags.EnableEdr, MacOsMaterialPolicy.ResolveSurfaceFlags(true, true));
        Assert.Equal(RaviaSurfaceFlags.None, MacOsMaterialPolicy.ResolveSurfaceFlags(true, false));
        Assert.Equal(RaviaSurfaceFlags.None, MacOsMaterialPolicy.ResolveSurfaceFlags(false, true));

        // Opaque-fill idle bypass & M14 window backdrop check.
        Assert.True(MacOsMaterialPolicy.ShouldUseTransparentWindowBackdrop(WindowMaterial.UnderWindowBackground, true, false, rootBackgroundOpaque: false));
        Assert.False(MacOsMaterialPolicy.ShouldUseTransparentWindowBackdrop(WindowMaterial.UnderWindowBackground, true, false, rootBackgroundOpaque: true));
        Assert.False(MacOsMaterialPolicy.ShouldUseTransparentWindowBackdrop(WindowMaterial.UnderWindowBackground, false, false, rootBackgroundOpaque: false));
        Assert.False(MacOsMaterialPolicy.ShouldUseTransparentWindowBackdrop(WindowMaterial.UnderWindowBackground, true, true, rootBackgroundOpaque: false));

        static void AssertVisualEffect(WindowMaterial m, nint expectedNsMaterial)
        {
            MacOsMaterialResolution res = MacOsMaterialPolicy.Resolve(m, glassClassAvailable: true, systemMaterialCapabilityEnabled: true, degradeGlass: false);
            Assert.True(res.IsActive);
            Assert.Equal(MacOsMaterialViewKind.VisualEffectView, res.ViewKind);
            Assert.Equal(expectedNsMaterial, res.NsVisualEffectMaterial);
        }
    }

    // MF-2: M14 disabled capabilities keep opaque readable backgrounds and zero unbacked transparent holes
    // for BOTH region-scoped <SystemMaterial> AND window-level-only (HasNativeHosts == false) scenes.
    [Fact]
    public void MF2_M14DisabledCapabilities_WindowAndRegionSystemMaterialAndEdr_KeepOpaqueReadableBackground_ZeroHoles()
    {
        // (a) Region-scoped <SystemMaterial> scene.
        using (var arena = new FrameArena())
        {
            var backend = new RecordingNativeHostBackend();
            var renderer = new FakeFrameRenderer();
            var provider = new FakeSystemMaterialProvider { IsSupported = true };
            var root = new RegionMaterialTestComponent { Material = WindowMaterial.Sidebar };
            var scene = new ComponentScene<RegionMaterialTestComponent>(root);
            using var nativeHosts = new NativeHostManager(backend);
            scene.AttachNativeHostManager(nativeHosts);
            scene.AttachSystemMaterialProvider(provider);

            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f))
            {
                NativeOverlaySink = backend,
            };
            controller.SetWindowMaterialTransparentBackdropRequested(true);

            // Active capabilities: region emits NativeHost underlay and activates transparent swapchain.
            _ = controller.StepIfDirty();
            Assert.True(controller.IsTransparentSwapchainActive);
            Assert.True(HasNodeOfKind(arena, ElementKind.NativeHost));
            Assert.True(backend.VisibleTrueUnderlayCount > 0);

            // Disable SystemMaterial & ExtendedDynamicRange (M14 software/degraded path).
            RenderCapabilities changedMask = RenderCapabilities.AllGpu;
            controller.SetRenderCapabilitiesChangedHandler(caps => changedMask = caps);
            bool changed = controller.SetRenderCapabilities(RenderCapabilities.StandardGpu);
            Assert.True(changed);
            Assert.Equal(RenderCapabilities.StandardGpu, changedMask);

            _ = controller.StepIfDirty();
            Assert.False(controller.IsTransparentSwapchainActive);
            Assert.False(controller.IsWindowMaterialBackdropActiveForFrame);
            Assert.False(HasNodeOfKind(arena, ElementKind.NativeHost));
            Assert.Equal(0, backend.VisibleTrueUnderlayCount);
            Assert.False(backend.LastSyncedTransparentSwapchain);
            Assert.True(AllMaterialContainersOpaque(arena));
        }

        // (b) Window-level-only scene (HasNativeHosts == false, non-opaque root).
        using (var arena = new FrameArena())
        {
            var backend = new RecordingNativeHostBackend();
            var renderer = new FakeFrameRenderer();
            var root = new PlainRootComponent { RootBackground = ColorToken.Transparent };
            var scene = new ComponentScene<PlainRootComponent>(root);
            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f))
            {
                NativeOverlaySink = backend,
            };
            controller.SetWindowMaterialTransparentBackdropRequested(true);

            _ = controller.StepIfDirty();
            Assert.False(scene.HasNativeHosts);
            Assert.True(controller.IsWindowMaterialBackdropActiveForFrame);
            Assert.True(controller.IsTransparentSwapchainActive);
            Assert.True(backend.LastSyncedTransparentSwapchain);

            // M14 disables SystemMaterial & EDR: swapchain immediately restores opaque, zero unbacked holes.
            _ = controller.SetRenderCapabilities(RenderCapabilities.None);
            _ = controller.StepIfDirty();
            Assert.False(controller.IsWindowMaterialBackdropActiveForFrame);
            Assert.False(controller.IsTransparentSwapchainActive);
            Assert.False(backend.LastSyncedTransparentSwapchain);
        }
    }

    // MF-3: Opaque-fill idle bypass skips hole-punch & transparent swapchain on BOTH <SystemMaterial Class="bg-app">
    // and window-level WindowMaterial with HasNativeHosts == false, while respecting VisualEffect.Opacity < 1.
    [Fact]
    public void MF3_SystemMaterial_OpaqueFillIdleBypass_SkipsHolePunchAndTransparentSwapchain()
    {
        // (a) Region-scoped <SystemMaterial> with opaque fill skips TryAcquireMaterialSurface & NativeHost.
        using (var arena = new FrameArena())
        {
            var backend = new RecordingNativeHostBackend();
            var renderer = new FakeFrameRenderer();
            var provider = new FakeSystemMaterialProvider { IsSupported = true };
            var root = new RegionMaterialTestComponent
            {
                Material = WindowMaterial.Glass,
                RegionBackground = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            var scene = new ComponentScene<RegionMaterialTestComponent>(root);
            using var nativeHosts = new NativeHostManager(backend);
            scene.AttachNativeHostManager(nativeHosts);
            scene.AttachSystemMaterialProvider(provider);

            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f))
            {
                NativeOverlaySink = backend,
            };

            _ = controller.StepIfDirty();
            Assert.Equal(0, provider.AcquireCallCount);
            Assert.False(HasNodeOfKind(arena, ElementKind.NativeHost));
            Assert.False(controller.IsTransparentSwapchainActive);
        }

        // (b) Window-level-only (HasNativeHosts == false): opaque root stays opaque; opacity-50 or transparent root activates transparency.
        using (var arena = new FrameArena())
        {
            var backend = new RecordingNativeHostBackend();
            var renderer = new FakeFrameRenderer();
            var root = new PlainRootComponent
            {
                RootBackground = ColorToken.FromTheme(ThemeColorId.AppBackground),
                RootOpacity = 1.0f,
            };
            var scene = new ComponentScene<PlainRootComponent>(root);
            var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f))
            {
                NativeOverlaySink = backend,
            };
            controller.SetWindowMaterialTransparentBackdropRequested(true);

            _ = controller.StepIfDirty();
            Assert.True(FrameLoopController.IsRootNodeBackgroundOpaque(arena));
            Assert.False(controller.IsWindowMaterialBackdropActiveForFrame);
            Assert.False(controller.IsTransparentSwapchainActive);

            // Root with opacity 0.5 is NOT opaque even with an opaque background token.
            root.RootOpacity = 0.5f;
            root.MarkDirty();
            _ = controller.StepIfDirty();
            Assert.False(FrameLoopController.IsRootNodeBackgroundOpaque(arena));
            Assert.True(controller.IsWindowMaterialBackdropActiveForFrame);
            Assert.True(controller.IsTransparentSwapchainActive);

            // Back to opaque root -> restores opaque swapchain cleanly.
            root.RootOpacity = 1.0f;
            root.MarkDirty();
            _ = controller.StepIfDirty();
            Assert.True(FrameLoopController.IsRootNodeBackgroundOpaque(arena));
            Assert.False(controller.IsWindowMaterialBackdropActiveForFrame);
            Assert.False(controller.IsTransparentSwapchainActive);
        }
    }

    // MF-4: AvailabilityEpoch + InvalidateSystemMaterialProvider rebuilds memoized subtrees,
    // ViewKind switches trigger detach+reattach, and unmount reclaims slots via OnDetached().
    [Fact]
    public void MF4_SystemMaterialProvider_AvailabilityEpoch_ViewKindSwitch_AndDetachReclamation()
    {
        using var arena = new FrameArena();
        var backend = new RecordingNativeHostBackend();
        var renderer = new FakeFrameRenderer();
        var provider = new FakeSystemMaterialProvider { IsSupported = true, GlassClassAvailable = true };
        var root = new MemoizedMaterialHostComponent();
        var scene = new ComponentScene<MemoizedMaterialHostComponent>(root);
        using var nativeHosts = new NativeHostManager(backend);
        scene.AttachNativeHostManager(nativeHosts);
        scene.AttachSystemMaterialProvider(provider);

        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f))
        {
            NativeOverlaySink = backend,
        };

        // Initial render with Sidebar -> VisualEffectView surface attached.
        _ = controller.StepIfDirty();
        Assert.True(HasNodeOfKind(arena, ElementKind.NativeHost));
        Assert.Equal(1, backend.AttachCount);
        Assert.Equal(0, backend.DetachCount);

        // Availability drops on the SAME provider instance -> memoized child must rebuild to opaque Container & detach surface.
        provider.IsSupported = false;
        provider.BumpEpoch();
        controller.InvalidateSystemMaterialProvider();
        _ = controller.StepIfDirty();
        Assert.False(HasNodeOfKind(arena, ElementKind.NativeHost));
        Assert.False(controller.IsTransparentSwapchainActive);
        Assert.Equal(1, backend.DetachCount);
        Assert.Equal(1, provider.DetachedSurfaceCount);

        // Availability recovers -> memoized child rebuilds back to NativeHost underlay.
        provider.IsSupported = true;
        provider.BumpEpoch();
        controller.InvalidateSystemMaterialProvider();
        _ = controller.StepIfDirty();
        Assert.True(HasNodeOfKind(arena, ElementKind.NativeHost));
        Assert.True(controller.IsTransparentSwapchainActive);
        Assert.Equal(2, backend.AttachCount);

        // Switch Material from Sidebar (VisualEffectView) to Glass (GlassEffectView) -> distinct surface object triggers detach + attach.
        root.SetMaterial(WindowMaterial.Glass);
        _ = controller.StepIfDirty();
        Assert.Equal(2, backend.DetachCount);
        Assert.Equal(3, backend.AttachCount);
        Assert.Equal(2, provider.DetachedSurfaceCount);

        // Unmount child -> slot reclaimed cleanly via OnDetached().
        root.SetMounted(false);
        _ = controller.StepIfDirty();
        Assert.False(HasNodeOfKind(arena, ElementKind.NativeHost));
        Assert.Equal(3, backend.DetachCount);
        Assert.Equal(3, provider.DetachedSurfaceCount);
    }

    // MF-5: Low Power Mode propagates to FramePacketFlags, freezes FX animations, and updates IDeviceInfo.
    [Fact]
    public void MF5_LowPowerMode_PropagatesToFramePacket_FreezesFxAnimations_AndUpdatesDeviceInfo()
    {
        using var arena = new FrameArena();
        var renderer = new FakeFrameRenderer();
        var root = new LowPowerObserverComponent();
        var scene = new ComponentScene<LowPowerObserverComponent>(root);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f));
        var deviceInfo = new InMemoryDeviceInfo { IsLowPowerModeEnabled = false };

        // Baseline: normal power mode allows FX animation.
        _ = controller.StepIfDirty();
        Assert.Equal(FramePacketFlags.None, arena.BuildPacket().FrameFlags & FramePacketFlags.LowPowerMode);
        Assert.False(root.ObservedLowPowerMode);
        Assert.True(FxFallbackPolicy.ShouldAnimateFx(controller.AccessibilityPreferences, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam));
        Assert.False(deviceInfo.IsLowPowerModeEnabled);

        // Toggle OS Low Power Mode ON.
        deviceInfo.IsLowPowerModeEnabled = true;
        AccessibilityPreferences lowPowerPrefs = AccessibilityPreferences.Default.WithLowPowerMode(true);
        FrameStepResult step = controller.UpdateAccessibilityPreferences(in lowPowerPrefs);
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.Equal(FramePacketFlags.LowPowerMode, arena.BuildPacket().FrameFlags & FramePacketFlags.LowPowerMode);
        Assert.True(root.ObservedLowPowerMode);
        Assert.False(FxFallbackPolicy.ShouldAnimateFx(controller.AccessibilityPreferences, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam));
        Assert.True(deviceInfo.IsLowPowerModeEnabled);

        // Toggle OS Low Power Mode OFF -> restores FX animation eligibility.
        deviceInfo.IsLowPowerModeEnabled = false;
        AccessibilityPreferences normalPrefs = AccessibilityPreferences.Default.WithLowPowerMode(false);
        step = controller.UpdateAccessibilityPreferences(in normalPrefs);
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.Equal(FramePacketFlags.None, arena.BuildPacket().FrameFlags & FramePacketFlags.LowPowerMode);
        Assert.False(root.ObservedLowPowerMode);
        Assert.True(FxFallbackPolicy.ShouldAnimateFx(controller.AccessibilityPreferences, RenderCapabilities.AllGpu, RenderCapabilities.ShimmerAndBeam));
    }

    // MF-6: Builder extensions, WindowOptions, WindowCreateOptions, InMemoryRaviaWindow, and capability clamping round-trip.
    [Fact]
    public async Task MF6_WindowOptions_Builder_AndInMemoryWindow_RoundTripMaterialAndEdr()
    {
        RaviaAppBuilder builder = RaviaAppBuilder.Create()
            .UseTitle("Material & EDR App")
            .UseWindowMaterial(WindowMaterial.UnderWindowBackground)
            .UseEdr(enabled: true)
            .UseRoot<PlainRootComponent>();

        RaviaAppConfiguration config = builder.BuildConfiguration();
        Assert.True(config.GetEdrEnabled());
        WindowOptions options = config.ToWindowOptions();
        Assert.Equal(WindowMaterial.UnderWindowBackground, options.Material);
        Assert.True(options.EnableEdr);

        // Default builder keeps Material=None and EnableEdr=false.
        RaviaAppConfiguration defaultCfg = RaviaAppBuilder.Create().UseRoot<PlainRootComponent>().BuildConfiguration();
        Assert.False(defaultCfg.GetEdrEnabled());
        WindowOptions defaultOpts = defaultCfg.ToWindowOptions();
        Assert.Equal(WindowMaterial.None, defaultOpts.Material);
        Assert.False(defaultOpts.EnableEdr);

        // InMemoryWindowManager + InMemoryRaviaWindow round-trip.
        var manager = new InMemoryWindowManager();
        IRaviaWindow? win = await manager.OpenWindowAsync<PlainRootComponent>(
            new WindowCreateOptions(
                Title: "HUD",
                Material: WindowMaterial.HudWindow,
                EnableEdr: true));
        Assert.NotNull(win);
        Assert.Equal(WindowMaterial.HudWindow, win.Material);
        Assert.True(win.IsEdrEnabled);
        Assert.Equal(1.0f, win.EdrHeadroom);

        win.SetMaterial(WindowMaterial.Glass);
        Assert.Equal(WindowMaterial.Glass, win.Material);

        var inMem = Assert.IsType<InMemoryRaviaWindow>(win);
        inMem.SimulateEdrHeadroom(4.0f);
        Assert.Equal(4.0f, win.EdrHeadroom);
        inMem.SimulateEdrHeadroom(float.NaN);
        Assert.Equal(1.0f, win.EdrHeadroom);
        inMem.SimulateEdrHeadroom(99.0f);
        Assert.Equal(16.0f, win.EdrHeadroom);

        // Effective RenderCapabilities preserves unrelated caller-disabled bits while gating SystemMaterial + EDR.
        RenderCapabilities requested = RenderCapabilities.AllGpu & ~RenderCapabilities.SdfLighting;
        RenderCapabilities onXdr = MacOsMaterialPolicy.ResolveEffectiveCapabilities(requested, systemMaterialSupported: true, edrEnabled: true, edrHeadroom: 2.0f);
        Assert.Equal(requested, onXdr);

        RenderCapabilities onSdr = MacOsMaterialPolicy.ResolveEffectiveCapabilities(requested, systemMaterialSupported: true, edrEnabled: true, edrHeadroom: 1.0f);
        Assert.Equal(requested & ~RenderCapabilities.ExtendedDynamicRange, onSdr);

        RenderCapabilities noMaterials = MacOsMaterialPolicy.ResolveEffectiveCapabilities(requested, systemMaterialSupported: false, edrEnabled: false, edrHeadroom: 4.0f);
        Assert.Equal(requested & ~(RenderCapabilities.SystemMaterial | RenderCapabilities.ExtendedDynamicRange), noMaterials);
    }

    // MF-7: 120 steady-state frames with active <SystemMaterial>, underlay sync, LowPowerMode, and capabilities allocate 0 B GC.
    [Fact]
    public void MF7_SteadyState_SystemMaterialAndPreferences_AllocateZeroGcBytes()
    {
        using var arena = new FrameArena();
        var backend = new RecordingNativeHostBackend();
        var renderer = new FakeFrameRenderer();
        var provider = new FakeSystemMaterialProvider { IsSupported = true };
        var root = new RegionMaterialTestComponent { Material = WindowMaterial.Sidebar };
        var scene = new ComponentScene<RegionMaterialTestComponent>(root);
        using var nativeHosts = new NativeHostManager(backend);
        scene.AttachNativeHostManager(nativeHosts);
        scene.AttachSystemMaterialProvider(provider);

        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f))
        {
            NativeOverlaySink = backend,
        };
        controller.SetWindowMaterialTransparentBackdropRequested(true);
        AccessibilityPreferences prefs = AccessibilityPreferences.Default.WithLowPowerMode(false);
        _ = controller.UpdateAccessibilityPreferences(in prefs, renderIfDirty: false);

        // Warmup frames (JIT + initial pool allocation).
        for (int i = 0; i < 4; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        Assert.True(controller.IsTransparentSwapchainActive);
        Assert.True(HasNodeOfKind(arena, ElementKind.NativeHost));

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 120; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
    }

    // MF-8: Static <SystemMaterial>, window material, ReducedTransparency, LowPowerMode, and M14 disabled capabilities emit 0 idle frames.
    [Fact]
    public void MF8_IdleCpu_StaticSystemMaterial_ReducedTransparency_AndDisabledCapabilities_EmitZeroIdleFrames()
    {
        using var arena = new FrameArena();
        var backend = new RecordingNativeHostBackend();
        var renderer = new FakeFrameRenderer();
        var provider = new FakeSystemMaterialProvider { IsSupported = true };
        var root = new RegionMaterialTestComponent { Material = WindowMaterial.Glass };
        var scene = new ComponentScene<RegionMaterialTestComponent>(root);
        using var nativeHosts = new NativeHostManager(backend);
        scene.AttachNativeHostManager(nativeHosts);
        scene.AttachSystemMaterialProvider(provider);

        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(800f, 600f, 2f))
        {
            NativeOverlaySink = backend,
        };
        controller.SetWindowMaterialTransparentBackdropRequested(true);

        // 1. Active <SystemMaterial> + window material.
        _ = controller.StepIfDirty();
        AssertZeroIdleFrames(controller);

        // 2. ReducedTransparency active.
        AccessibilityPreferences reduced = new(prefersReducedTransparency: true);
        _ = controller.UpdateAccessibilityPreferences(in reduced);
        AssertZeroIdleFrames(controller);

        // 3. LowPowerMode active.
        AccessibilityPreferences lowPower = new(lowPowerMode: true);
        _ = controller.UpdateAccessibilityPreferences(in lowPower);
        AssertZeroIdleFrames(controller);

        // 4. M14 capabilities disabled.
        _ = controller.SetRenderCapabilities(RenderCapabilities.None);
        _ = controller.StepIfDirty();
        AssertZeroIdleFrames(controller);

        static void AssertZeroIdleFrames(FrameLoopController ctrl)
        {
            int presented = ctrl.TotalPresentedFrames;
            Assert.False(ctrl.HasActiveAnimations);
            for (int i = 0; i < 10; i++)
            {
                FrameStepResult step = ctrl.StepIfDirty();
                Assert.Equal(FrameStepKind.Idle, step.Kind);
            }

            Assert.Equal(presented, ctrl.TotalPresentedFrames);
        }
    }

    [Fact]
    public void Regression_SetRenderCapabilities_MatchingClampedMask_NotifiesHostWithoutDirtyingLayout()
    {
        using var arena = new FrameArena();
        var renderer = new FakeFrameRenderer();
        var root = new PlainRootComponent { RootBackground = ColorToken.FromHexRgba(0x1122_33FFu) };
        var scene = new ComponentScene<PlainRootComponent>(root);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(640f, 480f, 2f));

        // Simulate MacOsWindowHost starting with requested=AllGpu on an SDR display (headroom=1.0f),
        // which clamps ActiveCapabilities to AllGpu & ~ExtendedDynamicRange.
        RenderCapabilities requested = RenderCapabilities.AllGpu;
        bool edrCapabilityEnabled = true;
        int handlerCalls = 0;
        bool updating = false;
        controller.SetRenderCapabilitiesChangedHandler(caps =>
        {
            if (updating)
            {
                return;
            }

            handlerCalls++;
            requested = caps;
            edrCapabilityEnabled = (caps & RenderCapabilities.ExtendedDynamicRange) != 0;
            updating = true;
            try
            {
                RenderCapabilities effective = MacOsMaterialPolicy.ResolveEffectiveCapabilities(
                    requested,
                    systemMaterialSupported: true,
                    edrEnabled: edrCapabilityEnabled,
                    edrHeadroom: 1.0f);
                _ = controller.SetRenderCapabilities(effective);
            }
            finally
            {
                updating = false;
            }
        });

        // Initial SDR clamp applied by host.
        updating = true;
        _ = controller.SetRenderCapabilities(RenderCapabilities.AllGpu & ~RenderCapabilities.ExtendedDynamicRange);
        updating = false;
        _ = controller.StepIfDirty();
        int presentedBefore = controller.TotalPresentedFrames;

        // Caller explicitly disables ExtendedDynamicRange while already clamped on SDR.
        bool changed = controller.SetRenderCapabilities(RenderCapabilities.AllGpu & ~RenderCapabilities.ExtendedDynamicRange);

        Assert.False(changed);
        Assert.Equal(1, handlerCalls);
        Assert.False(edrCapabilityEnabled);
        Assert.Equal(RenderCapabilities.AllGpu & ~RenderCapabilities.ExtendedDynamicRange, requested);
        // Must not schedule a redundant frame when effective mask did not change.
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
        Assert.Equal(presentedBefore, controller.TotalPresentedFrames);

        // Moving onto an XDR display (headroom=2.0f) later must NOT re-enable EDR.
        RenderCapabilities afterXdrDrag = MacOsMaterialPolicy.ResolveEffectiveCapabilities(
            requested,
            systemMaterialSupported: true,
            edrEnabled: edrCapabilityEnabled,
            edrHeadroom: 2.0f);
        Assert.Equal(RenderCapabilities.None, afterXdrDrag & RenderCapabilities.ExtendedDynamicRange);
    }

    private static bool HasNodeOfKind(FrameArena arena, ElementKind kind)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        for (int i = 0; i < nodes.Length; i++)
        {
            if (nodes[i].Kind == kind)
            {
                return true;
            }
        }

        return false;
    }

    private static bool AllMaterialContainersOpaque(FrameArena arena)
    {
        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        ref readonly ThemePalette palette = ref arena.ActivePalette;
        // Node 0 is root wrapper; node 1 is the <SystemMaterial> fallback container.
        return nodes.Length >= 2 &&
            nodes[1].Kind == ElementKind.Container &&
            FxFallbackPolicy.IsOpaque(nodes[1].Style.Background, in palette);
    }

    private sealed class PlainRootComponent : RaviaComponent
    {
        public ColorToken RootBackground { get; set; } = ColorToken.Transparent;
        public float RootOpacity { get; set; } = 1.0f;

        public void MarkDirty() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with
            {
                Width = Dimension.Percent(1f),
                Height = Dimension.Percent(1f),
                Background = RootBackground,
            };
            if (RootOpacity < 0.999f)
            {
                VisualEffect fx = VisualEffect.Identity with { Opacity = RootOpacity };
                b.AttachVisualEffect(ref s, in fx);
            }

            _ = b.OpenBox(in s, selfId.Value, 1u);
            b.CloseBox();
        }
    }

    private sealed class RegionMaterialTestComponent : RaviaComponent
    {
        public WindowMaterial Material { get; set; } = WindowMaterial.Sidebar;
        public ColorToken RegionBackground { get; set; } = ColorToken.Transparent;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(1f),
                Height = Dimension.Percent(1f),
            };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);
            Style matStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(160f),
                Background = RegionBackground,
                BorderRadius = Corners.All(12f),
            };
            using (b.ScopeSystemMaterial(
                in matStyle,
                Material,
                fallbackColor: ColorToken.FromTheme(ThemeColorId.Surface),
                componentId: selfId.Value,
                stableKey: 2u))
            {
                Style textStyle = Style.Default with { TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary) };
                b.Text(in textStyle, "Material Content"u8);
            }

            b.CloseBox();
        }
    }

    private sealed class MemoizedMaterialHostComponent : RaviaComponent
    {
        private WindowMaterial _material = WindowMaterial.Sidebar;
        private bool _mounted = true;

        public void SetMaterial(WindowMaterial material)
        {
            _material = material;
            StateHasChanged();
        }

        public void SetMounted(bool mounted)
        {
            _mounted = mounted;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with
            {
                Width = Dimension.Percent(1f),
                Height = Dimension.Percent(1f),
            };
            _ = b.OpenBox(in rootStyle, selfId.Value, 1u);
            if (_mounted)
            {
                bool paramsChanged = false;
                if (!b.TryGetChild(selfId, callSiteId: 1u, stableKey: 10u, out MemoizedMaterialChild? child, out ComponentId childId))
                {
                    child = new MemoizedMaterialChild { Material = _material };
                    childId = b.MountChild(selfId, callSiteId: 1u, stableKey: 10u, child);
                    paramsChanged = true;
                }
                else if (child.Material != _material)
                {
                    child.Material = _material;
                    paramsChanged = true;
                }

                b.RenderChild(child, childId, paramsChanged);
            }

            b.CloseBox();
        }
    }

    private sealed class MemoizedMaterialChild : RaviaComponent
    {
        [Parameter]
        public WindowMaterial Material { get; set; } = WindowMaterial.Sidebar;

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style matStyle = Style.Default with
            {
                Width = Dimension.Px(220f),
                Height = Dimension.Px(140f),
            };
            using (b.ScopeSystemMaterial(
                in matStyle,
                Material,
                fallbackColor: ColorToken.FromTheme(ThemeColorId.Surface),
                componentId: selfId.Value,
                stableKey: 1u))
            {
            }
        }
    }

    private sealed class LowPowerObserverComponent : RaviaComponent
    {
        public bool ObservedLowPowerMode { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            ObservedLowPowerMode = b.Arena is { AccessibilityPreferences.LowPowerMode: true };
            Style s = Style.Default with
            {
                Width = Dimension.Percent(1f),
                Height = Dimension.Percent(1f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in s, selfId.Value, 1u);
            b.CloseBox();
        }
    }

    private sealed class FakeSystemMaterialProvider : ISystemMaterialProvider
    {
        private struct Entry
        {
            public bool InUse;
            public ComponentId ComponentId;
            public uint StableKey;
            public MacOsMaterialViewKind ViewKind;
            public FakeMaterialSurface? Surface;
        }

        private readonly Entry[] _entries = new Entry[8];
        private uint _epoch = 1u;

        public bool IsSupported { get; set; } = true;
        public bool GlassClassAvailable { get; set; } = true;
        public uint AvailabilityEpoch => _epoch;
        public int AcquireCallCount { get; private set; }
        public int DetachedSurfaceCount { get; private set; }

        public void BumpEpoch() => _epoch++;

        public bool TryAcquireMaterialSurface(
            ComponentId componentId,
            uint stableKey,
            WindowMaterial material,
            [MaybeNullWhen(false)] out INativeHostSurface surface)
        {
            AcquireCallCount++;
            if (!IsSupported || material == WindowMaterial.None)
            {
                surface = null;
                return false;
            }

            MacOsMaterialResolution resolved = MacOsMaterialPolicy.Resolve(material, GlassClassAvailable, true, false);
            if (!resolved.IsActive)
            {
                surface = null;
                return false;
            }

            int freeIdx = -1;
            for (int i = 0; i < _entries.Length; i++)
            {
                if (!_entries[i].InUse)
                {
                    if (freeIdx < 0)
                    {
                        freeIdx = i;
                    }

                    continue;
                }

                if (_entries[i].ComponentId == componentId &&
                    _entries[i].StableKey == stableKey &&
                    _entries[i].ViewKind == resolved.ViewKind &&
                    _entries[i].Surface is not null)
                {
                    surface = _entries[i].Surface!;
                    return true;
                }
            }

            var created = new FakeMaterialSurface(this, freeIdx);
            _entries[freeIdx] = new Entry
            {
                InUse = true,
                ComponentId = componentId,
                StableKey = stableKey,
                ViewKind = resolved.ViewKind,
                Surface = created,
            };
            surface = created;
            return true;
        }

        private void OnDetached(int idx)
        {
            DetachedSurfaceCount++;
            if ((uint)idx < (uint)_entries.Length)
            {
                _entries[idx] = default;
            }
        }

        private sealed class FakeMaterialSurface(FakeSystemMaterialProvider owner, int slotIndex) : INativeHostSurface
        {
            public nint NativeLayerHandle => new(slotIndex + 100);

            public void OnDetached() => owner.OnDetached(slotIndex);
        }
    }

    private sealed class RecordingNativeHostBackend : INativeHostBackend, INativeOverlayFrameSink
    {
        private readonly HashSet<uint> _visibleHosts = new();

        public int AttachCount { get; private set; }
        public int DetachCount { get; private set; }
        public bool LastSyncedTransparentSwapchain { get; private set; }
        public int VisibleTrueUnderlayCount => _visibleHosts.Count;

        public void SetUnderlayModeActive(bool active) => _ = active;

        public void AttachUnderlay(uint hostId, INativeHostSurface surface)
        {
            AttachCount++;
            surface.OnAttached(1);
        }

        public void UpdateUnderlay(uint hostId, INativeHostSurface surface, in NativeHostPlacement placement)
        {
            if (placement.IsVisible)
            {
                _visibleHosts.Add(hostId);
            }
            else
            {
                _visibleHosts.Remove(hostId);
            }

            surface.OnPlacementUpdated(in placement);
        }

        public void DetachUnderlay(uint hostId, INativeHostSurface surface)
        {
            DetachCount++;
            _visibleHosts.Remove(hostId);
            surface.OnDetached();
        }

        public void OnNativeHostsSynced(FrameArena arena, bool transparentSwapchainActive)
        {
            _ = arena;
            LastSyncedTransparentSwapchain = transparentSwapchainActive;
        }

        public void OnFramePresented()
        {
        }
    }

    private sealed class FakeFrameRenderer : IFrameRenderer
    {
        public bool TransparentSwapchain { get; private set; }

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
        }

        public void SetTheme(in ThemePalette palette)
        {
        }

        public unsafe bool ComputeLayoutOnly(FrameArena arena)
        {
            ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
            FramePacket packet = arena.BuildPacket();
            LayoutBox* boxes = packet.LayoutBoxesOut;
            for (int i = 0; i < nodes.Length; i++)
            {
                float w = nodes[i].Style.Width.Unit == DimensionUnit.Pixels ? nodes[i].Style.Width.Value : arena.LogicalWidth;
                float h = nodes[i].Style.Height.Unit == DimensionUnit.Pixels ? nodes[i].Style.Height.Value : arena.LogicalHeight;
                boxes[i] = new LayoutBox(0f, 0f, w, h, w, h);
            }

            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            _ = ComputeLayoutOnly(arena);
            return new RaviaRenderStats(1, (uint)arena.NodeCount, 0, 0);
        }

        public RaviaRenderStats RedrawCached() => new(1, 1, 0, 0);

        public bool SetTransparentSwapchain(bool enabled)
        {
            TransparentSwapchain = enabled;
            return true;
        }
    }
}
