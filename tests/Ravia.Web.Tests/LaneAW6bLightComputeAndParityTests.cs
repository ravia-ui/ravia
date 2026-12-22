using System.Runtime.InteropServices;
using Ravia.Samples.M7d.Web.Parity;
using Ravia.WebGpu;
using Xunit;

namespace Ravia.Web.Tests;

/// <summary>
/// Lane A6b (<c>M13a.2</c>) verification for scoped 2.5D SDF <c>&lt;LightScene&gt;</c>,
/// <c>&lt;GpuViewport&gt;</c> render + 4× MSAA + WGSL compute parity, lifecycle/device-loss
/// single delivery, <c>0 B</c> steady-state GC, and isolated <see cref="ParityVisualFxGlassLightScenario"/>
/// dual-host smoke &amp; <c>0.0%</c> idle CPU parity.
/// </summary>
[Collection("WebZeroGc")]
public sealed class LaneAW6bLightComputeAndParityTests
{
    [Fact]
    public async Task LightScene_EmitsFloorAndSpecular_AutoOccluders_GlassAttenuation_LowPowerClamp_AndCapGate()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("w6b-light", 800f, 600f, 2f));
        host.MountRoot<LightSceneTestComponent>();

        Assert.Equal(1, backend.LastLightSceneCount);
        Assert.Equal(1, host.GetM13Metrics().LightSceneCount);

        WebGpuLightSceneUniform scene = backend.LastLightScenes[0];
        Assert.Equal(1u, scene.LightCount);
        // 1 explicit occluder + 2 auto-collected children (opaque box + glass box); OverlayPortal skipped!
        Assert.Equal(3u, scene.OccluderCount);
        Assert.Equal(16f, scene.MaxSteps);

        // Verify Floor appears before children and Specular appears after children.
        int floorIdx = -1;
        int specIdx = -1;
        for (int i = 0; i < backend.LastCommandCount; i++)
        {
            if (backend.LastCommands[i].Kind == WebGpuRenderCommandKind.LightSceneFloor) floorIdx = i;
            if (backend.LastCommands[i].Kind == WebGpuRenderCommandKind.LightSceneSpecular) specIdx = i;
        }

        Assert.True(floorIdx >= 0 && specIdx > floorIdx, $"Expected LightSceneFloor ({floorIdx}) before LightSceneSpecular ({specIdx}).");

        // Verify translucent glass child received attenuated occluder opacity (< 1.0f),
        // while opaque child inside a 0.5-opacity <LightScene> retains opacity == 1.0 (no double attenuation!).
        Assert.Equal(0.5f, scene.Opacity, 3);
        bool foundAttenuatedGlassOccluder = false;
        bool foundFullOpaqueChildOccluder = false;
        for (int i = 0; i < (int)scene.OccluderCount; i++)
        {
            float op = scene.GetOccluder(i).Opacity;
            if (op > 0f && op < 0.99f)
            {
                foundAttenuatedGlassOccluder = true;
            }
            else if (i > 0 && MathF.Abs(op - 1.0f) < 1e-4f)
            {
                foundFullOpaqueChildOccluder = true;
            }
        }

        Assert.True(foundAttenuatedGlassOccluder, "Translucent glass auto-occluder must have attenuated opacity < 1.0.");
        Assert.True(foundFullOpaqueChildOccluder, "Opaque auto-occluder inside translucent <LightScene> must not double-apply scene opacity.");

        // LowPowerMode clamps raymarch steps to 8.
        host.SetAccessibilityPreferences(new AccessibilityPreferences(lowPowerMode: true));
        _ = host.RenderFrame();
        Assert.Equal(1, backend.LastLightSceneCount);
        Assert.Equal(8f, backend.LastLightScenes[0].MaxSteps);

        // Disabling SdfLighting suppresses light scenes cleanly.
        host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        host.SetRenderCapabilities(RenderCapabilities.StandardGpu & ~RenderCapabilities.SdfLighting);
        _ = host.RenderFrame();
        Assert.Equal(0, backend.LastLightSceneCount);
        Assert.Equal(0, host.GetM13Metrics().LightSceneCount);
    }

    [Fact]
    public async Task GpuViewport_SupportsMsaa4x_ComputeDispatch_AliasingRejection_ZeroRelayout_AndLifecycle()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("w6b-vp", 800f, 600f, 2f));
        Assert.True(host.SupportsCompute);

        var comp = new ComputeAndMsaaViewportComponent();
        host.MountRoot(comp);

        Assert.Equal(2, backend.ResidentViewportTextureCount);
        Assert.True(backend.ViewportRenderPassCount >= 2);
        Assert.Equal(2, backend.ComputeDispatchCount);
        Assert.Equal(16, backend.LastComputeUniformBytes.Length);
        Assert.Equal(2, host.GetM13Metrics().ViewportCompositeCount);

        // Verify 4x MSAA viewport texture was allocated with SampleCount == 4.
        bool foundMsaa4 = false;
        for (uint id = 1; id <= 8; id++)
        {
            if (backend.TryGetViewportTexture(id, out MockWebGpuBackend.MockViewportTextureRecord rec) && rec.SampleCount == 4u)
            {
                foundMsaa4 = true;
                break;
            }
        }

        Assert.True(foundMsaa4, "Expected a 4x MSAA offscreen viewport texture.");

        // Zero-relayout viewport-only redraw replays cached frame without incrementing SubmittedFrameCount.
        int submitsBefore = backend.SubmittedFrameCount;
        int replaysBefore = backend.ReplayLastFrameCount;
        int computesBefore = backend.ComputeDispatchCount;
        comp.ComputeViewport.MarkDirty();
        Assert.True(host.NeedsFrame);
        Assert.True(host.RenderFrame());
        Assert.Equal(submitsBefore, backend.SubmittedFrameCount);
        Assert.Equal(replaysBefore + 1, backend.ReplayLastFrameCount);
        Assert.Equal(computesBefore + 1, backend.ComputeDispatchCount);
        Assert.False(host.NeedsFrame);

        // Capability gate: disabling ComputeShaders gates context.SupportsCompute == false inside <GpuViewport>.
        int computesBeforeGate = backend.ComputeDispatchCount;
        int passesBeforeGate = backend.ViewportRenderPassCount;
        host.SetRenderCapabilities(RenderCapabilities.StandardGpu & ~RenderCapabilities.ComputeShaders);
        Assert.False(host.SupportsCompute);
        comp.ComputeViewport.MarkDirty();
        Assert.True(host.RenderFrame());
        Assert.Equal(computesBeforeGate, backend.ComputeDispatchCount);
        Assert.True(backend.ViewportRenderPassCount > passesBeforeGate, "Render fallback must still execute when ComputeShaders is disabled.");
        host.SetRenderCapabilities(RenderCapabilities.StandardGpu);
        Assert.True(host.SupportsCompute);
        _ = host.RenderFrame();

        // Visibility hidden purges FX and viewport textures cleanly and pauses rendering (0% idle CPU).
        host.NotifyVisibilityChanged(isVisible: false);
        Assert.Equal(1, backend.PurgeFxCount);
        Assert.True(backend.LastPurgeFxAggressive);
        Assert.Equal(1, backend.PurgeViewportCount);
        Assert.True(backend.LastPurgeViewportAggressive);
        Assert.False(host.NeedsFrame);
        host.NotifyVisibilityChanged(isVisible: true);

        // RestoreViewportDirtyAfterFailedRedraw fallback: after aggressive purge, viewport textures are gone,
        // so RenderDirtyGpuViewportsOnly() returns false and falls through to PrepareGpuViewports to recreate & render.
        int computesBeforeRestore = backend.ComputeDispatchCount;
        comp.ComputeViewport.MarkDirty();
        Assert.True(host.RenderFrame());
        Assert.True(backend.ComputeDispatchCount > computesBeforeRestore);
        Assert.Equal(2, backend.ResidentViewportTextureCount);

        // Non-dirty WantsAnimationTick viewport tick performs 0 relayouts and 0 GPU submits.
        comp.ComputeViewport.SimulateWantsAnimationTick = true;
        int layoutsBeforeTick = host.LayoutPassCount;
        int submitsBeforeTick = backend.SubmittedFrameCount;
        int replaysBeforeTick = backend.ReplayLastFrameCount;
        Assert.True(host.NeedsFrame);
        Assert.False(host.RenderFrame(1f / 60f));
        Assert.Equal(layoutsBeforeTick, host.LayoutPassCount);
        Assert.Equal(submitsBeforeTick, backend.SubmittedFrameCount);
        Assert.Equal(replaysBeforeTick, backend.ReplayLastFrameCount);
        comp.ComputeViewport.SimulateWantsAnimationTick = false;

        // Device loss notifies IGpuViewport.OnGpuDeviceLost() EXACTLY ONCE (no double delivery!).
        int computesBeforeLost = backend.ComputeDispatchCount;
        int lostBefore = comp.ComputeViewport.DeviceLostCount;
        host.NotifyDeviceLost("driver-reset");
        Assert.Equal(lostBefore + 1, comp.ComputeViewport.DeviceLostCount);
        host.NotifyDeviceRestored();
        _ = host.RenderFrame();
        Assert.True(backend.ComputeDispatchCount > computesBeforeLost);

        // Dispose releases viewports/buffers/pipelines cleanly.
        host.Dispose();
        Assert.Equal(0, backend.ResidentViewportTextureCount);
        Assert.Equal(0, backend.ResidentGpuBufferCount);
        Assert.Equal(0, backend.ResidentComputePipelineCount);
    }

    [Fact]
    public void ViewportBackend_RejectsStorageAliasing_HonorsComputeCapabilityGate_AndZeroGcBudgetFail()
    {
        using var backend = new MockWebGpuBackend();
        var vpBackend = new WebGpuViewportBackend(backend);

        // Read-write storage aliasing rejection: binding same buffer to slot 0 (rw) and slot 1 (ro) throws.
        GpuBufferHandle buf = vpBackend.CreateBuffer(GpuBufferUsage.Storage, 256u);
        GpuComputePipelineDescriptor cDesc = GpuComputePipelineDescriptor.Create(
            "fn cs_main() {}",
            entryPoint: "cs_main",
            storageBufferCount: 2u,
            storageBufferReadOnlyMask: 0b0010u, // slot 0 rw, slot 1 ro
            uniformSizeBytes: 0u);
        GpuComputePipelineHandle pipe = vpBackend.CreateComputePipeline(in cDesc);
        var badCmd = new GpuComputeDispatchCommand
        {
            Pipeline = pipe,
            StorageBuffer0 = buf,
            StorageBuffer1 = buf,
            StorageBufferCount = 2u,
            WorkgroupsX = 1u,
            WorkgroupsY = 1u,
            WorkgroupsZ = 1u,
        };
        Assert.Throws<InvalidOperationException>(() => vpBackend.DispatchCompute(in badCmd, ReadOnlySpan<byte>.Empty));

        // Read-only aliasing (both slots read-only) is allowed!
        GpuComputePipelineDescriptor roDesc = GpuComputePipelineDescriptor.Create(
            "fn cs_main() {}",
            entryPoint: "cs_main",
            storageBufferCount: 2u,
            storageBufferReadOnlyMask: 0b0011u,
            uniformSizeBytes: 0u);
        GpuComputePipelineHandle roPipe = vpBackend.CreateComputePipeline(in roDesc);
        var okCmd = badCmd with { Pipeline = roPipe };
        vpBackend.DispatchCompute(in okCmd, ReadOnlySpan<byte>.Empty);
        Assert.Equal(1, backend.ComputeDispatchCount);

        // Budget enforcement: TryResizeViewport failure allocates 0 B on GC heap.
        vpBackend.SetViewportBudget(1024UL);
        GpuViewportHandle vp = vpBackend.CreateViewport(GpuViewportOptions.Default);
        Assert.False(vpBackend.TryResizeViewport(vp, 512u, 512u)); // 1 MB > 1 KB budget

        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 10; i++)
        {
            Assert.False(vpBackend.TryResizeViewport(vp, 512u, 512u));
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);

        // SupportsCompute == false gate rejects compute pipeline creation.
        backend.SupportsCompute = false;
        Assert.False(vpBackend.SupportsCompute);
        Assert.Throws<NotSupportedException>(() => vpBackend.CreateComputePipeline(in cDesc));

        vpBackend.PurgeViewports(aggressive: true);
    }

    [Fact]
    public async Task SteadyStateZeroGc_AcrossFullFrames_ThemeSwaps_AndViewportRedraws()
    {
        using var backend = new MockWebGpuBackend();
        using var host = new RaviaWebGpuHost(backend);
        Assert.True(await host.InitializeAsync("w6b-gc", 800f, 600f, 2f));
        var comp = new FullM13ZeroGcComponent();
        ComponentId rootId = host.MountRoot(comp);

        // Warm up steady-state buffers (full frame, theme swap, viewport redraw).
        for (int i = 0; i < 3; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            _ = host.RenderFrame();
            host.SetThemePalette(i % 2 == 0 ? ThemePalettes.Light : ThemePalettes.Dark);
            _ = host.RenderFrame();
            comp.Viewport.MarkDirty();
            _ = host.RenderFrame();
        }

        // 1. 5 full frames -> 0 B GC
        long beforeFrames = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            host.Components.MarkComponentDirty(rootId);
            Assert.True(host.RenderFrame());
        }

        long frameGc = GC.GetAllocatedBytesForCurrentThread() - beforeFrames;
        Assert.Equal(0L, frameGc);

        // 2. 5 O(1) theme swaps -> 0 B GC
        int submitsBeforeTheme = backend.SubmittedFrameCount;
        long beforeTheme = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            host.SetThemePalette(i % 2 == 0 ? ThemePalettes.Light : ThemePalettes.Dark);
            Assert.True(host.RenderFrame());
        }

        long themeGc = GC.GetAllocatedBytesForCurrentThread() - beforeTheme;
        Assert.Equal(submitsBeforeTheme, backend.SubmittedFrameCount);
        Assert.Equal(0L, themeGc);

        // 3. 5 zero-relayout viewport redraws -> 0 B GC
        long beforeVp = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            comp.Viewport.MarkDirty();
            Assert.True(host.RenderFrame());
        }

        long vpGc = GC.GetAllocatedBytesForCurrentThread() - beforeVp;
        Assert.Equal(0L, vpGc);
        Assert.False(host.NeedsFrame);
    }

    [Fact]
    public async Task IsolatedParityScenario_RendersOnHtmlAndWebGpu_UniqueLandmarks_Interaction_IdleCpu_ZeroGc()
    {
        var domBackend = new InMemoryWebDomBackend();
        using var htmlHost = new RaviaWebHost(domBackend);
        htmlHost.UpdateViewport(600f, 400f, 1f);
        var htmlComp = new ParityVisualFxGlassLightScenario();
        ComponentId htmlRootId = htmlHost.MountRoot(htmlComp, "parity-root");

        using var gpuBackend = new MockWebGpuBackend();
        using var gpuHost = new RaviaWebGpuHost(gpuBackend);
        Assert.True(await gpuHost.InitializeAsync("parity-canvas", 600f, 400f, 2f));
        var gpuComp = new ParityVisualFxGlassLightScenario();
        ComponentId gpuRootId = gpuHost.MountRoot(gpuComp);

        // Unique p:* landmarks present on WebGPU.
        var boxes = new WebGpuLabeledLayoutBox[64];
        int written = gpuHost.CopyLabeledLayoutBoxes(boxes, out int totalCount);
        Assert.True(totalCount >= 9, $"Expected at least 9 labeled landmarks, found {totalCount}.");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < written; i++)
        {
            if (boxes[i].Label.StartsWith("p:", StringComparison.Ordinal))
            {
                Assert.True(seen.Add(boxes[i].Label), $"Duplicate parity landmark '{boxes[i].Label}'.");
            }
        }

        string[] expectedLandmarks =
        [
            "p:root",
            "p:glass-card",
            "p:fluted-card",
            "p:mesh-card",
            "p:inner-shadow-card",
            "p:fx-proc-card",
            "p:light-scene",
            "p:compute-vp",
            "p:fx-toggle",
        ];
        foreach (string landmark in expectedLandmarks)
        {
            Assert.Contains(landmark, seen);
        }

        // Verify M13 metrics populated & idle CPU == 0% (NeedsFrame == false).
        WebGpuM13Metrics metrics = gpuHost.GetM13Metrics();
        Assert.True(metrics.FxCoreInstanceCount >= 5);
        Assert.True(metrics.FxProceduralInstanceCount >= 1);
        Assert.True(metrics.BackdropBlurCount >= 2);
        Assert.True(metrics.InnerShadowInstanceCount >= 2);
        Assert.Equal(1, metrics.LightSceneCount);
        Assert.Equal(1, metrics.ViewportCompositeCount);
        Assert.False(gpuHost.NeedsFrame);

        // Initial and post-interaction parity summaries match across both hosts.
        Assert.Equal(htmlComp.GetParityStateSummary(), gpuComp.GetParityStateSummary());
        htmlComp.ToggleFxPreset();
        gpuComp.ToggleFxPreset();
        _ = htmlHost.RenderFrame();
        _ = gpuHost.RenderFrame();
        Assert.Equal("visual-fx-glass-light=boosted:1", htmlComp.GetParityStateSummary());
        Assert.Equal(htmlComp.GetParityStateSummary(), gpuComp.GetParityStateSummary());
        Assert.False(gpuHost.NeedsFrame);

        // Steady-state 0 B GC across 5 frames on BOTH HTML and WebGPU hosts.
        for (int i = 0; i < 2; i++)
        {
            htmlHost.Components.MarkComponentDirty(htmlRootId);
            _ = htmlHost.RenderFrame();
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            _ = gpuHost.RenderFrame();
        }

        long beforeHtml = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            htmlHost.Components.MarkComponentDirty(htmlRootId);
            _ = htmlHost.RenderFrame();
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeHtml);

        long beforeGpu = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 5; i++)
        {
            gpuHost.Components.MarkComponentDirty(gpuRootId);
            Assert.True(gpuHost.RenderFrame());
        }

        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - beforeGpu);
    }

    private sealed class LightSceneTestComponent : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style sceneStyle = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(600f),
                Height = Dimension.Px(300f),
                Padding = Edges.All(16f),
                GapColumn = 16f,
                Background = ColorToken.FromHexRgba(0x0F172AFFu),
            };
            VisualEffect halfOpacity = VisualEffect.Identity with { Opacity = 0.5f };
            b.AttachVisualEffect(ref sceneStyle, in halfOpacity);
            uint sceneNode = b.OpenRow(in sceneStyle, selfId.Value, 1u);

            LightSceneDesc desc = LightSceneDesc.Default with
            {
                Flags = LightSceneFlags.EnableShadows
                    | LightSceneFlags.EnableSpecular
                    | LightSceneFlags.AutoCollectChildOccluders
                    | LightSceneFlags.ClipToSceneBounds,
            };
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(100f, 60f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 60f, radius: 320f),
            ];
            ReadOnlySpan<LightOccluder> explicitOccluders =
            [
                LightOccluder.FromRect(20f, 20f, 40f, 40f, cornerRadius: 8f, opacity: 1f),
            ];
            b.AttachLightScene(sceneNode, in desc, lights, explicitOccluders);

            // Auto-collected opaque child occluder
            Style opaqueChild = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(80f),
                BorderRadius = Corners.All(12f),
                Background = ColorToken.FromHexRgba(0x1E293BFFu),
            };
            b.OpenBox(in opaqueChild, selfId.Value, 2u);
            b.CloseBox();

            // Auto-collected translucent Liquid Glass child (attenuated occluder opacity)
            Style glassChild = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(80f),
                BorderRadius = Corners.All(14f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            uint gn = b.OpenBox(in glassChild, selfId.Value, 3u);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass();
            b.AttachFxDescriptor(gn, in glass);
            b.CloseBox();

            // Skipped OverlayPortal descendant
            Style portalStyle = Style.Default with
            {
                Width = Dimension.Px(60f),
                Height = Dimension.Px(40f),
                Background = ColorToken.FromHexRgba(0xFF0000FFu),
            };
            b.OpenOverlay(in portalStyle, componentId: selfId.Value, stableKey: 4u);
            b.CloseOverlay();

            b.CloseRow();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SimpleComputeUniform
    {
        public float Value;
        public uint Count;
        public float Pad0;
        public float Pad1;
    }

    private sealed class TestComputeViewport : IGpuViewport
    {
        private readonly GpuViewportOptions _options;
        private IGpuViewportInvalidationHost? _invalidationHost;
        private GpuComputePipelineHandle _compute;
        private GpuPipelineHandle _render;
        private GpuBufferHandle _buffer;
        private uint _epoch;

        public TestComputeViewport(GpuViewportOptions options) => _options = options;

        public int DeviceLostCount { get; private set; }

        public bool SimulateWantsAnimationTick { get; set; }

        public GpuViewportOptions Options => _options;

        public bool WantsAnimationTick => SimulateWantsAnimationTick;

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _invalidationHost = host;

        public void MarkDirty() => _invalidationHost?.RequestRedraw(this);

        public void OnGpuDeviceLost()
        {
            DeviceLostCount++;
            _compute = GpuComputePipelineHandle.None;
            _render = GpuPipelineHandle.None;
            _buffer = GpuBufferHandle.None;
            _epoch = 0u;
        }

        public void Render(ref GpuViewportRenderContext context)
        {
            context.Clear(0.05f, 0.08f, 0.14f, 1.0f);
            if (_epoch != context.DeviceEpoch || !_render.IsValid)
            {
                GpuPipelineDescriptor rDesc = GpuPipelineDescriptor.Fullscreen(
                    "@vertex fn vs_main() -> @builtin(position) vec4<f32> { return vec4<f32>(0.0); } @fragment fn fs_main() -> @location(0) vec4<f32> { return vec4<f32>(1.0); }");
                _render = context.CreatePipeline(in rDesc);
                if (context.SupportsCompute)
                {
                    _buffer = context.CreateBuffer(GpuBufferUsage.Storage | GpuBufferUsage.Vertex, 256u);
                    GpuComputePipelineDescriptor cDesc = GpuComputePipelineDescriptor.Create<SimpleComputeUniform>(
                        "@compute @workgroup_size(64) fn cs_main() {}",
                        entryPoint: "cs_main",
                        storageBufferCount: 1u,
                        storageBufferReadOnlyMask: 0u);
                    _compute = context.CreateComputePipeline(in cDesc);
                }

                _epoch = context.DeviceEpoch;
            }

            if (context.SupportsCompute && _compute.IsValid && _buffer.IsValid)
            {
                var u = new SimpleComputeUniform { Value = 1.0f, Count = 64u };
                context.SetUniform(in u);
                context.DispatchCompute(_compute, _buffer, workgroupsX: 1u);
            }

            if (_render.IsValid)
            {
                context.ClearUniform();
                context.SetPipeline(_render);
                context.Draw(3u);
            }
        }
    }

    private sealed class ComputeAndMsaaViewportComponent : RaviaComponent
    {
        public TestComputeViewport ComputeViewport { get; } = new(GpuViewportOptions.Default);

        public TestComputeViewport MsaaViewport { get; } = new(new GpuViewportOptions(GpuViewportDepthFormat.Depth24Plus, sampleCount: 4u));

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Row,
                Width = Dimension.Px(600f),
                Height = Dimension.Px(240f),
                GapColumn = 12f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenRow(in root, selfId.Value, 1u);

            Style vpStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(160f),
                BorderRadius = Corners.All(12f),
                BorderWidth = 2f,
                BorderColor = ColorToken.FromTheme(ThemeColorId.BorderSubtle),
            };
            _ = b.OpenGpuViewport(in vpStyle, ComputeViewport, selfId.Value, 2u);
            b.CloseGpuViewport();

            _ = b.OpenGpuViewport(in vpStyle, MsaaViewport, selfId.Value, 3u);
            b.CloseGpuViewport();

            b.CloseRow();
        }
    }

    private sealed class FullM13ZeroGcComponent : RaviaComponent
    {
        public TestComputeViewport Viewport { get; } = new(GpuViewportOptions.Default);

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Direction = FlexDirection.Column,
                Width = Dimension.Px(640f),
                Height = Dimension.Px(480f),
                Padding = Edges.All(12f),
                GapRow = 10f,
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint sceneNode = b.OpenCol(in root, selfId.Value, 1u);

            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x0F172AFFu),
                ColorToken.FromHexRgba(0x1D4ED8FFu),
                ColorToken.FromHexRgba(0x7C3AEDFFu),
                ColorToken.FromHexRgba(0x0891B2FFu));
            b.AttachFxDescriptor(sceneNode, in mesh);

            LightSceneDesc lightScene = LightSceneDesc.Default with
            {
                Flags = LightSceneFlags.EnableShadows | LightSceneFlags.EnableSpecular | LightSceneFlags.AutoCollectChildOccluders,
            };
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(120f, 80f, ColorToken.FromHexRgba(0x38BDF8FFu), z: 64f, radius: 300f),
            ];
            b.AttachLightScene(sceneNode, in lightScene, lights);

            Style glassStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(80f),
                BorderRadius = Corners.All(16f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            uint gn = b.OpenBox(in glassStyle, selfId.Value, 2u);
            StyleOverride blur = StyleOverride.Empty.WithBackdropBlur(12f);
            b.ApplyStyleOverrideEffects(gn, in blur);
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(rimTint: ColorToken.FromTheme(ThemeColorId.Accent));
            b.AttachFxDescriptor(gn, in glass);
            ReadOnlySpan<InnerShadow> shadows =
            [
                new InnerShadow(0f, 3f, 8f, 0f, ColorToken.FromHexRgba(0x00000040u)),
                new InnerShadow(0f, -2f, 5f, 0f, ColorToken.FromHexRgba(0xFFFFFF28u)),
            ];
            b.AttachInnerShadows(gn, shadows);
            b.CloseBox();

            Style procStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(60f),
                BorderRadius = Corners.All(10f),
                Background = ColorToken.FromHexRgba(0x0B1021FFu),
            };
            uint pn = b.OpenBox(in procStyle, selfId.Value, 3u);
            var aurora = new GpuFxDescriptor
            {
                Kind = GpuFxKind.Aurora,
                LayerMode = GpuFxLayerMode.Fill,
                Flags = GpuFxFlags.TimeAnimated | GpuFxFlags.ThemeAwareFallback,
                TimeSeconds = 1.0f,
                Intensity = 0.8f,
                Color0 = ColorToken.FromHexRgba(0x38BDF8FFu),
                Color1 = ColorToken.FromHexRgba(0xA855F7FFu),
                Color2 = ColorToken.FromHexRgba(0x34D399FFu),
            };
            b.AttachFxDescriptor(pn, in aurora);
            b.CloseBox();

            Style vpStyle = Style.Default with
            {
                Width = Dimension.Px(240f),
                Height = Dimension.Px(80f),
                BorderRadius = Corners.All(10f),
            };
            _ = b.OpenGpuViewport(in vpStyle, Viewport, selfId.Value, 4u);
            b.CloseGpuViewport();

            b.CloseCol();
        }
    }
}
