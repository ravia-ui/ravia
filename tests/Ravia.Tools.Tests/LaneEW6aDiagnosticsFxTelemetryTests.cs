using System.Text;
using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tools.Tests;

/// <summary>
/// Unit, zero-GC, and loopback JSON-RPC verification suite for <c>M13e</c> (<c>E6a</c>)
/// <c>Ravia.Diagnostics</c> visual-FX, backdrop blur, 2.5D SDF lighting, and compute telemetry.
/// </summary>
public sealed class LaneEW6aDiagnosticsFxTelemetryTests
{
    [Fact]
    public void ProfilerCollector_FiltersDegradedHiddenAndCappedPasses_AndComputesFxStagingBytes()
    {
        var scene = new MixedFxTelemetryScene();
        using RaviaTestHost<MixedFxTelemetryScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 400f,
                LogicalHeight = 300f,
                EnableGpuRendering = false,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            });

        var collector = new DiagnosticsProfilerCollector();
        RaviaRenderStats stats = new(drawCalls: 6, instanceCount: 40, glyphCount: 12, atlasUsedBytes: 1024);

        // 1. AllGpu active:
        //    - 1 LiquidGlass + BackdropBlur node (counts once in BackdropBlurCount AND once in LiquidGlassCount, not double-counted)
        //    - 1 MeshGradient (FxCore) + 1 Aurora (FxProcedural) + 1 zero-intensity skipped Aurora
        //    - 1 DisplayNone node with blur + procedural FX (must be skipped!)
        //    - 1 BackdropFallbackSolid node (must NOT count as active backdrop blur!)
        //    - 2 InnerShadows
        //    - 1 LightScene (2 lights, 3 occluders)
        collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L);

        DiagnosticsProfilerFramesSnapshot snap = collector.GetFramesSnapshot(limit: 10, sinceSequence: 0L);
        Assert.Single(snap.Frames);
        DiagnosticsFrameTimingRecord rec = snap.Frames[0];
        Assert.Equal(1u, rec.BackdropBlurCount);
        Assert.Equal(0u, rec.ForegroundBlurCount);
        Assert.Equal(1u, rec.LiquidGlassCount);
        Assert.Equal(1u, rec.FxCoreCount);
        Assert.Equal(1u, rec.FxProceduralCount);
        Assert.Equal(3u, rec.FxPassCount); // LiquidGlass(1) + FxCore(1) + FxProcedural(1)
        Assert.Equal(2u, rec.InnerShadowCount);
        Assert.Equal(1u, rec.LightSceneCount);
        Assert.Equal(2u, rec.LightSourceCount);
        Assert.Equal(3u, rec.LightOccluderCount);
        Assert.Equal(0u, rec.ComputeDispatchCount);
        Assert.Equal((uint)RenderCapabilities.AllGpu, rec.ActiveCapabilitiesMask);

        // Off-UI-thread fallback VRAM reads _lock-cached FX telemetry safely.
        ulong expectedStaging = (2UL * 112UL) + (1UL * 4736UL) + (1UL * 256UL);
        Assert.Equal(expectedStaging, snap.Vram.FxStagingBytes);
        Assert.Equal(3u, snap.Vram.FxDescriptorCount);
        Assert.Equal(1u, snap.Vram.BackdropBlurPassCount);
        Assert.Equal(1u, snap.Vram.LightSceneCount);

        // 2. ReducedTransparency degrades backdrop blur & LiquidGlass to 0 while keeping MeshGradient/Aurora/LightScene.
        AccessibilityPreferences degraded = new(prefersReducedTransparency: true);
        _ = host.SetAccessibilityPreferences(in degraded);
        collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L);
        DiagnosticsFrameTimingRecord rtRec = collector.GetFramesSnapshot(limit: 10, sinceSequence: 0L).Frames[^1];
        Assert.Equal(0u, rtRec.BackdropBlurCount);
        Assert.Equal(0u, rtRec.LiquidGlassCount);
        Assert.Equal(2u, rtRec.FxPassCount); // FxCore(1) + FxProcedural(1)

        // 3. Disabling all RenderCapabilities drops every active FX/blur/inner-shadow/light counter to 0 and FxStagingBytes to 0.
        _ = host.SetAccessibilityPreferences(AccessibilityPreferences.Default);
        _ = host.SetRenderCapabilities(RenderCapabilities.None);
        collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L);
        DiagnosticsProfilerFramesSnapshot noneSnap = collector.GetFramesSnapshot(limit: 10, sinceSequence: 0L);
        DiagnosticsFrameTimingRecord noneRec = noneSnap.Frames[^1];
        Assert.Equal(0u, noneRec.BackdropBlurCount);
        Assert.Equal(0u, noneRec.LiquidGlassCount);
        Assert.Equal(0u, noneRec.FxCoreCount);
        Assert.Equal(0u, noneRec.FxProceduralCount);
        Assert.Equal(0u, noneRec.FxPassCount);
        Assert.Equal(0u, noneRec.InnerShadowCount);
        Assert.Equal(0u, noneRec.LightSceneCount);
        Assert.Equal(0UL, noneSnap.Vram.FxStagingBytes);

        // 4. Blur pass budget caps at MAX_BLUR_PASSES_PER_FRAME = 16 even when 20 blur nodes are emitted.
        using RaviaTestHost<TwentyBlurNodesScene> capHost = RaviaTestHost.Create(new TwentyBlurNodesScene());
        collector.RecordFrameZeroGc(capHost.Controller, in stats, frameAllocatedBytes: 0L);
        DiagnosticsFrameTimingRecord capRec = collector.GetFramesSnapshot(limit: 10, sinceSequence: 0L).Frames[^1];
        Assert.Equal(16u, capRec.BackdropBlurCount);
    }

    [Fact]
    public void ProfilerCollectorAndPerfPill_ZeroGcSteadyState_AndPortraitSafeAreaClipping()
    {
        var scene = new MixedFxTelemetryScene();
        using RaviaTestHost<MixedFxTelemetryScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 320f,
                LogicalHeight = 568f,
                SafeArea = new SafeAreaInsets(Top: 44f, Right: 12f, Bottom: 24f, Left: 12f),
                EnableGpuRendering = false,
            });

        var collector = new DiagnosticsProfilerCollector();
        var devState = new MobileDevMenuState();
        var overlayOpts = new DiagnosticsOverlayOptions { ShowPerfPill = true, ShowDevMenu = false };
        RaviaRenderStats stats = new(drawCalls: 5, instanceCount: 30, glyphCount: 10, atlasUsedBytes: 2048);

        // 1. RecordFrameZeroGc steady-state 0 B GC.
        ZeroGcAssert.AssertZeroAllocations(
            () => collector.RecordFrameZeroGc(host.Controller, in stats, 0L),
            warmupIterations: 4,
            measuredIterations: 30,
            label: "DiagnosticsProfilerCollector.RecordFrameZeroGc (FX scene)");

        // 2. MobileDevMenuOverlay Perf Pill formatting + overlay pass allocates 0 B GC and respects safe-area width.
        ZeroGcAssert.AssertZeroAllocations(
            () =>
            {
                Assert.True(host.Arena.BeginDiagnosticsOverlayPass(out FrameBuilder ob, out ArenaOverlayCheckpoint cp));
                try
                {
                    MobileDevMenuOverlay.AppendOverlay(
                        ref ob,
                        sid: 9999u,
                        host.Controller,
                        host.Arena,
                        overlayOpts,
                        devState,
                        collector,
                        totalErrorCount: 0,
                        latestErrors: ReadOnlySpan<RuntimeErrorRecord?>.Empty,
                        totalNetworkCount: 0L,
                        latestNetwork: ReadOnlySpan<DiagnosticsHttpRecord?>.Empty);
                }
                finally
                {
                    host.Arena.RestoreOverlayCheckpoint(in cp);
                }
            },
            warmupIterations: 4,
            measuredIterations: 30,
            label: "MobileDevMenuOverlay.AppendPerfPill with FX telemetry");

        // Verify hit region stays strictly within [safe.Left + 8, vpW - safe.Right - 8].
        Assert.True(devState.TryGetHitRegion(DevMenuAction.ToggleDevMenu, out DevMenuHitRegion pillRegion));
        Assert.True(pillRegion.X >= 12f + 8f - 0.01f, $"Pill X={pillRegion.X} violated left safe area.");
        Assert.True(pillRegion.X + pillRegion.Width <= 320f - 12f - 8f + 0.01f, $"Pill right edge {pillRegion.X + pillRegion.Width} overflowed right safe area.");

        // Verify UTF-8 formatter omits zero counters and includes non-zero tags.
        Span<byte> buf = stackalloc byte[192];
        int len = MobileDevMenuOverlay.FormatPerfPillWithFxZeroGc(buf, 120, 2.1, 0, 36.4, 7, fxPasses: 3, blurPasses: 1, lightScenes: 0, computeDispatches: 2);
        string text = Encoding.UTF8.GetString(buf[..len]);
        Assert.Contains("120 fps", text, StringComparison.Ordinal);
        Assert.Contains("fx 3", text, StringComparison.Ordinal);
        Assert.Contains("blr 1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("lgt", text, StringComparison.Ordinal);
        Assert.Contains("cmp 2", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DiagnosticsAgentAndRemoteDriver_RoundTripFxAndVramTelemetryOverLoopbackWebSocket()
    {
        var scene = new MixedFxTelemetryScene();
        await using RaviaTestHost<MixedFxTelemetryScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 360f,
                LogicalHeight = 240f,
                EnableGpuRendering = false,
            });

        const string token = "e6a-fx-test-token";
        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("FxTelemetryApp", Port: 0, AuthToken: token));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint, authToken: token);
        host.Controller.MarkDirty();
        _ = host.StepFrame();

        DiagnosticsProfilerFramesSnapshot frames = await driver.GetProfilerFramesAsync(limit: 20);
        Assert.NotEmpty(frames.Frames);
        DiagnosticsFrameTimingRecord latest = frames.Frames[^1];
        Assert.Equal(1u, latest.BackdropBlurCount);
        Assert.Equal(1u, latest.LiquidGlassCount);
        Assert.Equal(3u, latest.FxPassCount);
        Assert.Equal(2u, latest.InnerShadowCount);
        Assert.Equal(1u, latest.LightSceneCount);
        Assert.Equal(2u, latest.LightSourceCount);

        DiagnosticsVramBreakdown vram = await driver.GetVramBreakdownAsync();
        Assert.Equal(3u, vram.FxDescriptorCount);
        Assert.Equal(1u, vram.BackdropBlurPassCount);
        Assert.Equal(1u, vram.LightSceneCount);
        Assert.Equal((2UL * 112UL) + 4736UL + 256UL, vram.FxStagingBytes);
        Assert.Equal((uint)RenderCapabilities.AllGpu, vram.ActiveCapabilitiesMask);
    }

    [Fact]
    public void ProfilerCollector_GuardsDetachedAndDisposedComputeBackend_AndForegroundBlurSuppressesBackdrop()
    {
        var scene = new ForegroundAndBackdropBlurScene();
        using RaviaTestHost<ForegroundAndBackdropBlurScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                EnableGpuRendering = false,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            });

        var collector = new DiagnosticsProfilerCollector();
        RaviaRenderStats stats = new(drawCalls: 2, instanceCount: 10, glyphCount: 0, atlasUsedBytes: 512);

        // 1. Same-node foreground blur + backdrop blur counts ForegroundBlurCount=1 and suppresses BackdropBlurCount=0.
        collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L);
        DiagnosticsFrameTimingRecord rec = collector.GetFramesSnapshot(limit: 5, sinceSequence: 0L).Frames[^1];
        Assert.Equal(1u, rec.ForegroundBlurCount);
        Assert.Equal(0u, rec.BackdropBlurCount);
        Assert.Equal(0u, rec.LiquidGlassCount);

        // 2. Disposed/throwing viewport backend SupportsCompute must NOT throw and records ComputeShadersSupported=false at 0 B GC.
        host.ComponentHost.AttachViewportManager(new GpuViewportManager(new ThrowingComputeViewportBackend()));
        collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L);
        Assert.False(collector.GetFramesSnapshot(limit: 5, sinceSequence: 0L).Vram.ComputeShadersSupported);

        // 3. Detached/suspended surface safely records ComputeShadersSupported=false with 0 B GC.
        host.Controller.SuspendSurface();
        ZeroGcAssert.AssertZeroAllocations(
            () => collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L),
            warmupIterations: 4,
            measuredIterations: 20,
            label: "DiagnosticsProfilerCollector.RecordFrameZeroGc (detached surface)");
        Assert.False(collector.GetFramesSnapshot(limit: 5, sinceSequence: 0L).Vram.ComputeShadersSupported);
    }

    [Fact]
    public void ProfilerCollector_RecordsAndResetsComputeDispatchCount_ZeroGc()
    {
        var scene = new MixedFxTelemetryScene();
        using RaviaTestHost<MixedFxTelemetryScene> host = RaviaTestHost.Create(
            scene,
            new RaviaTestHostOptions
            {
                LogicalWidth = 320f,
                LogicalHeight = 200f,
                EnableGpuRendering = false,
                InitialRenderCapabilities = RenderCapabilities.AllGpu,
            });

        var computeBackend = new CountingComputeViewportBackend();
        using var manager = new GpuViewportManager(computeBackend);
        host.ComponentHost.AttachViewportManager(manager);

        var collector = new DiagnosticsProfilerCollector();
        RaviaRenderStats stats = new(drawCalls: 2, instanceCount: 10, glyphCount: 0, atlasUsedBytes: 512);

        var cmd = new GpuComputeDispatchCommand
        {
            Pipeline = new GpuComputePipelineHandle(1u, 1u),
            StorageBuffer0 = new GpuBufferHandle(1u, 1u),
            StorageBufferCount = 1u,
            WorkgroupsX = 1u,
            WorkgroupsY = 1u,
            WorkgroupsZ = 1u,
        };
        manager.DispatchComputeLocked(computeBackend, in cmd);
        manager.DispatchComputeLocked(computeBackend, in cmd);

        collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L);
        DiagnosticsProfilerFramesSnapshot snap1 = collector.GetFramesSnapshot(limit: 5, sinceSequence: 0L);
        Assert.Equal(2u, snap1.Frames[^1].ComputeDispatchCount);
        Assert.Equal(2u, snap1.Vram.ComputeDispatchCount);
        Assert.True(snap1.Vram.ComputeShadersSupported);

        // Next idle frame resets count to 0 cleanly at 0 B GC.
        collector.RecordFrameZeroGc(host.Controller, in stats, frameAllocatedBytes: 0L);
        DiagnosticsProfilerFramesSnapshot snap2 = collector.GetFramesSnapshot(limit: 5, sinceSequence: 0L);
        Assert.Equal(0u, snap2.Frames[^1].ComputeDispatchCount);
        Assert.Equal(0u, snap2.Vram.ComputeDispatchCount);
    }

    private sealed class InlineSyncDispatcher : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => false;
        public bool IsUiThread => true;
        public bool TryPost(Action callback)
        {
            callback();
            return true;
        }
    }

    private sealed class MixedFxTelemetryScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            uint rootIdx = b.OpenBox(in root, selfId.Value, 1u);

            // 1. Active LiquidGlass + BackdropBlur + 2 InnerShadows + MeshGradient + Aurora + 0-intensity Aurora.
            Style card = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(90f),
                Background = ColorToken.FromHexRgba(0xFFFFFF18u),
            };
            uint cardIdx = b.Box(in card, selfId.Value, 2u);
            b.ApplyNodeEffectPatch(cardIdx, new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: 14f));
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 12f, refractionStrength: 0.3f);
            b.AttachFxDescriptor(cardIdx, in glass);
            GpuFxDescriptor mesh = GpuFxDescriptor.MeshGradient(
                ColorToken.FromHexRgba(0x111827FFu),
                ColorToken.FromHexRgba(0x1E3A8AFFu),
                ColorToken.FromHexRgba(0x0F172AFFu),
                ColorToken.FromHexRgba(0x312E81FFu));
            b.AttachFxDescriptor(cardIdx, in mesh);
            GpuFxDescriptor aurora = new()
            {
                Kind = GpuFxKind.Aurora,
                LayerMode = GpuFxLayerMode.Overlay,
                Flags = GpuFxFlags.TimeAnimated,
                Intensity = 0.9f,
                Color0 = ColorToken.FromHexRgba(0x38BDF8FFu),
            };
            b.AttachFxDescriptor(cardIdx, in aurora);
            GpuFxDescriptor inactiveAurora = aurora with { Intensity = 0f };
            b.AttachFxDescriptor(cardIdx, in inactiveAurora);
            ReadOnlySpan<InnerShadow> shadows =
            [
                new InnerShadow(0f, 1f, 4f, 0f, ColorToken.FromHexRgba(0x00000044u)),
                new InnerShadow(0f, -1f, 3f, 0f, ColorToken.FromHexRgba(0xFFFFFF22u)),
            ];
            b.AttachInnerShadows(cardIdx, shadows);

            // 2. DisplayNone node + DisplayNone parent with active child (both must be excluded from active counters).
            Style hidden = card with { Flags = StyleFlags.DisplayNone };
            uint hiddenIdx = b.Box(in hidden, selfId.Value, 3u);
            b.ApplyNodeEffectPatch(hiddenIdx, new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: 12f));
            b.AttachFxDescriptor(hiddenIdx, in aurora);

            _ = b.OpenBox(in hidden, selfId.Value, 10u);
            uint hiddenChildIdx = b.Box(in card, selfId.Value, 11u);
            b.ApplyNodeEffectPatch(hiddenChildIdx, new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: 10f));
            b.AttachFxDescriptor(hiddenChildIdx, in aurora);
            b.CloseBox();

            // 2b. Non-glass descriptor on Backdrop layer & empty LightScene (0 lights, 0 ambient) must both be excluded.
            uint ignoredIdx = b.Box(in card, selfId.Value, 12u);
            GpuFxDescriptor backdropMesh = mesh with { LayerMode = GpuFxLayerMode.Backdrop };
            b.AttachFxDescriptor(ignoredIdx, in backdropMesh);
            LightSceneDesc emptyLight = new() { AmbientIntensity = 0f };
            b.AttachLightScene(ignoredIdx, in emptyLight, ReadOnlySpan<LightSource>.Empty, ReadOnlySpan<LightOccluder>.Empty);

            // 3. BackdropFallbackSolid node (must NOT count as active backdrop blur).
            uint solidIdx = b.Box(in card, selfId.Value, 4u);
            b.ApplyNodeEffectPatch(
                solidIdx,
                new NodeEffectPatch(
                    NodeEffectPatchMask.BackdropBlur | NodeEffectPatchMask.BackdropFallbackSolid,
                    backdropBlurPx: 12f,
                    backdropFallbackSolid: true));

            // 4. Scoped LightScene (2 lights, 3 occluders).
            LightSceneDesc lightScene = LightSceneDesc.Default;
            ReadOnlySpan<LightSource> lights =
            [
                LightSource.Point(40f, 40f, ColorToken.FromHexRgba(0x38BDF8FFu)),
                LightSource.Point(120f, 40f, ColorToken.FromHexRgba(0xEC4899FFu)),
            ];
            ReadOnlySpan<LightOccluder> occluders =
            [
                LightOccluder.FromRect(10f, 10f, 20f, 20f),
                LightOccluder.FromRect(50f, 10f, 20f, 20f),
                LightOccluder.FromRect(90f, 10f, 20f, 20f),
            ];
            b.AttachLightScene(rootIdx, in lightScene, lights, occluders);

            b.CloseBox();
        }
    }

    private sealed class TwentyBlurNodesScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            _ = b.OpenBox(in root, selfId.Value, 1u);

            Style item = Style.Default with
            {
                Width = Dimension.Px(20f),
                Height = Dimension.Px(20f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            for (uint i = 0; i < 20u; i++)
            {
                uint idx = b.Box(in item, selfId.Value, 10u + i);
                b.ApplyNodeEffectPatch(idx, new NodeEffectPatch(NodeEffectPatchMask.BackdropBlur, backdropBlurPx: 8f));
            }

            b.CloseBox();
        }
    }

    private sealed class ForegroundAndBackdropBlurScene : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style box = Style.Default with
            {
                Width = Dimension.Px(160f),
                Height = Dimension.Px(90f),
                Background = ColorToken.FromHexRgba(0xFFFFFF20u),
            };
            uint idx = b.Box(in box, selfId.Value, 1u);
            b.ApplyNodeEffectPatch(
                idx,
                new NodeEffectPatch(
                    NodeEffectPatchMask.ForegroundBlur | NodeEffectPatchMask.BackdropBlur,
                    foregroundBlurPx: 8f,
                    backdropBlurPx: 12f));
            GpuFxDescriptor glass = GpuFxDescriptor.LiquidGlass(bevelWidthPx: 8f, refractionStrength: 0.25f);
            b.AttachFxDescriptor(idx, in glass);
        }
    }

    private sealed class ThrowingComputeViewportBackend : IGpuViewportBackend
    {
        public bool SupportsCompute => throw new ObjectDisposedException("Simulated disposed GPU surface.");
        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(1u, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => new(1u, 1u);
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => new(1u, 1u);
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
        { }
    }

    private sealed class CountingComputeViewportBackend : IGpuViewportBackend
    {
        public bool SupportsCompute => true;
        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(1u, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => new(1u, 1u);
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => new(1u, 1u);
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) { }
        public void DestroyBuffer(GpuBufferHandle handle) { }
        public GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor) => new(1u, 1u);
        public void DestroyComputePipeline(GpuComputePipelineHandle handle) { }
        public void DispatchCompute(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes) { }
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
        { }
    }
}
