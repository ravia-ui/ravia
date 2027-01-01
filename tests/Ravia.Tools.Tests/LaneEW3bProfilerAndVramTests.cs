using Ravia.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Testing;
using Xunit;

namespace Ravia.Tools.Tests;

[Collection("LaneEW3bNonParallel")]
public sealed class LaneEW3bProfilerAndVramTests
{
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

    private sealed class CountingFrameRenderer : IFrameRenderer
    {
        public int ComputeLayoutOnlyCalls { get; private set; }
        public int RenderFrameCalls { get; private set; }
        public bool ThrowOnImageStats { get; set; }
        public RaviaImageCacheStats ImageStats { get; set; } = new();

        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ComputeLayoutOnlyCalls++;
            return true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            RenderFrameCalls++;
            return new RaviaRenderStats(2u, 24u, 14u, 98_304u);
        }

        public RaviaRenderStats RedrawCached() => new(2u, 24u, 14u, 98_304u);

        public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
        {
            if (ThrowOnImageStats)
            {
                throw new ObjectDisposedException("Simulated disposed native surface.");
            }

            stats = ImageStats;
            return true;
        }
    }

    private sealed class ProfilingChildComponent : RaviaComponent
    {
        public int Value { get; set; }
        public bool ReadDirection { get; set; }
        public bool ReadViewport { get; set; }
        public int LastCascading { get; private set; }
        public bool ReadCascading { get; set; }

        public void MarkDirtySelf() => StateHasChanged();

        protected override bool ApplyCascadingParameters(scoped ref FrameBuilder b)
        {
            if (ReadCascading && b.TryReadCascadingValue(null, out int nextVal) && nextVal != LastCascading)
            {
                LastCascading = nextVal;
                return true;
            }

            return false;
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            if (ReadDirection)
            {
                _ = b.IsRtl;
            }

            if (ReadViewport)
            {
                _ = b.ViewportWidth;
            }

            Style box = Style.Default with
            {
                Width = Dimension.Px(120f),
                Height = Dimension.Px(32f),
                Background = ColorToken.FromTheme(ThemeColorId.Surface),
            };
            Style txt = Style.Default with
            {
                FontSize = 13f,
                TextColor = ColorToken.FromTheme(ThemeColorId.TextPrimary),
            };
            _ = b.OpenBox(in box, self.Value, 1u);
            _ = b.Text(in txt, $"Child:{Value}:{LastCascading}", self.Value, 2u);
            b.CloseBox();
        }
    }

    private sealed class ProfilingRootComponent : RaviaComponent
    {
        public ProfilingChildComponent? Child { get; private set; }
        public ComponentId ChildId { get; private set; }
        public int ChildValue { get; set; } = 1;
        public int CascadingNumber { get; set; } = 10;
        public bool NextParamsChanged { get; set; }
        public bool NextForceRender { get; set; }
        public bool ChildReadsDirection { get; set; }
        public bool ChildReadsViewport { get; set; }
        public bool ChildReadsCascading { get; set; }
        public bool MountLateChild { get; set; }

        public void TriggerRerender() => StateHasChanged();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId self = b.OwnerId;
            int cascadingVal = CascadingNumber;
            using CascadingValueScope<int> scope = b.PushCascadingValue(self, 1u, 0u, in cascadingVal);

            Style root = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Direction = FlexDirection.Column,
            };
            _ = b.OpenCol(in root, self.Value, 1u);

            if (!b.TryGetChild(self, 10u, 0u, out ProfilingChildComponent? child, out ComponentId childId))
            {
                child = new ProfilingChildComponent();
                childId = b.MountChild(self, 10u, 0u, child);
            }

            Child = child;
            ChildId = childId;
            child.Value = ChildValue;
            child.ReadDirection = ChildReadsDirection;
            child.ReadViewport = ChildReadsViewport;
            child.ReadCascading = ChildReadsCascading;

            bool pc = NextParamsChanged;
            bool fr = NextForceRender;
            NextParamsChanged = false;
            NextForceRender = false;
            b.RenderChild(child, childId, paramsChanged: pc, forceRender: fr);

            if (MountLateChild)
            {
                if (!b.TryGetChild(self, 20u, 0u, out ProfilingChildComponent? lateChild, out ComponentId lateId))
                {
                    lateChild = new ProfilingChildComponent { Value = 777 };
                    lateId = b.MountChild(self, 20u, 0u, lateChild);
                }

                b.RenderChild(lateChild, lateId, paramsChanged: false);
            }

            b.CloseCol();
        }
    }

    [Fact]
    public async Task FramePhaseTiming_ZeroRedundantLayoutWhenDetachedOrStandalonePerfPill_AndExactSplitWhenAttached()
    {
        var root = new ProfilingRootComponent();
        var scene = new ComponentScene<ProfilingRootComponent>(root);
        using var arena = new FrameArena();
        var renderer = new CountingFrameRenderer();
        var controller = new FrameLoopController(
            scene,
            arena,
            renderer,
            ViewportMetrics.FromLogical(800f, 600f, 1f, SafeAreaInsets.Zero, InputModality.Pointer));

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("ProfilerLayoutGate", Port: 0));

        // 1. Detached (0 clients, no overlay): 0 extra ComputeLayoutOnly calls!
        Assert.False(agent.IsProfilerRecording);
        _ = controller.StepIfDirty();
        Assert.Equal(0, renderer.ComputeLayoutOnlyCalls);
        Assert.True(controller.LastFrameTimings.LayoutIncludedInGpu);

        // 2. Standalone Perf Pill (no IDE client, NeedsPreOverlayLayoutBoxes == false): still 0 extra ComputeLayoutOnly calls!
        await using (RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint))
        {
            await driver.SetOverlayOptionsAsync(new DiagnosticsOverlayOptions { ShowPerfPill = true });
        }

        // Wait briefly for client disconnect to decrement ActiveClientCount to 0.
        for (int i = 0; i < 40 && agent.ActiveClientCount > 0; i++)
        {
            await Task.Delay(15);
        }

        Assert.Equal(0, agent.ActiveClientCount);
        Assert.True(agent.IsOverlayActive);
        Assert.False(agent.NeedsPreOverlayLayoutBoxes);
        int layoutBeforePill = renderer.ComputeLayoutOnlyCalls;
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(layoutBeforePill, renderer.ComputeLayoutOnlyCalls);
        Assert.True(controller.LastFrameTimings.LayoutIncludedInGpu);

        // 3. IDE-attached without overlay: runs ComputeLayoutOnly once & isolates BuildMs/LayoutMs/GpuMs!
        await using RaviaRemoteDriver attachedDriver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        await attachedDriver.ClearOverlayAsync();
        int layoutBeforeAttached = renderer.ComputeLayoutOnlyCalls;
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(layoutBeforeAttached + 1, renderer.ComputeLayoutOnlyCalls);
        Assert.False(controller.LastFrameTimings.LayoutIncludedInGpu);

        DiagnosticsProfilerFramesSnapshot snap = await attachedDriver.GetProfilerFramesAsync(limit: 16);
        Assert.NotEmpty(snap.Frames);
        DiagnosticsFrameTimingRecord latest = snap.Frames[^1];
        Assert.False(latest.LayoutIncludedInGpu);
        Assert.Equal(FrameStepKind.FullRender, latest.StepKind);
        Assert.True(latest.TotalMs >= 0d);
        Assert.Equal(2u, latest.DrawCalls);
    }

    [Fact]
    public async Task MemoizationMissAttribution_ClassifiesAllReasons_RecordsPositiveNodeCount_AndSuppressesSyntheticAttach()
    {
        var root = new ProfilingRootComponent
        {
            ChildReadsDirection = true,
            ChildReadsViewport = true,
            ChildReadsCascading = true,
        };
        var scene = new ComponentScene<ProfilingRootComponent>(root);
        using var arena = new FrameArena();
        var renderer = new CountingFrameRenderer();
        var controller = new FrameLoopController(
            scene,
            arena,
            renderer,
            ViewportMetrics.FromLogical(800f, 600f, 1f, SafeAreaInsets.Zero, InputModality.Pointer));

        // Initial render while detached.
        _ = controller.StepIfDirty();

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("MemoMissAttribution", Port: 0));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        // Frame right after SetDiagnosticsAttached(true): synthetic attach sweep MUST NOT leak into miss ring!
        _ = controller.StepIfDirty();
        DiagnosticsMemoMissSnapshot afterAttach = await driver.GetMemoMissesAsync(limit: 50);
        Assert.Empty(afterAttach.Misses);

        // Clean parent rerender -> memo HIT (0 misses)!
        root.TriggerRerender();
        _ = controller.StepIfDirty();
        DiagnosticsMemoMissSnapshot afterHit = await driver.GetMemoMissesAsync(limit: 50);
        Assert.Empty(afterHit.Misses);
        Assert.True(afterHit.TotalMemoHitCount > 0);

        // 1. PropsChanged
        root.ChildValue = 2;
        root.NextParamsChanged = true;
        root.TriggerRerender();
        _ = controller.StepIfDirty();

        // 2. DirtyState
        root.Child!.MarkDirtySelf();
        _ = controller.StepIfDirty();

        // 3. ParentForced
        root.NextForceRender = true;
        root.TriggerRerender();
        _ = controller.StepIfDirty();

        // 4. ThemeEpoch
        ThemePalette light = ThemePalettes.Light;
        controller.SwapThemePalette(in light);
        root.Child!.MarkDirtySelf();
        _ = controller.StepIfDirty();

        // 5. LocaleEpoch (RTL flip)
        scene.Host.DirectionOverride = TextDirection.Rtl;
        _ = controller.StepIfDirty();

        // 6. ViewportEpoch (safe-area / resize change)
        _ = controller.HandleSafeAreaChanged(new SafeAreaInsets(Top: 44f, Right: 0f, Bottom: 34f, Left: 0f));

        // 7. CascadingChanged
        root.CascadingNumber = 99;
        root.TriggerRerender();
        _ = controller.StepIfDirty();

        // 8. FirstRender (dynamically mount a brand-new child while diagnostics profiling is attached)
        root.MountLateChild = true;
        root.TriggerRerender();
        _ = controller.StepIfDirty();

        DiagnosticsMemoMissSnapshot snap = await driver.GetMemoMissesAsync(limit: 50);
        var reasons = snap.Misses.Select(static m => m.Reason).ToList();
        Assert.Contains(MemoizationMissReason.FirstRender, reasons);
        Assert.Contains(MemoizationMissReason.PropsChanged, reasons);
        Assert.Contains(MemoizationMissReason.DirtyState, reasons);
        Assert.Contains(MemoizationMissReason.ParentForced, reasons);
        Assert.Contains(MemoizationMissReason.ThemeEpoch, reasons);
        Assert.Contains(MemoizationMissReason.LocaleEpoch, reasons);
        Assert.Contains(MemoizationMissReason.ViewportEpoch, reasons);
        Assert.Contains(MemoizationMissReason.CascadingChanged, reasons);
        Assert.All(snap.Misses, static m =>
        {
            Assert.True(m.NodeCount > 0u, $"Expected positive NodeCount for {m.Reason}");
            Assert.Equal(nameof(ProfilingChildComponent), m.ComponentTypeName);
        });
    }

    [Fact]
    public async Task ProfilerResetAndRingWrap_PreservesMonotonicSequenceContinuity()
    {
        var root = new ProfilingRootComponent();
        var scene = new ComponentScene<ProfilingRootComponent>(root);
        using var arena = new FrameArena();
        var renderer = new CountingFrameRenderer();
        var controller = new FrameLoopController(
            scene,
            arena,
            renderer,
            ViewportMetrics.FromLogical(640f, 480f, 1f));

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("RingWrap", Port: 0));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);

        for (int i = 0; i < 10; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        DiagnosticsProfilerFramesSnapshot beforeReset = await driver.GetProfilerFramesAsync(limit: 50);
        long seqBeforeReset = beforeReset.LatestSequence;
        Assert.True(seqBeforeReset >= 10L);

        await driver.ResetProfilerAsync();
        DiagnosticsProfilerFramesSnapshot rightAfterReset = await driver.GetProfilerFramesAsync(limit: 50);
        Assert.Empty(rightAfterReset.Frames);
        Assert.Equal(seqBeforeReset, rightAfterReset.LatestSequence);

        // Burst 500 frames (exceeding 256-slot ring buffer capacity).
        for (int i = 0; i < 500; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        DiagnosticsProfilerFramesSnapshot afterBurst = await driver.GetProfilerFramesAsync(limit: 256);
        Assert.Equal(256, afterBurst.Frames.Length);
        Assert.Equal(seqBeforeReset + 500L, afterBurst.LatestSequence);
        for (int i = 1; i < afterBurst.Frames.Length; i++)
        {
            Assert.Equal(afterBurst.Frames[i - 1].Sequence + 1L, afterBurst.Frames[i].Sequence);
        }
    }

    [Fact]
    public async Task LiveVramBreakdown_ReportsRealNativeMetrics_AndSurvivesSuspendedOrDisposedSurface()
    {
        using RaviaTestHost<ProfilingRootComponent> host = RaviaTestHost.Create(
            new ProfilingRootComponent(),
            new RaviaTestHostOptions { LogicalWidth = 640f, LogicalHeight = 480f });

        using RaviaDiagnosticsAgent agent = RaviaDiagnosticsAgent.Attach(
            host.Controller,
            new InlineSyncDispatcher(),
            new RaviaDiagnosticsHostOptions("VramLiveTest", Port: 0));

        await using RaviaRemoteDriver driver = await RaviaRemoteDriver.ConnectAsync(agent.BoundEndpoint);
        host.Controller.MarkDirty();
        _ = host.Controller.StepIfDirty();
        // Trigger lazy headless GPU surface initialization so real native atlas + image cache budgets are active.
        _ = await driver.CapturePngAsync();

        DiagnosticsVramBreakdown live = await driver.GetVramBreakdownAsync();
        Assert.True(live.ProcessFootprintBytes > 0UL);
        Assert.True(live.SwapchainEstimatedBytes > 0UL);
        Assert.True(live.ImageCacheBudgetBytes > 0UL);
        Assert.True(live.GlyphAtlasUsedBytes > 0UL);
        Assert.True(live.TotalGpuEstimatedBytes >= live.SwapchainEstimatedBytes + live.GlyphAtlasUsedBytes);

        // Verify ImageCacheResidentBytes & ViewportResidentBytes aggregation against populated renderer/viewport stats.
        var populatedRenderer = new CountingFrameRenderer
        {
            ImageStats = CreateImageCacheStats(residentBytes: 4_194_304UL, budgetBytes: 16_777_216UL, atlasCount: 3u, standaloneCount: 1u),
        };
        host.Controller.ResumeSurface(populatedRenderer);
        host.Controller.Scene.DiagnosticsComponentHost!.AttachViewportManager(new GpuViewportManager(new StubViewportBackend(2_097_152UL, 8_388_608UL)));
        _ = host.Controller.StepIfDirty();
        DiagnosticsVramBreakdown populated = await driver.GetVramBreakdownAsync();
        Assert.Equal(98_304UL, populated.GlyphAtlasUsedBytes);
        Assert.Equal(4_194_304UL, populated.ImageCacheResidentBytes);
        Assert.Equal(2_097_152UL, populated.ViewportResidentBytes);
        Assert.True(populated.TotalGpuEstimatedBytes >= 98_304UL + 4_194_304UL + 2_097_152UL);

        // Suspend surface (e.g., Android SurfaceDestroyed): must NOT throw and must zero native counters while keeping ProcessFootprintBytes!
        host.Controller.SuspendSurface();
        DiagnosticsVramBreakdown suspended = await driver.GetVramBreakdownAsync();
        Assert.Equal(0UL, suspended.GlyphAtlasUsedBytes);
        Assert.Equal(0UL, suspended.ImageCacheResidentBytes);
        Assert.Equal(0UL, suspended.ViewportResidentBytes);
        Assert.Equal(0UL, suspended.SwapchainEstimatedBytes);
        Assert.True(suspended.ProcessFootprintBytes > 0UL);

        // ObjectDisposedException from a racing native surface query must also be caught cleanly!
        var throwingRenderer = new CountingFrameRenderer { ThrowOnImageStats = true };
        host.Controller.ResumeSurface(throwingRenderer);
        DiagnosticsVramBreakdown disposedSafe = await driver.GetVramBreakdownAsync();
        Assert.Equal(0UL, disposedSafe.ImageCacheResidentBytes);
        Assert.True(disposedSafe.ProcessFootprintBytes > 0UL);
    }

    private static unsafe RaviaImageCacheStats CreateImageCacheStats(
        ulong residentBytes,
        ulong budgetBytes,
        uint atlasCount,
        uint standaloneCount)
    {
        byte* buf = stackalloc byte[32];
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(buf + 0, residentBytes);
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(buf + 8, budgetBytes);
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(buf + 16, atlasCount);
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(buf + 20, standaloneCount);
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(buf + 24, 1u);
        System.Runtime.CompilerServices.Unsafe.WriteUnaligned(buf + 28, 0u);
        return System.Runtime.CompilerServices.Unsafe.ReadUnaligned<RaviaImageCacheStats>(buf);
    }

    private sealed class StubViewportBackend(ulong residentBytes, ulong budgetBytes) : IGpuViewportBackend
    {
        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(1u, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => new(residentBytes, budgetBytes, 1u, 1u, 1u, 0u);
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
}
