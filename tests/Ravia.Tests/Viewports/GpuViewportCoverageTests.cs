using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests.Viewports;

public sealed class GpuViewportCoverageTests
{
    private const string SimpleUniformWgsl = """
        struct U { color: vec4<f32> };
        @group(0) @binding(0) var<uniform> u: U;
        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> {
            var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
            return vec4<f32>(p[idx], 0.0, 1.0);
        }
        @fragment fn fs_main() -> @location(0) vec4<f32> { return u.color; }
        """;

    private const string NoUniformWgsl = """
        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> {
            var p = array<vec2<f32>, 3>(vec2(-1.0, -3.0), vec2(3.0, 1.0), vec2(-1.0, 1.0));
            return vec4<f32>(p[idx], 0.0, 1.0);
        }
        @fragment fn fs_main() -> @location(0) vec4<f32> { return vec4<f32>(0.2, 0.8, 0.4, 1.0); }
        """;

    [StructLayout(LayoutKind.Sequential)]
    private struct ColorUniform
    {
        public float R, G, B, A;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BigUniform
    {
        public float A0, A1, A2, A3, A4, A5, A6, A7, A8, A9, A10, A11, A12, A13, A14, A15;
    }

    [Fact]
    public void ValueTypeHandles_Options_And_DefaultInterfaceMembers_BehaveCorrectly()
    {
        var vh1 = new GpuViewportHandle(1, 2);
        var vh2 = new GpuViewportHandle(1, 2);
        var vh3 = new GpuViewportHandle(2, 2);
        Assert.True(vh1.IsValid);
        Assert.False(GpuViewportHandle.None.IsValid);
        Assert.True(vh1 == vh2);
        Assert.True(vh1 != vh3);
        Assert.True(vh1.Equals((object)vh2));
        Assert.False(vh1.Equals("nope"));
        Assert.Equal(vh1.GetHashCode(), vh2.GetHashCode());

        var ph1 = new GpuPipelineHandle(3, 4);
        var ph2 = new GpuPipelineHandle(3, 4);
        var ph3 = new GpuPipelineHandle(3, 5);
        Assert.True(ph1.IsValid);
        Assert.False(GpuPipelineHandle.None.IsValid);
        Assert.True(ph1 == ph2);
        Assert.True(ph1 != ph3);
        Assert.True(ph1.Equals((object)ph2));
        Assert.False(ph1.Equals(null));
        Assert.Equal(ph1.GetHashCode(), ph2.GetHashCode());

        var bh1 = new GpuBufferHandle(5, 6);
        var bh2 = new GpuBufferHandle(5, 6);
        var bh3 = new GpuBufferHandle(5, 7);
        Assert.True(bh1.IsValid);
        Assert.False(GpuBufferHandle.None.IsValid);
        Assert.True(bh1 == bh2);
        Assert.True(bh1 != bh3);
        Assert.True(bh1.Equals((object)bh2));
        Assert.False(bh1.Equals(42));
        Assert.Equal(bh1.GetHashCode(), bh2.GetHashCode());

        var opt1 = new GpuViewportOptions(GpuViewportDepthFormat.Depth24Plus, 1, GpuViewportFlags.FlipY);
        var opt2 = new GpuViewportOptions(GpuViewportDepthFormat.Depth24Plus, 1, GpuViewportFlags.FlipY);
        var opt3 = GpuViewportOptions.Default;
        Assert.True(opt1 == opt2);
        Assert.True(opt1 != opt3);
        Assert.True(opt1.Equals((object)opt2));
        Assert.False(opt1.Equals("x"));
        Assert.Equal(opt1.GetHashCode(), opt2.GetHashCode());

        // Exercise IGpuViewport default interface method implementations cleanly.
        IGpuViewport minimal = new MinimalViewport();
        Assert.Equal(GpuViewportOptions.Default, minimal.Options);
        Assert.False(minimal.WantsAnimationTick);
        minimal.AttachInvalidationHost(null);
        minimal.Tick(0.016f);
        minimal.OnGpuDeviceLost();
    }

    [Fact]
    public void RenderContext_FullApi_Scissor_PreservePrevious_UpdateBuffer_UniformSlabGrowth_And_BackendValidation()
    {
        using var headless = new RaviaHeadlessRenderer(64, 64);

        // Backend helper argument validation checks.
        var emptyWgsl = new GpuPipelineDescriptor { WgslSource = "", VertexEntry = "vs_main", FragmentEntry = "fs_main" };
        Assert.Throws<ArgumentException>(() => headless.CreatePipeline(in emptyWgsl));
        var emptyVs = new GpuPipelineDescriptor { WgslSource = NoUniformWgsl, VertexEntry = "", FragmentEntry = "fs_main" };
        Assert.Throws<ArgumentException>(() => headless.CreatePipeline(in emptyVs));
        var emptyFs = new GpuPipelineDescriptor { WgslSource = NoUniformWgsl, VertexEntry = "vs_main", FragmentEntry = "" };
        Assert.Throws<ArgumentException>(() => headless.CreatePipeline(in emptyFs));

        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var vpManager = new GpuViewportManager(headless);

        var fullApiVp = new FullApiExerciserViewport();
        var root = new SingleViewportTestRoot(fullApiVp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessSimpleRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: Clear + CreateBuffer + UpdateBuffer (raw & typed) + SetScissor + ResetScissor + SetUniformBytes + ClearUniform + slab growth (>64 cmds & >4 KiB uniform).
        _ = controller.StepIfDirty();
        Assert.True(fullApiVp.ObservedValidHandle);
        Assert.Equal(64u, fullApiVp.ObservedPhysWidth);
        Assert.Equal(64u, fullApiVp.ObservedPhysHeight);
        Assert.True(fullApiVp.ObservedLogicalWidth > 0f);
        Assert.True(fullApiVp.ObservedLogicalHeight > 0f);
        Assert.Equal(1f, fullApiVp.ObservedDpiScale);
        Assert.True(fullApiVp.ObservedCommandCount > 64);

        // Frame 2: PreservePrevious(preserveDepth: true) & PreservePrevious(preserveDepth: false) + DestroyBuffer + DestroyPipeline.
        fullApiVp.UsePreservePrevious = true;
        fullApiVp.RequestRedraw();
        _ = controller.StepIfDirty();

        fullApiVp.PreserveDepth = false;
        fullApiVp.CleanupOnRender = true;
        fullApiVp.RequestRedraw();
        _ = controller.StepIfDirty();
        Assert.True(fullApiVp.CleanedUp);
    }

    [Fact]
    public void Manager_SlotTable_Growth_Swap_Reparent_ZeroSize_Wakeup_Dispose_And_HoverPointerMove()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);

        int wakeups = 0;
        using var mgr1 = new GpuViewportManager(headless);
        mgr1.SetWakeup(() => wakeups++);
        Assert.Equal(1u, mgr1.DeviceEpoch);
        Assert.Same(headless, mgr1.Backend);
        using var mgr2 = new GpuViewportManager(headless);

        // Empty / null-backend early-return paths.
        using var nullMgr = new GpuViewportManager(backend: null);
        var emptyTable = new GpuViewportSlotTable();
        nullMgr.PrepareViewports(arena, emptyTable);
        Assert.False(nullMgr.RenderDirtyViewportsOnly(emptyTable));
        Assert.Equal(0u, nullMgr.GetStats().ActiveViewportCount);
        nullMgr.NotifyDeviceLost();
        nullMgr.PurgeTextures(aggressive: false);

        // Mount 18 viewports to grow slot table past InitialCapacity (16), plus a zero-size viewport.
        var root = new MultiViewportTestRoot(18, includeZeroSize: true);
        var scene = new ComponentScene<MultiViewportTestRoot>(root);
        scene.Host.SetCrossThreadWakeup(() => wakeups++);
        scene.AttachViewportManager(mgr1);
        Assert.Equal(0, scene.Host.ViewportSlots.ActiveCount);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessSimpleRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        _ = controller.StepIfDirty();
        Assert.Equal(20, scene.Host.ViewportSlots.ActiveCount);

        // RequestRedraw triggers wakeup callback, AND animating alongside a 0x0 sibling stays on CachedViewportRedraw!
        int wakesBefore = wakeups;
        int fullBefore = controller.FullRenderCount;
        root.Viewports[0].RequestRedraw();
        Assert.True(wakeups > wakesBefore);
        FrameStepResult siblingCached = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedViewportRedraw, siblingCached.Kind);
        Assert.Equal(fullBefore, controller.FullRenderCount);

        // RebindBackend(sameBackend) must be idempotent and never leak native handles or VRAM.
        GpuViewportStats statsBeforeSameRebind = mgr1.GetStats();
        uint epochBeforeSameRebind = mgr1.DeviceEpoch;
        mgr1.RebindBackend(headless);
        Assert.Equal(epochBeforeSameRebind, mgr1.DeviceEpoch);
        Assert.Equal(statsBeforeSameRebind.ActiveViewportCount, mgr1.GetStats().ActiveViewportCount);
        Assert.Equal(statsBeforeSameRebind.ResidentBytes, mgr1.GetStats().ResidentBytes);

        // Hovered (uncaptured) PointerMove over <GpuViewport> dispatches UiEventKind.PointerMove!
        var hoverMove = new PointerInputEvent(PointerEventKind.Move, 10f, 10f);
        _ = controller.HandlePointerEvent(in hoverMove);
        Assert.True(root.HoverMoveCount > 0);

        // Swap viewport instance in-place on slot 0 (detaches old invalidation host, attaches new one).
        var replacement = new MinimalTrackedViewport();
        root.ReplaceFirstViewport(replacement);
        _ = controller.StepIfDirty();
        Assert.True(replacement.HostAttached);
        Assert.False(root.PreviousFirstViewport!.HostAttached);

        // Re-attach scene to mgr2 (destroys handles on mgr1, re-attaches invalidation hosts to mgr2).
        scene.AttachViewportManager(mgr2);
        // Attaching same manager again is a no-op.
        scene.AttachViewportManager(mgr2);
        _ = controller.StepIfDirty();
        Assert.True(mgr2.GetStats().ActiveViewportCount > 0);

        // Shrink count -> PruneUnvisited releases unvisited slots; unmount child -> ReleaseForComponent.
        root.SetCount(2);
        _ = controller.StepIfDirty();
        Assert.Equal(4, scene.Host.ViewportSlots.ActiveCount); // 2 + zero-size + child

        root.SetMountChildViewport(false);
        _ = controller.StepIfDirty();
        Assert.Equal(3, scene.Host.ViewportSlots.ActiveCount); // child released via ReleaseForComponent!

        // Clear and post-Dispose idempotent guards.
        mgr2.Dispose();
        mgr2.Dispose();
        mgr2.NotifyDeviceLost();
        mgr2.PurgeTextures(aggressive: true);
        mgr2.RequestRedraw();
        scene.Host.ViewportSlots.Clear();
        Assert.Equal(0, scene.Host.ViewportSlots.ActiveCount);
    }

    [Fact]
    public void BudgetExceeded_DegradesGracefullyWithoutEscapingFrameLoop_AndRecovers()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var vpManager = new GpuViewportManager(headless);

        // Constrain budget below a 64x64 RGBA8 target (16,384 B).
        headless.SetViewportBudget(1024);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessSimpleRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        // 1. Initial frame over budget must NOT throw out of StepIfDirty().
        FrameStepResult overBudgetFrame = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, overBudgetFrame.Kind);
        Assert.Equal(0, vp.RenderCount);
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);

        // Subsequent redraw request while still unallocated/over-budget stays graceful without crashing or relayout-looping.
        int fullBefore = controller.FullRenderCount;
        vp.RequestRedraw();
        FrameStepResult cachedWhileOmitted = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedViewportRedraw, cachedWhileOmitted.Kind);
        Assert.Equal(fullBefore, controller.FullRenderCount);

        // 2. Raising budget to fit 64x64 recovers seamlessly on next layout pass.
        headless.SetViewportBudget(64UL * 64 * 4);
        controller.MarkDirty();
        FrameStepResult recovered = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.Equal(1, vp.RenderCount);
        Assert.Equal(64UL * 64 * 4, vpManager.GetStats().ResidentBytes);

        // 3. Growing layout past budget retains the valid 64x64 backing without crashing the host loop,
        //    AND still honors a simultaneous RequestRedraw() into the retained backing (no lost redraw!).
        int rendersBeforeOverBudgetResize = vp.RenderCount;
        vp.RequestRedraw();
        FrameStepResult growOverBudget = controller.HandleResize(ViewportMetrics.FromLogical(128f, 128f, 1f));
        Assert.Equal(FrameStepKind.FullRender, growOverBudget.Kind);
        Assert.Equal(64UL * 64 * 4, vpManager.GetStats().ResidentBytes);
        Assert.Equal(rendersBeforeOverBudgetResize + 1, vp.RenderCount);

        // 4. Shrinking back to the retained 64x64 size clears BudgetExceeded so subsequent redraws
        //    use the fast CachedViewportRedraw path instead of forcing FullRender!
        _ = controller.HandleResize(ViewportMetrics.FromLogical(64f, 64f, 1f));
        int fullBeforeShrinkBackRedraw = controller.FullRenderCount;
        vp.RequestRedraw();
        FrameStepResult cachedAfterShrinkBack = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedViewportRedraw, cachedAfterShrinkBack.Kind);
        Assert.Equal(fullBeforeShrinkBackRedraw, controller.FullRenderCount);
    }

    [Fact]
    public void BudgetExceeded_ThreeViewports_CascadingRetryFreesCapacityForEarlierSlotInSamePass()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        // Use a controlled strict-budget backend (rejecting any resize whose projected residency > budget)
        // to deterministically exercise Stage B's multi-pass cascading retry loop across 3 slots.
        var strictBackend = new StrictBudgetViewportBackend(64UL * 1024);
        using var vpManager = new GpuViewportManager(strictBackend);

        var vpA = new CountingClearViewport();
        var vpB = new CountingClearViewport();
        var vpC = new CountingClearViewport();
        var root = new ThreeResizableViewportsRoot(vpA, vpB, vpC, sizeA: 0f, sizeB: 64f, sizeC: 64f);
        var scene = new ComponentScene<ThreeResizableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128f, 128f, 1f));

        // Frame 1: A = 0x0, B = 64x64 (16 KiB), C = 64x64 (16 KiB) => 32 KiB resident.
        _ = controller.StepIfDirty();
        Assert.Equal(0, vpA.RenderCount);
        Assert.Equal(1, vpB.RenderCount);
        Assert.Equal(1, vpC.RenderCount);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Lower budget to 18 KiB (below current 32 KiB residency) and reset attempt counters.
        strictBackend.SetViewportBudget(18UL * 1024);
        strictBackend.ResetResizeAttemptCounts();

        // Frame 2 (single PrepareViewports pass):
        // - Stage A: A (0 -> 32x32, 4 KiB) fails (36 > 18); B (64 -> 32x32, 4 KiB) fails (20 > 18); C (64 -> 16x16, 1 KiB) succeeds (17 <= 18, frees 15 KiB).
        // - Stage B pass 1: A retries (4+16+1 = 21 > 18) still fails; B retries (0+4+1 = 5 <= 18) succeeds & frees 12 KiB!
        // - Stage B pass 2: A retries (4+4+1 = 9 <= 18) succeeds in the SAME frame!
        root.SetSizes(sizeA: 32f, sizeB: 32f, sizeC: 16f);
        _ = controller.StepIfDirty();

        // Verify all 3 stages executed the exact multi-pass attempt sequence (A: 3 attempts, B: 2 attempts, C: 1 attempt).
        Assert.Equal(3, strictBackend.GetResizeAttemptsForHandle(vpA.LastHandle));
        Assert.Equal(2, strictBackend.GetResizeAttemptsForHandle(vpB.LastHandle));
        Assert.Equal(1, strictBackend.GetResizeAttemptsForHandle(vpC.LastHandle));
        Assert.Equal(1, vpA.RenderCount);
        Assert.Equal(2, vpB.RenderCount);
        Assert.Equal(2, vpC.RenderCount);
        Assert.Equal((32UL * 32 * 4) + (32UL * 32 * 4) + (16UL * 16 * 4), vpManager.GetStats().ResidentBytes);
        Assert.Equal(32u, vpA.LastPhysicalWidth);
        Assert.Equal(32u, vpB.LastPhysicalWidth);
        Assert.Equal(16u, vpC.LastPhysicalWidth);
    }

    [Fact]
    public void BudgetExceeded_TwoShrinkingViewports_WhereNeitherIndividualShrinkFitsBudget_BothRecoverInSinglePass()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(128, 128);
        using var vpManager = new GpuViewportManager(headless);

        // Two 64x64 viewports consume 32 KiB total (16 KiB each).
        headless.SetViewportBudget(64UL * 1024);
        var vpA = new CountingClearViewport();
        var vpB = new CountingClearViewport();
        var root = new TwoRectViewportsRoot(vpA, vpB, 64f, 64f, 64f, 64f);
        var scene = new ComponentScene<TwoRectViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessSimpleRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128f, 128f, 1f));

        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Lower budget to 16 KiB and shrink both viewports to 32x64 (8 KiB each).
        // Neither individual shrink reaches 16 KiB alone (each projects 24 KiB > 16 KiB),
        // yet both must make monotonic progress and converge to 16 KiB total in one frame.
        headless.SetViewportBudget(16UL * 1024);
        root.SetRects(32f, 64f, 32f, 64f);
        _ = controller.StepIfDirty();

        Assert.Equal(16UL * 1024, vpManager.GetStats().ResidentBytes);
        Assert.Equal(32u, vpA.LastPhysicalWidth);
        Assert.Equal(32u, vpB.LastPhysicalWidth);
        Assert.Equal(2, vpA.RenderCount);
        Assert.Equal(2, vpB.RenderCount);
    }

    [Fact]
    public void ResizeAllocationFailure_InvalidatesManagedBacking_AndRecoversCleanlyOnCachedRedrawAndRetry()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(64UL * 1024);
        using var vpManager = new GpuViewportManager(backend);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: Initial 64x64 allocation succeeds cleanly.
        _ = controller.StepIfDirty();
        Assert.Equal(1, vp.RenderCount);
        Assert.Equal(64u, vp.LastPhysicalWidth);
        Assert.Equal(64UL * 64 * 4, vpManager.GetStats().ResidentBytes);

        // Frame 2: Simulate GPU OutOfMemory during destructive shrink to 32x32 (native drops old backing then throws).
        backend.ThrowOutOfMemoryOnNextResize = true;
        var ex = Assert.Throws<RaviaNativeException>(() =>
            controller.HandleResize(ViewportMetrics.FromLogical(32f, 32f, 1f)));
        Assert.Equal(RaviaStatus.OutOfMemory, ex.Status);
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);
        Assert.Equal(1, vp.RenderCount); // Must not render into an unbacked handle!

        // Frame 3: Subsequent redraw request must NOT run CachedViewportRedraw against an unbacked handle;
        // it must upgrade cleanly to FullRender, reallocate 32x32, and render!
        vp.RequestRedraw();
        FrameStepResult recovered = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.Equal(2, vp.RenderCount);
        Assert.Equal(32u, vp.LastPhysicalWidth);
        Assert.Equal(32UL * 32 * 4, vpManager.GetStats().ResidentBytes);

        // Frame 4: Non-destructive growth OOM (16 KiB -> 32 KiB under 64 KiB budget):
        // native discards surviving 16 KiB backing so native + managed accounting agree on 0 resident.
        _ = controller.HandleResize(ViewportMetrics.FromLogical(64f, 64f, 1f)); // 16 KiB
        Assert.Equal(16UL * 1024, vpManager.GetStats().ResidentBytes);

        backend.ThrowOutOfMemoryOnNextResize = true;
        var growthOom = Assert.Throws<RaviaNativeException>(() =>
            controller.HandleResize(ViewportMetrics.FromLogical(64f, 128f, 1f))); // 32 KiB
        Assert.Equal(RaviaStatus.OutOfMemory, growthOom.Status);
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);

        // Retry under a 24 KiB budget omits cleanly (32 KiB > 24 KiB), then raising budget to 32 KiB
        // allows RequestRedraw() -> CanFitDesiredResize (0 + 32 <= 32) to recover cleanly!
        backend.SetViewportBudget(24UL * 1024);
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);

        backend.SetViewportBudget(32UL * 1024);
        int rendersBeforeBudgetRaise = vp.RenderCount;
        vp.RequestRedraw();
        FrameStepResult recoveredAtExactBudget = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recoveredAtExactBudget.Kind);
        Assert.Equal(rendersBeforeBudgetRaise + 1, vp.RenderCount);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);
    }

    [Fact]
    public void ResizeFailure_RetainingCustomBackend_DiscardsHandleAndRecoversOnBudgetIncrease()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(64UL * 1024)
        {
            RetainBackingOnThrow = true,
        };
        using var vpManager = new GpuViewportManager(backend);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: Initial 64x64 (16 KiB) allocation succeeds.
        _ = controller.StepIfDirty();
        GpuViewportHandle firstHandle = vp.LastHandle;
        Assert.True(firstHandle.IsValid);
        Assert.Equal(16UL * 1024, vpManager.GetStats().ResidentBytes);
        Assert.Equal(0, backend.DestroyCount);

        // Frame 2: Resize to 64x128 (32 KiB) throws while the custom backend RETAINS its 16 KiB backing.
        // GpuViewportManager must explicitly destroy the failed handle so backend residency drops to 0.
        backend.ThrowOutOfMemoryOnNextResize = true;
        var ex = Assert.Throws<RaviaNativeException>(() =>
            controller.HandleResize(ViewportMetrics.FromLogical(64f, 128f, 1f)));
        Assert.Equal(RaviaStatus.OutOfMemory, ex.Status);
        Assert.Equal(1, backend.DestroyCount);
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);

        // Frame 3: Retry under a 24 KiB budget creates a fresh handle and omits cleanly (32 KiB > 24 KiB).
        backend.SetViewportBudget(24UL * 1024);
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);

        // Frame 4: Raise budget to exact 32 KiB and RequestRedraw() -> CanFitDesiredResize sees 0 + 32 <= 32,
        // upgrades to FullRender, and renders cleanly onto the fresh handle.
        backend.SetViewportBudget(32UL * 1024);
        int rendersBefore = vp.RenderCount;
        vp.RequestRedraw();
        FrameStepResult recovered = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.Equal(rendersBefore + 1, vp.RenderCount);
        Assert.NotEqual(firstHandle, vp.LastHandle);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Frame 5: If DestroyViewport throws during resize-failure teardown, the original OutOfMemory
        // exception propagates AND the manager retains handle ownership so a later frame retries cleanup
        // instead of leaking the retained 32 KiB backing under the exact 32 KiB budget.
        GpuViewportHandle secondHandle = vp.LastHandle;
        backend.ThrowOutOfMemoryOnNextResize = true;
        backend.ThrowOnNextDestroy = true;
        var ex2 = Assert.Throws<RaviaNativeException>(() =>
            controller.HandleResize(ViewportMetrics.FromLogical(128f, 64f, 1f)));
        Assert.Equal(RaviaStatus.OutOfMemory, ex2.Status);
        Assert.Equal(2, backend.DestroyCount);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes); // Old backing still retained!

        // Frame 6: Once DestroyViewport recovers, RequestRedraw() upgrades to FullRender, destroys
        // secondHandle to reclaim the 32 KiB budget, allocates a fresh handle for 128x64 (32 KiB), and renders.
        int rendersBeforeRetry = vp.RenderCount;
        vp.RequestRedraw();
        FrameStepResult retried = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, retried.Kind);
        Assert.Equal(3, backend.DestroyCount);
        Assert.Equal(rendersBeforeRetry + 1, vp.RenderCount);
        Assert.NotEqual(secondHandle, vp.LastHandle);
        Assert.Equal(128u, vp.LastPhysicalWidth);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);
        Assert.Equal(1u, vpManager.GetStats().AllocatedTextureCount);
    }

    [Fact]
    public void ResizeFailure_PendingCleanupPreservedWhenViewportUnmounts_AndReclaimsBudgetOnRecovery()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(32UL * 1024)
        {
            RetainBackingOnThrow = true,
        };
        using var vpManager = new GpuViewportManager(backend);

        var vp1 = new CountingClearViewport();
        var vp2 = new CountingClearViewport();
        var root = new ToggleableViewportsRoot(vp1, vp2) { ShowFirst = true, ShowSecond = false };
        var scene = new ComponentScene<ToggleableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: vp1 occupies the entire 32 KiB budget.
        _ = controller.StepIfDirty();
        Assert.Equal(1, vp1.RenderCount);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Frame 2: Resize OOM + DestroyViewport fault leaves vp1's handle pending cleanup on the manager.
        backend.ThrowOutOfMemoryOnNextResize = true;
        backend.ThrowOnNextDestroy = true;
        var oom = Assert.Throws<RaviaNativeException>(() =>
            controller.HandleResize(ViewportMetrics.FromLogical(128f, 64f, 1f)));
        Assert.Equal(RaviaStatus.OutOfMemory, oom.Status);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Frame 3: Unmount vp1 while destruction throws AGAIN during the unmount/prune frame.
        // Slot is removed (0 mounted viewports), yet the manager MUST still retain ownership of vp1's handle.
        root.SetVisibility(showFirst: false, showSecond: false);
        backend.ThrowOnNextDestroy = true;
        Assert.Throws<InvalidOperationException>(() => controller.StepIfDirty());
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Frame 4: Mount vp2 once backend destruction recovers. Pending cleanup frees vp1's 32 KiB first
        // so vp2 fits within the exact 32 KiB budget.
        root.SetVisibility(showFirst: false, showSecond: true);
        FrameStepResult mountVp2 = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, mountVp2.Kind);
        Assert.Equal(1, vp2.RenderCount);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);
        Assert.Equal(1u, vpManager.GetStats().AllocatedTextureCount);

        // Frame 5: Direct unmount of live vp2 fails during ReleaseSlotAt -> manager retains handle.
        root.SetVisibility(showFirst: false, showSecond: false);
        backend.ThrowOnNextDestroy = true;
        Assert.Throws<InvalidOperationException>(() => controller.StepIfDirty());
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Frame 6: With 0 active viewports mounted, the next frame still drains the pending handle to 0 bytes.
        controller.MarkDirty();
        _ = controller.StepIfDirty();
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);
        Assert.Equal(0u, vpManager.GetStats().AllocatedTextureCount);
    }

    [Fact]
    public void ResizeFailure_DestroyReleasesHandleBeforeThrowing_RecoversWithoutStuckRetryLoop()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(32UL * 1024)
        {
            RetainBackingOnThrow = true,
            ReleaseHandleBeforeThrowOnDestroy = true,
        };
        using var vpManager = new GpuViewportManager(backend);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Initial 64x128 (32 KiB) allocation.
        _ = controller.StepIfDirty();
        GpuViewportHandle firstHandle = vp.LastHandle;
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Frame 2: Resize OOM -> DestroyViewport RELEASES firstHandle (freeing 32 KiB) and THEN throws.
        // StrictBudgetViewportBackend rejects unknown handles in DestroyViewport unless TryDestroyViewport
        // recognizes the already-released handle (matching RaviaHeadlessRenderer / RaviaGpuSurface).
        backend.ThrowOutOfMemoryOnNextResize = true;
        backend.ThrowOnNextDestroy = true;
        var oom = Assert.Throws<RaviaNativeException>(() =>
            controller.HandleResize(ViewportMetrics.FromLogical(128f, 64f, 1f)));
        Assert.Equal(RaviaStatus.OutOfMemory, oom.Status);
        Assert.Equal(0UL, vpManager.GetStats().ResidentBytes);

        // Frame 3: Retry via TryDestroyViewport recognizes firstHandle is already destroyed, clears
        // the pending queue without looping or throwing, creates a fresh handle, and renders cleanly.
        int rendersBefore = vp.RenderCount;
        vp.RequestRedraw();
        FrameStepResult recovered = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.Equal(rendersBefore + 1, vp.RenderCount);
        Assert.NotEqual(firstHandle, vp.LastHandle);
        Assert.Equal(32UL * 1024, vpManager.GetStats().ResidentBytes);

        // Frame 4: Pending destroy queue is empty, so subsequent redraw uses fast CachedViewportRedraw.
        vp.RequestRedraw();
        FrameStepResult cached = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedViewportRedraw, cached.Kind);

        // Also verify built-in RaviaHeadlessRenderer.TryDestroyViewport treats an already-destroyed
        // handle (RaviaStatus.InvalidHandle) as cleanly destroyed (returns true without throwing).
        using var headless = new RaviaHeadlessRenderer(32, 32);
        GpuViewportHandle nativeHandle = headless.CreateViewport(GpuViewportOptions.Default);
        Assert.True(headless.TryDestroyViewport(nativeHandle));
        Assert.True(headless.TryDestroyViewport(nativeHandle));
    }

    [Fact]
    public void AttachViewportManager_DestroyFaultKeepsHostConsistent_AndRetryCompletesCleanly()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backendA = new StrictBudgetViewportBackend(64UL * 1024);
        var backendB = new StrictBudgetViewportBackend(64UL * 1024);
        using var managerA = new GpuViewportManager(backendA);
        using var managerB = new GpuViewportManager(backendB);

        var vpA = new CountingClearViewport();
        var vpB = new CountingClearViewport();
        var root = new TwoResizableViewportsRoot(vpA, vpB, sizeA: 64f, sizeB: 64f);
        var scene = new ComponentScene<TwoResizableViewportsRoot>(root);
        scene.AttachViewportManager(managerA);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128f, 128f, 1f));

        // Frame 1: Both viewports occupy 16 KiB each on backendA (32 KiB total).
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backendA.GetViewportStats().ResidentBytes);

        // Detaching managerA fails on the first slot's DestroyViewport.
        // Host and slot table must stay consistently bound to managerA so retrying does not return early.
        backendA.ThrowOnNextDestroy = true;
        Assert.Throws<InvalidOperationException>(() => scene.AttachViewportManager(managerB));
        Assert.Same(managerA, scene.Host.Viewports);
        Assert.Equal(16UL * 1024, backendA.GetViewportStats().ResidentBytes); // Second slot was destroyed cleanly; first is pending.
        Assert.Equal(0UL, backendB.GetViewportStats().ResidentBytes);

        // Retrying AttachViewportManager(managerB) now succeeds, drains managerA's pending handle,
        // switches cleanly to managerB, and renders both viewports onto backendB.
        scene.AttachViewportManager(managerB);
        Assert.Same(managerB, scene.Host.Viewports);
        Assert.Equal(0UL, backendA.GetViewportStats().ResidentBytes);

        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backendB.GetViewportStats().ResidentBytes);
        Assert.Equal(0, backendB.DestroyCount);
    }

    [Fact]
    public void RebindBackendAndDispose_PreserveFailedCleanupOwnershipOnOriginalBackend()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backendA = new StrictBudgetViewportBackend(64UL * 1024);
        var backendB = new StrictBudgetViewportBackend(64UL * 1024);
        var vpManager = new GpuViewportManager(backendA);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Allocate 32 KiB on backendA.
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backendA.GetViewportStats().ResidentBytes);

        // Handoff to backendB while backendA defers destruction: ownership of backendA's handle stays with backendA.
        backendA.DeferDestroy = true;
        vpManager.RebindBackend(backendB);
        Assert.Same(backendB, vpManager.Backend);
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.True(backendA.HasCleanupReadyCallback);
        Assert.Equal(32UL * 1024, backendA.GetViewportStats().ResidentBytes);

        // Render on backendB while backendA still defers destruction: RebindBackend already woke the loop
        // (no manual MarkDirty needed), and backendA's handle is never passed to backendB.
        Assert.True(controller.IsDirty);
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backendB.GetViewportStats().ResidentBytes);
        Assert.Equal(0, backendB.DestroyCount);

        // Once backendA becomes ready and signals its callback, the loop wakes and drains backendA's handle,
        // then detaches backendA's callback.
        backendA.DeferDestroy = false;
        backendA.SignalCleanupReady();
        Assert.True(controller.IsDirty);
        _ = controller.StepIfDirty();
        Assert.Equal(0UL, backendA.GetViewportStats().ResidentBytes);
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.False(backendA.HasCleanupReadyCallback);

        // Dispose surfaces cleanup failure without abandoning backendB's handle, and succeeds cleanly on retry.
        backendB.ThrowOnNextDestroy = true;
        Assert.Throws<InvalidOperationException>(() => vpManager.Dispose());
        Assert.Equal(32UL * 1024, backendB.GetViewportStats().ResidentBytes);
        Assert.True(vpManager.HasPendingHandleDestroys);

        vpManager.Dispose();
        Assert.Equal(0UL, backendB.GetViewportStats().ResidentBytes);
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.False(backendB.HasCleanupReadyCallback);
    }

    [Fact]
    public void IdleLastViewportUnmount_DeferredDestroy_ProgressesOnCleanupReadyWithoutIdleSpin()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(32UL * 1024);
        using var vpManager = new GpuViewportManager(backend);

        var vp1 = new CountingClearViewport();
        var vp2 = new CountingClearViewport();
        var root = new ToggleableViewportsRoot(vp1, vp2) { ShowFirst = true, ShowSecond = false };
        var scene = new ComponentScene<ToggleableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Mount sole viewport (32 KiB).
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.False(controller.IsDirty);

        // Frame 2: Unmount the last viewport while TryDestroyViewport returns false (deferred without throwing).
        // Frame completes normally with 0 active viewports and returns to idle (0% CPU, no spin).
        backend.DeferDestroy = true;
        root.SetVisibility(showFirst: false, showSecond: false);
        FrameStepResult unmountStep = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, unmountStep.Kind);
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.False(controller.IsDirty);

        // A readiness signal while still deferred retries once and immediately returns to idle (no spin).
        backend.SignalCleanupReady();
        Assert.True(controller.IsDirty);
        _ = controller.StepIfDirty();
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.False(controller.IsDirty);

        // When the backend becomes ready and invokes its callback (without manual controller.MarkDirty()),
        // the idle loop becomes dirty, drains the deferred handle, and returns cleanly to idle.
        backend.DeferDestroy = false;
        backend.SignalCleanupReady();
        Assert.True(controller.IsDirty);
        _ = controller.StepIfDirty();
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(0UL, backend.GetViewportStats().ResidentBytes);
        Assert.Equal(0u, backend.GetViewportStats().AllocatedTextureCount);
        Assert.False(controller.IsDirty);

        // Subsequent readiness signals with nothing pending do not dirty the loop.
        backend.SignalCleanupReady();
        Assert.False(controller.IsDirty);
    }

    [Fact]
    public void RebindBackend_OldBackendThrowingOrDisposed_NeverBlocksReplacementRendering()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backendA = new StrictBudgetViewportBackend(64UL * 1024);
        var backendB = new StrictBudgetViewportBackend(64UL * 1024);
        using var vpManager = new GpuViewportManager(backendA);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Allocate 32 KiB on backendA.
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backendA.GetViewportStats().ResidentBytes);

        // Rebind to backendB while backendA keeps throwing on DestroyViewport.
        // Handoff reports backendA's cleanup failure, switches to backendB, wakes the loop automatically,
        // and isolates backendA's continued failures so replacement rendering succeeds cleanly.
        backendA.AlwaysThrowOnDestroy = true;
        Assert.Throws<InvalidOperationException>(() => vpManager.RebindBackend(backendB));
        Assert.Same(backendB, vpManager.Backend);
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.True(controller.IsDirty);

        FrameStepResult stepOnB = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepOnB.Kind);
        Assert.Equal(2, vp.RenderCount);
        Assert.Equal(32UL * 1024, backendB.GetViewportStats().ResidentBytes);
        Assert.True(vpManager.HasPendingHandleDestroys); // Ownership still retained with backendA.
        Assert.Throws<InvalidOperationException>(() => vpManager.TryFlushPendingDestroys());

        // When backendA is disposed (e.g., Android old surface disposed), ObjectDisposedException alone
        // does not silently discard ownership: replacement rendering stays isolated while TryFlushPendingDestroys
        // surfaces the error until NotifyBackendDisposed explicitly confirms release.
        backendA.MarkDisposed();
        vp.RequestRedraw();
        _ = controller.StepIfDirty();
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Throws<ObjectDisposedException>(() => vpManager.TryFlushPendingDestroys());

        vpManager.NotifyBackendDisposed(backendA);
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(0, backendA.SubscriberCount);

        // Android OnSurfaceDestroyed sequence: RebindBackend(null) reports fault, unbinds, then Dispose + NotifyBackendDisposed.
        backendB.AlwaysThrowOnDestroy = true;
        Assert.Throws<InvalidOperationException>(() => vpManager.RebindBackend(null));
        Assert.Null(vpManager.Backend);
        Assert.True(vpManager.HasPendingHandleDestroys);
        backendB.MarkDisposed();
        vpManager.NotifyBackendDisposed(backendB);
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(0, backendB.SubscriberCount);
    }

    [Fact]
    public void DestroyThrowingInternalObjectDisposed_RetainsOwnershipAndRecoversOnRetry()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(32UL * 1024)
        {
            RetainBackingOnThrow = true,
        };
        using var vpManager = new GpuViewportManager(backend);

        var vp1 = new CountingClearViewport();
        var vp2 = new CountingClearViewport();
        var root = new ToggleableViewportsRoot(vp1, vp2) { ShowFirst = true, ShowSecond = false };
        var scene = new ComponentScene<ToggleableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: vp1 occupies the full 32 KiB budget.
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // Unmount throws ObjectDisposedException from an internal dependency while the backend and
        // its 32 KiB backing remain alive: manager must NOT discard handle ownership.
        backend.ThrowObjectDisposedOnNextDestroy = true;
        root.SetVisibility(showFirst: false, showSecond: false);
        Assert.Throws<ObjectDisposedException>(() => controller.StepIfDirty());
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // A second ObjectDisposedException during DrainPendingDestroys also preserves ownership and surfaces.
        backend.ThrowObjectDisposedOnNextDestroy = true;
        Assert.Throws<ObjectDisposedException>(() => vpManager.TryFlushPendingDestroys());
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // Once the internal dependency recovers, retrying destroys the handle and frees all 32 KiB.
        Assert.True(vpManager.TryFlushPendingDestroys());
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(0UL, backend.GetViewportStats().ResidentBytes);
    }

    [Fact]
    public void DeferredDestroy_DefaultNoOpSubscriptionBackend_SurfacesErrorInsteadOfIdleLeak_AndRecoversOnFlush()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new DefaultSubscriptionDeferringBackend(32UL * 1024);
        using var vpManager = new GpuViewportManager(backend);

        var vp1 = new CountingClearViewport();
        var vp2 = new CountingClearViewport();
        var root = new ToggleableViewportsRoot(vp1, vp2) { ShowFirst = true, ShowSecond = false };
        var scene = new ComponentScene<ToggleableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Mount sole viewport (32 KiB).
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // Unmounting while TryDestroyViewport returns false on a backend using the default no-op
        // SubscribeCleanupReady (returning false) must surface an InvalidOperationException instead of
        // silently going idle with a leaked backing, while preserving handle ownership for retry.
        backend.DeferDestroy = true;
        root.SetVisibility(showFirst: false, showSecond: false);
        Assert.Throws<InvalidOperationException>(() => controller.StepIfDirty());
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // Explicit flush while still deferred also surfaces the contract error and keeps ownership.
        Assert.Throws<InvalidOperationException>(() => vpManager.TryFlushPendingDestroys());
        Assert.True(vpManager.HasPendingHandleDestroys);

        // Once the backend allows destruction, explicit flush reclaims the 32 KiB backing cleanly.
        backend.DeferDestroy = false;
        Assert.True(vpManager.TryFlushPendingDestroys());
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(0UL, backend.GetViewportStats().ResidentBytes);
    }

    [Fact]
    public void SuspendSurface_WhileBackendRemainsAlive_PreservesPendingAndActiveCleanupOwnership()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(32UL * 1024)
        {
            RetainBackingOnThrow = true,
        };
        using var vpManager = new GpuViewportManager(backend);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Initial 32 KiB backing fills the entire budget.
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // Frame 2: Resize OOM + DestroyViewport throw leaves handle pending cleanup while 32 KiB stays resident.
        backend.ThrowOutOfMemoryOnNextResize = true;
        backend.ThrowOnNextDestroy = true;
        Assert.Throws<RaviaNativeException>(() =>
            controller.HandleResize(ViewportMetrics.FromLogical(128f, 64f, 1f)));
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // SuspendSurface() invokes NotifyDeviceLost() while the backend is still alive:
        // pending handle ownership must NOT be forgotten.
        controller.SuspendSurface();
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // ResumeSurface() + StepIfDirty() drains the retained handle first and reallocates cleanly under exact 32 KiB budget.
        controller.ResumeSurface(renderer);
        FrameStepResult resumed = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, resumed.Kind);
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.Equal(1u, backend.GetViewportStats().AllocatedTextureCount);

        // Suspending again while an active handle is still bound (without detaching backend) also
        // preserves ownership so resuming does not leak the pre-suspend backing.
        controller.SuspendSurface();
        Assert.True(vpManager.HasPendingHandleDestroys);
        controller.ResumeSurface(renderer);
        _ = controller.StepIfDirty();
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.Equal(1u, backend.GetViewportStats().AllocatedTextureCount);
    }

    [Fact]
    public void RebindBackend_DefaultNoOpSubscriptionBackendDeferring_SurfacesContractErrorAndRetriesCleanly()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var oldBackend = new DefaultSubscriptionDeferringBackend(32UL * 1024);
        var newBackend = new StrictBudgetViewportBackend(32UL * 1024);
        using var vpManager = new GpuViewportManager(oldBackend);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Allocate 32 KiB on oldBackend (which inherits default no-op SubscribeCleanupReady).
        _ = controller.StepIfDirty();
        Assert.Equal(32UL * 1024, oldBackend.GetViewportStats().ResidentBytes);

        // RebindBackend reports the unsupported-deferral contract error while completing the handoff
        // to newBackend and waking the idle loop so replacement rendering proceeds isolated.
        oldBackend.DeferDestroy = true;
        Assert.Throws<InvalidOperationException>(() => vpManager.RebindBackend(newBackend));
        Assert.Same(newBackend, vpManager.Backend);
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.True(controller.IsDirty);
        Assert.Equal(32UL * 1024, oldBackend.GetViewportStats().ResidentBytes);

        // Replacement renders automatically without manual MarkDirty(), isolated from oldBackend.
        FrameStepResult stepOnNew = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepOnNew.Kind);
        Assert.Equal(32UL * 1024, newBackend.GetViewportStats().ResidentBytes);
        Assert.True(vpManager.HasPendingHandleDestroys);

        // Once oldBackend allows destruction, TryFlushPendingDestroys drains oldBackend to 0 bytes.
        oldBackend.DeferDestroy = false;
        Assert.True(vpManager.TryFlushPendingDestroys());
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(0UL, oldBackend.GetViewportStats().ResidentBytes);
    }

    [Fact]
    public void NotifyDeviceLost_OnIdleHost_WakesLoopAndRecreatesViewportWithoutManualMarkDirty()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(32UL * 1024);
        using var vpManager = new GpuViewportManager(backend);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: Mount and render initial 32 KiB backing; loop returns to idle.
        _ = controller.StepIfDirty();
        GpuViewportHandle firstHandle = vp.LastHandle;
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.False(controller.IsDirty);

        // NotifyDeviceLost() while idle must wake the demand-driven loop without manual MarkDirty().
        vpManager.NotifyDeviceLost();
        Assert.True(controller.IsDirty);

        FrameStepResult recovered = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.NotEqual(firstHandle, vp.LastHandle);
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.Equal(1u, backend.GetViewportStats().AllocatedTextureCount);
        Assert.False(controller.IsDirty);
    }

    [Fact]
    public void TryFlushPendingDestroys_AfterReadinessSignal_PreservesRedrawForBudgetExceededSibling()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(32UL * 1024);
        using var vpManager = new GpuViewportManager(backend);

        var vp1 = new CountingClearViewport();
        var vp2 = new CountingClearViewport();
        var root = new ToggleableViewportsRoot(vp1, vp2) { ShowFirst = true, ShowSecond = false };
        var scene = new ComponentScene<ToggleableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: vp1 occupies the entire 32 KiB budget.
        _ = controller.StepIfDirty();
        Assert.Equal(1, vp1.RenderCount);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);

        // Frame 2: Unmount vp1 while deferred and mount vp2 in the same frame; vp2 is BudgetExceeded and omitted.
        backend.DeferDestroy = true;
        root.SetVisibility(showFirst: false, showSecond: true);
        _ = controller.StepIfDirty();
        Assert.Equal(0, vp2.RenderCount);
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.False(controller.IsDirty);

        // Backend becomes ready and signals readiness (dirtying the loop), then caller flushes synchronously
        // BEFORE the scheduled frame runs: freeing vp1's 32 KiB must preserve a redraw for omitted vp2.
        backend.DeferDestroy = false;
        backend.SignalCleanupReady();
        Assert.True(controller.IsDirty);
        Assert.True(vpManager.TryFlushPendingDestroys());
        Assert.Equal(0UL, backend.GetViewportStats().ResidentBytes);
        Assert.True(controller.IsDirty);

        // Next frame runs without manual MarkDirty() and allocates/renders vp2 cleanly.
        FrameStepResult step = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, step.Kind);
        Assert.Equal(1, vp2.RenderCount);
        Assert.Equal(32UL * 1024, backend.GetViewportStats().ResidentBytes);
        Assert.Equal(1u, backend.GetViewportStats().AllocatedTextureCount);
        Assert.False(controller.IsDirty);
    }

    [Fact]
    public void SharedBackend_ManagerAFlushesDeferredHandle_WakesBudgetExceededManagerBWithoutManualInvalidation()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var sharedBackend = new StrictBudgetViewportBackend(32UL * 1024);
        using var managerA = new GpuViewportManager(sharedBackend);
        using var managerB = new GpuViewportManager(sharedBackend);

        var vpA = new CountingClearViewport();
        var vpASpare = new CountingClearViewport();
        var rootA = new ToggleableViewportsRoot(vpA, vpASpare) { ShowFirst = true, ShowSecond = false };
        var sceneA = new ComponentScene<ToggleableViewportsRoot>(rootA);
        sceneA.AttachViewportManager(managerA);
        var controllerA = new FrameLoopController(sceneA, arenaA, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 128f, 1f));

        var vpB = new CountingClearViewport();
        var rootB = new SingleViewportTestRoot(vpB);
        var sceneB = new ComponentScene<SingleViewportTestRoot>(rootB);
        sceneB.AttachViewportManager(managerB);
        var controllerB = new FrameLoopController(sceneB, arenaB, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Frame 1: managerA takes the entire 32 KiB budget; managerB's 32 KiB viewport is BudgetExceeded and idle.
        _ = controllerA.StepIfDirty();
        Assert.Equal(1, vpA.RenderCount);
        Assert.Equal(32UL * 1024, sharedBackend.GetViewportStats().ResidentBytes);

        _ = controllerB.StepIfDirty();
        Assert.Equal(0, vpB.RenderCount);
        Assert.False(controllerB.IsDirty);

        // ManagerA unmounts vpA while destruction is deferred; managerB has no pending destroys of its own.
        sharedBackend.DeferDestroy = true;
        rootA.SetVisibility(showFirst: false, showSecond: false);
        _ = controllerA.StepIfDirty();
        Assert.True(managerA.HasPendingHandleDestroys);
        Assert.False(managerB.HasPendingHandleDestroys);
        Assert.False(controllerB.IsDirty);

        // Readiness signal wakes managerA, while managerB ignores it (no pending destroys on managerB).
        sharedBackend.DeferDestroy = false;
        sharedBackend.SignalCleanupReady();
        Assert.True(controllerA.IsDirty);
        Assert.False(controllerB.IsDirty);

        // ManagerA flushes its deferred handle -> capacity release propagates to managerB and wakes controllerB!
        Assert.True(managerA.TryFlushPendingDestroys());
        Assert.Equal(0UL, sharedBackend.GetViewportStats().ResidentBytes);
        Assert.True(controllerB.IsDirty);

        // ManagerB recovers without any manual MarkDirty() or unrelated invalidation and returns to idle.
        FrameStepResult stepB = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepB.Kind);
        Assert.Equal(1, vpB.RenderCount);
        Assert.Equal(32UL * 1024, sharedBackend.GetViewportStats().ResidentBytes);
        Assert.Equal(1u, sharedBackend.GetViewportStats().AllocatedTextureCount);
        Assert.False(controllerB.IsDirty);
    }

    [Fact]
    public void SharedBackend_PurgeTextures_InvalidatesAndRecoversPeerViewportWithoutInvalidArgument()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var managerA = new GpuViewportManager(headless);
        using var managerB = new GpuViewportManager(headless);

        var vpA = new CountingClearViewport();
        var rootA = new SingleViewportTestRoot(vpA);
        var sceneA = new ComponentScene<SingleViewportTestRoot>(rootA);
        sceneA.AttachViewportManager(managerA);
        byte[] pixelsA = new byte[headless.RequiredBufferLength];
        var controllerA = new FrameLoopController(sceneA, arenaA, new HeadlessSimpleRenderer(gpuCtx, headless, pixelsA), ViewportMetrics.FromLogical(64f, 64f, 1f));

        var vpB = new CountingClearViewport();
        var rootB = new SingleViewportTestRoot(vpB);
        var sceneB = new ComponentScene<SingleViewportTestRoot>(rootB);
        sceneB.AttachViewportManager(managerB);
        byte[] pixelsB = new byte[headless.RequiredBufferLength];
        var controllerB = new FrameLoopController(sceneB, arenaB, new HeadlessSimpleRenderer(gpuCtx, headless, pixelsB), ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: Both managers allocate and render active textures on the shared native backend.
        _ = controllerA.StepIfDirty();
        _ = controllerB.StepIfDirty();
        Assert.Equal(1, vpA.RenderCount);
        Assert.Equal(1, vpB.RenderCount);
        Assert.Equal(2u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.False(controllerB.IsDirty);

        // ManagerA triggers a backend-wide purge: backend purges BOTH textures, and managerB MUST be
        // invalidated + woken so its next render reallocates instead of throwing InvalidArgument!
        managerA.PurgeTextures(aggressive: true);
        Assert.Equal(0u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.True(controllerB.IsDirty);

        // Stepping managerB upgrades cleanly to FullRender, reallocates vpB, and succeeds without InvalidArgument.
        FrameStepResult stepB = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepB.Kind);
        Assert.Equal(2, vpB.RenderCount);
        Assert.Equal(1u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.False(controllerB.IsDirty);
    }

    [Fact]
    public void SharedBackend_ThreeManagers_CapacityReleaseNotificationAllocatesZeroBytes()
    {
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        using var arena3 = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var sharedBackend = new StrictBudgetViewportBackend(64UL * 1024);
        using var manager1 = new GpuViewportManager(sharedBackend);
        using var manager2 = new GpuViewportManager(sharedBackend);
        using var manager3 = new GpuViewportManager(sharedBackend);

        var vp1A = new CountingClearViewport();
        var vp1B = new CountingClearViewport();
        var root1 = new TwoResizableViewportsRoot(vp1A, vp1B, sizeA: 64f, sizeB: 0f);
        var scene1 = new ComponentScene<TwoResizableViewportsRoot>(root1);
        scene1.AttachViewportManager(manager1);
        var controller1 = new FrameLoopController(scene1, arena1, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(128f, 128f, 1f));

        var vp2 = new CountingClearViewport();
        var scene2 = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vp2));
        scene2.AttachViewportManager(manager2);
        var controller2 = new FrameLoopController(scene2, arena2, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(32f, 32f, 1f));

        var vp3 = new CountingClearViewport();
        var scene3 = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vp3));
        scene3.AttachViewportManager(manager3);
        var controller3 = new FrameLoopController(scene3, arena3, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(32f, 32f, 1f));

        // Warm up all three managers and one shrink/grow cycle so JIT + lazy tables are primed.
        _ = controller1.StepIfDirty();
        _ = controller2.StepIfDirty();
        _ = controller3.StepIfDirty();
        root1.SetSizes(sizeA: 32f, sizeB: 0f);
        _ = controller1.StepIfDirty();
        root1.SetSizes(sizeA: 64f, sizeB: 0f);
        _ = controller1.StepIfDirty();

        // Measure shrinking on manager1 (notifying both manager2 and manager3): must allocate 0 bytes on GC heap!
        root1.SetSizes(sizeA: 32f, sizeB: 0f);
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        _ = controller1.StepIfDirty();
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocBefore;
        Assert.Equal(0L, allocDelta);
    }

    [Fact]
    public void SharedBackend_CapacityFreedAfterResizeDeniedBeforeBudgetExceededSet_StillWakesPeer()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var sharedBackend = new StrictBudgetViewportBackend(32UL * 1024);
        using var managerA = new GpuViewportManager(sharedBackend);
        using var managerB = new GpuViewportManager(sharedBackend);

        var vpA = new CountingClearViewport();
        var vpASpare = new CountingClearViewport();
        var rootA = new ToggleableViewportsRoot(vpA, vpASpare) { ShowFirst = true, ShowSecond = false };
        var sceneA = new ComponentScene<ToggleableViewportsRoot>(rootA);
        sceneA.AttachViewportManager(managerA);
        var controllerA = new FrameLoopController(sceneA, arenaA, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 64f, 1f));

        var vpB = new CountingClearViewport();
        var rootB = new SingleViewportTestRoot(vpB);
        var sceneB = new ComponentScene<SingleViewportTestRoot>(rootB);
        sceneB.AttachViewportManager(managerB);
        var controllerB = new FrameLoopController(sceneB, arenaB, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: managerA holds 16 KiB and managerB holds a valid retained 16 KiB backing (32 KiB total).
        _ = controllerA.StepIfDirty();
        _ = controllerB.StepIfDirty();
        Assert.Equal(32UL * 1024, sharedBackend.GetViewportStats().ResidentBytes);

        // Interleaving: managerB attempts to grow from 16 KiB -> 32 KiB; RIGHT AFTER TryResizeViewport
        // decides to return false (and BEFORE managerB sets slot.BudgetExceeded = true!), managerA
        // unmounts vpA and frees its 16 KiB backing, firing OnSharedBackendCapacityFreed on managerB.
        sharedBackend.OnBeforeReturnFalseFromTryResize = () =>
        {
            rootA.SetVisibility(showFirst: false, showSecond: false);
            _ = controllerA.StepIfDirty();
        };

        _ = controllerB.HandleResize(ViewportMetrics.FromLogical(64f, 128f, 1f));

        // Generation recheck at the end of managerB's PrepareViewports must preserve the capacity retry!
        Assert.Equal(16UL * 1024, sharedBackend.GetViewportStats().ResidentBytes); // Only vpB's retained 16 KiB remains.
        Assert.True(managerB.HasPendingSharedCapacityRetry);
        Assert.True(controllerB.IsDirty);

        // Next step on managerB upgrades cleanly to FullRender and grows vpB to 32 KiB without manual MarkDirty().
        FrameStepResult recovered = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.Equal(64u, vpB.LastPhysicalWidth);
        Assert.Equal(32UL * 1024, sharedBackend.GetViewportStats().ResidentBytes);
        Assert.False(controllerB.IsDirty);
    }

    [Fact]
    public void SharedBackend_AbandonedManagerWithoutDispose_IsCollectibleWhileBackendAlive()
    {
        // Use StrictBudgetViewportBackend, which stores the supplied Action callback in a list,
        // proving neither the peer registry nor the stored cleanup callback retains an abandoned manager.
        var sharedBackend = new StrictBudgetViewportBackend(32UL * 1024);
        WeakReference<GpuViewportManager> weakManager = CreateAbandonedManagerForBackend(sharedBackend);
        Assert.Equal(1, sharedBackend.SubscriberCount);

        for (int i = 0; i < 4 && IsWeakTargetAlive(weakManager); i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        Assert.False(IsWeakTargetAlive(weakManager));
        // Invoking the stale stored callback after collection must be a safe no-op.
        sharedBackend.SignalCleanupReady();
        GC.KeepAlive(sharedBackend);
    }

    [Fact]
    public void SharedBackend_GcInterleavingDuringPeerAddRemove_SnapshotsRemainNullFree()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var sharedBackend = new StrictBudgetViewportBackend(32UL * 1024);
        using var managerA = new GpuViewportManager(sharedBackend);
        using var managerB = new GpuViewportManager(sharedBackend);

        // Register several abandoned managers that will be collected around Add/Remove transitions.
        WeakReference<GpuViewportManager> weak1 = CreateAbandonedManagerForBackend(sharedBackend);
        WeakReference<GpuViewportManager> weak2 = CreateAbandonedManagerForBackend(sharedBackend);
        WeakReference<GpuViewportManager> weak3 = CreateAbandonedManagerForBackend(sharedBackend);

        for (int i = 0; i < 4 && (IsWeakTargetAlive(weak1) || IsWeakTargetAlive(weak2) || IsWeakTargetAlive(weak3)); i++)
        {
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }

        // Trigger Add and Remove compaction with dead weak entries present, then fire notifications.
        using (var managerC = new GpuViewportManager(sharedBackend))
        {
            var vpA = new CountingClearViewport();
            var vpASpare = new CountingClearViewport();
            var rootA = new ToggleableViewportsRoot(vpA, vpASpare) { ShowFirst = true, ShowSecond = false };
            var sceneA = new ComponentScene<ToggleableViewportsRoot>(rootA);
            sceneA.AttachViewportManager(managerA);
            var controllerA = new FrameLoopController(sceneA, arenaA, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 128f, 1f));

            var vpB = new CountingClearViewport();
            var sceneB = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpB));
            sceneB.AttachViewportManager(managerB);
            var controllerB = new FrameLoopController(sceneB, arenaB, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 128f, 1f));

            _ = controllerA.StepIfDirty();
            _ = controllerB.StepIfDirty();
            Assert.Equal(0, vpB.RenderCount);

            // Unmounting vpA notifies peers over the compacted snapshot (must not throw NullReferenceException).
            rootA.SetVisibility(showFirst: false, showSecond: false);
            _ = controllerA.StepIfDirty();
            Assert.True(controllerB.IsDirty);
            _ = controllerB.StepIfDirty();
            Assert.Equal(1, vpB.RenderCount);
        }

        // Disposing managerC compacted again; purging notifies remaining peers cleanly with zero null dereference.
        managerA.PurgeTextures(aggressive: false);
        Assert.True(managerB.HasPendingRedraws);
    }

    [Fact]
    public void SharedBackend_MidFramePurgeDuringPeerRender_AvoidsInvalidArgumentAndRecoversCleanly()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var managerA = new GpuViewportManager(headless);
        using var managerB = new GpuViewportManager(headless);

        var vpA = new CountingClearViewport();
        var sceneA = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpA));
        sceneA.AttachViewportManager(managerA);
        byte[] pixelsA = new byte[headless.RequiredBufferLength];
        var controllerA = new FrameLoopController(sceneA, arenaA, new HeadlessSimpleRenderer(gpuCtx, headless, pixelsA), ViewportMetrics.FromLogical(64f, 64f, 1f));

        var vpB = new CountingClearViewport();
        var sceneB = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpB));
        sceneB.AttachViewportManager(managerB);
        byte[] pixelsB = new byte[headless.RequiredBufferLength];
        var controllerB = new FrameLoopController(sceneB, arenaB, new HeadlessSimpleRenderer(gpuCtx, headless, pixelsB), ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: Both viewports allocate and render cleanly on the shared native backend.
        _ = controllerA.StepIfDirty();
        _ = controllerB.StepIfDirty();
        Assert.Equal(2u, headless.GetViewportStats().AllocatedTextureCount);

        // Case 1 (CachedViewportRedraw path): managerA purges AFTER managerB consumed _pendingSharedPurgeFlag
        // and BEFORE managerB calls ExecuteViewportPass! Must NOT throw InvalidArgument; upgrades and recovers!
        int purgeHooksFired = 0;
        vpB.BeforeClear = () =>
        {
            vpB.BeforeClear = null;
            purgeHooksFired++;
            managerA.PurgeTextures(aggressive: true);
        };
        vpB.RequestRedraw();
        FrameStepResult cachedRecovered = controllerB.StepIfDirty();
        Assert.Equal(1, purgeHooksFired);
        Assert.Equal(FrameStepKind.FullRender, cachedRecovered.Kind);
        Assert.Equal(1u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.False(controllerB.IsDirty);

        // Case 2 (Full PrepareViewports path): managerA purges during managerB's Stage C Render() before submission!
        // Must NOT throw InvalidArgument; skips purged submission and schedules next-frame reallocation!
        vpB.BeforeClear = () =>
        {
            vpB.BeforeClear = null;
            purgeHooksFired++;
            managerA.PurgeTextures(aggressive: true);
        };
        _ = controllerB.HandleResize(ViewportMetrics.FromLogical(48f, 48f, 1f));
        Assert.Equal(2, purgeHooksFired);
        Assert.True(controllerB.IsDirty);

        FrameStepResult reallocated = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, reallocated.Kind);
        Assert.Equal(1u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.False(controllerB.IsDirty);
    }

    [Fact]
    public void SharedBackend_MidFramePurgeWithNoPassWork_RemainsDirtyAndReallocatesNextFrame()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var managerA = new GpuViewportManager(headless);
        using var managerB = new GpuViewportManager(headless);

        var vpA = new CountingClearViewport();
        var sceneA = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpA));
        sceneA.AttachViewportManager(managerA);
        byte[] pixelsA = new byte[headless.RequiredBufferLength];
        var controllerA = new FrameLoopController(sceneA, arenaA, new HeadlessSimpleRenderer(gpuCtx, headless, pixelsA), ViewportMetrics.FromLogical(64f, 64f, 1f));

        var vpB = new CountingClearViewport();
        var sceneB = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpB));
        sceneB.AttachViewportManager(managerB);
        byte[] pixelsB = new byte[headless.RequiredBufferLength];
        var controllerB = new FrameLoopController(sceneB, arenaB, new HeadlessSimpleRenderer(gpuCtx, headless, pixelsB), ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: Both managers allocate and render active textures.
        _ = controllerA.StepIfDirty();
        _ = controllerB.StepIfDirty();
        Assert.Equal(2u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.False(controllerB.IsDirty);

        // Frame 2: managerA purges mid-frame while vpB.Render records NO pass work (EmitClear = false).
        // Even with no pass submitted, the unprocessed shared purge must keep controllerB dirty.
        int purgeHooksFired = 0;
        vpB.EmitClear = false;
        vpB.BeforeClear = () =>
        {
            vpB.BeforeClear = null;
            purgeHooksFired++;
            managerA.PurgeTextures(aggressive: true);
        };
        _ = controllerB.HandleResize(ViewportMetrics.FromLogical(48f, 48f, 1f));
        Assert.Equal(1, purgeHooksFired);
        Assert.Equal(0u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.True(managerB.HasPendingSharedPurge);
        Assert.True(controllerB.IsDirty);

        // Frame 3: Without manual MarkDirty(), stepping managerB consumes the purge, reallocates, and renders cleanly.
        vpB.EmitClear = true;
        FrameStepResult recovered = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, recovered.Kind);
        Assert.False(managerB.HasPendingSharedPurge);
        Assert.Equal(1u, headless.GetViewportStats().AllocatedTextureCount);
        Assert.False(controllerB.IsDirty);
    }

    [Fact]
    public void SharedBackend_ConcurrentPurgeAndResizeAcrossThreads_AreStrictlySerializedWithZeroOverlap()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtxA = new RaviaGpuContext();
        using var gpuCtxB = new RaviaGpuContext();
        using var resizeEntered = new ManualResetEventSlim(false);
        var sharedBackend = new ConcurrencyTrackingViewportBackend(64UL * 1024, resizeEntered);
        using var managerA = new GpuViewportManager(sharedBackend);
        using var managerB = new GpuViewportManager(sharedBackend);

        var vpA = new CountingClearViewport();
        var rootA = new SingleViewportTestRoot(vpA);
        var sceneA = new ComponentScene<SingleViewportTestRoot>(rootA);
        sceneA.AttachViewportManager(managerA);
        var controllerA = new FrameLoopController(sceneA, arenaA, new LayoutOnlyRenderer(gpuCtxA), ViewportMetrics.FromLogical(64f, 64f, 1f));

        var vpB = new CountingClearViewport();
        var rootB = new SingleViewportTestRoot(vpB);
        var sceneB = new ComponentScene<SingleViewportTestRoot>(rootB);
        sceneB.AttachViewportManager(managerB);
        var controllerB = new FrameLoopController(sceneB, arenaB, new LayoutOnlyRenderer(gpuCtxB), ViewportMetrics.FromLogical(64f, 64f, 1f));

        _ = controllerA.StepIfDirty();
        _ = controllerB.StepIfDirty();

        Exception? workerError = null;
        var purgeThread = new Thread(() =>
        {
            try
            {
                // Deterministically attempt PurgeTextures right when thread A enters TryResizeViewport.
                Assert.True(resizeEntered.Wait(TimeSpan.FromSeconds(5)));
                for (int i = 0; i < 20; i++)
                {
                    managerB.PurgeTextures(aggressive: (i & 1) == 0);
                    _ = controllerB.HandleResize(ViewportMetrics.FromLogical(i % 2 == 0 ? 48f : 64f, 64f, 1f));
                }
            }
            catch (Exception ex)
            {
                workerError = ex;
            }
        });
        purgeThread.Start();

        sharedBackend.SignalAndDelayOnNextResize = true;
        for (int i = 0; i < 20; i++)
        {
            _ = controllerA.HandleResize(ViewportMetrics.FromLogical(i % 2 == 0 ? 48f : 64f, 64f, 1f));
        }

        Assert.True(purgeThread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(workerError);
        Assert.Equal(0, sharedBackend.OverlapViolations);
        Assert.True(sharedBackend.ResizeCount >= 20);
        Assert.True(sharedBackend.PurgeCount >= 20);
    }

    [Fact]
    public void SharedBackend_NativeHeadless_ConcurrentRenderFrameAndCachedRedrawAgainstPurgeAndResize()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtxA = new RaviaGpuContext();
        using var gpuCtxB = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var managerA = new GpuViewportManager(headless);
        using var managerB = new GpuViewportManager(headless);

        var vpA = new CountingClearViewport();
        var sceneA = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpA));
        sceneA.AttachViewportManager(managerA);
        byte[] pixelsA = new byte[headless.RequiredBufferLength];
        var controllerA = new FrameLoopController(sceneA, arenaA, new HeadlessSimpleRenderer(gpuCtxA, headless, pixelsA), ViewportMetrics.FromLogical(64f, 64f, 1f));

        var vpB = new CountingClearViewport();
        var sceneB = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpB));
        sceneB.AttachViewportManager(managerB);
        byte[] pixelsB = new byte[headless.RequiredBufferLength];
        var controllerB = new FrameLoopController(sceneB, arenaB, new HeadlessSimpleRenderer(gpuCtxB, headless, pixelsB), ViewportMetrics.FromLogical(64f, 64f, 1f));

        _ = controllerA.StepIfDirty();
        _ = controllerB.StepIfDirty();

        using var startBarrier = new Barrier(2);
        Exception? workerError = null;
        var peerThread = new Thread(() =>
        {
            try
            {
                startBarrier.SignalAndWait(TimeSpan.FromSeconds(5));
                for (int i = 0; i < 15; i++)
                {
                    managerB.PurgeTextures(aggressive: (i & 1) == 0);
                    _ = controllerB.HandleResize(ViewportMetrics.FromLogical(i % 2 == 0 ? 48f : 64f, 64f, 1f));
                }
            }
            catch (Exception ex)
            {
                workerError = ex;
            }
        });
        peerThread.Start();

        startBarrier.SignalAndWait(TimeSpan.FromSeconds(5));
        for (int i = 0; i < 15; i++)
        {
            // Exercise both full RenderFrame and cached TrySetThemeAndRedraw against concurrent Purge/Resize!
            if ((i & 1) == 0)
            {
                _ = controllerA.HandleResize(ViewportMetrics.FromLogical(i % 4 == 0 ? 48f : 64f, 64f, 1f));
            }
            else
            {
                vpA.RequestRedraw();
                _ = controllerA.StepIfDirty();
            }
        }

        Assert.True(peerThread.Join(TimeSpan.FromSeconds(20)));
        Assert.Null(workerError);

        // Drain any remaining dirty state on both controllers and verify clean post-concurrency rendering.
        while (controllerA.IsDirty)
        {
            _ = controllerA.StepIfDirty();
        }

        while (controllerB.IsDirty)
        {
            _ = controllerB.StepIfDirty();
        }

        Assert.Equal(2u, headless.GetViewportStats().AllocatedTextureCount);
    }

    [Fact]
    public void SharedBackend_VisuallyDistinctScenes_ViewportAndThemeRedrawsPreserveHostOwnership()
    {
        using var arenaA = new FrameArena();
        using var arenaB = new FrameArena();
        using var gpuCtxA = new RaviaGpuContext();
        using var gpuCtxB = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var vpManagerA = new GpuViewportManager(headless);
        using var vpManagerB = new GpuViewportManager(headless);

        var vpA = new CountingClearViewport { ClearR = 1f, ClearG = 0f, ClearB = 0f };
        var vpB = new CountingClearViewport { ClearR = 0f, ClearG = 0f, ClearB = 1f };
        var sceneA = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpA));
        var sceneB = new ComponentScene<SingleViewportTestRoot>(new SingleViewportTestRoot(vpB));
        sceneA.AttachViewportManager(vpManagerA);
        sceneB.AttachViewportManager(vpManagerB);

        byte[] pixelsA = new byte[headless.RequiredBufferLength];
        byte[] pixelsB = new byte[headless.RequiredBufferLength];
        var rendererA = new HeadlessSimpleRenderer(gpuCtxA, headless, pixelsA);
        var rendererB = new HeadlessSimpleRenderer(gpuCtxB, headless, pixelsB);
        var controllerA = new FrameLoopController(sceneA, arenaA, rendererA, ViewportMetrics.FromLogical(64f, 64f, 1f));
        var controllerB = new FrameLoopController(sceneB, arenaB, rendererB, ViewportMetrics.FromLogical(64f, 64f, 1f));

        int centerOffset = ((32 * 64) + 32) * 4;

        // 1. Host A renders RED scene -> owns cached frame generation 1.
        FrameStepResult stepA1 = controllerA.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepA1.Kind);
        Assert.Equal(1L, headless.CachedFrameGeneration);
        Assert.True(pixelsA[centerOffset] > 240 && pixelsA[centerOffset + 1] < 15 && pixelsA[centerOffset + 2] < 15);

        // 2. Host B renders BLUE scene on the same backend -> replaces cache (generation 2).
        FrameStepResult stepB1 = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepB1.Kind);
        Assert.Equal(2L, headless.CachedFrameGeneration);
        Assert.True(pixelsB[centerOffset] < 15 && pixelsB[centerOffset + 1] < 15 && pixelsB[centerOffset + 2] > 240);

        // 3. Host A updates its viewport to GREEN and requests a viewport-only redraw.
        //    Because Host B replaced the shared cache, Host A must detect stale ownership,
        //    fall back to FullRender, and composite Host A's GREEN scene (not Host B's BLUE scene).
        vpA.ClearR = 0f;
        vpA.ClearG = 1f;
        vpA.ClearB = 0f;
        vpA.RequestRedraw();
        FrameStepResult stepA2 = controllerA.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepA2.Kind);
        Assert.Equal(2, controllerA.FullRenderCount);
        Assert.Equal(0, controllerA.CachedRedrawCount);
        Assert.Equal(3L, headless.CachedFrameGeneration);
        Assert.True(pixelsA[centerOffset] < 15 && pixelsA[centerOffset + 1] > 240 && pixelsA[centerOffset + 2] < 15);

        // 4. Host A now owns the cached frame -> subsequent viewport-only redraw to YELLOW takes fast CachedViewportRedraw.
        vpA.ClearR = 1f;
        vpA.ClearG = 1f;
        vpA.ClearB = 0f;
        vpA.RequestRedraw();
        FrameStepResult stepA3 = controllerA.StepIfDirty();
        Assert.Equal(FrameStepKind.CachedViewportRedraw, stepA3.Kind);
        Assert.Equal(2, controllerA.FullRenderCount);
        Assert.Equal(1, controllerA.CachedRedrawCount);
        Assert.True(pixelsA[centerOffset] > 240 && pixelsA[centerOffset + 1] > 240 && pixelsA[centerOffset + 2] < 15);

        // 5. Host B triggers a theme-only redraw while Host A owns the cache -> must fall back to FullRender
        //    and render Host B's BLUE scene rather than Host A's YELLOW cached scene.
        ThemePalette lightPalette = ThemePalettes.Light;
        controllerB.SwapThemePalette(in lightPalette);
        FrameStepResult stepB2 = controllerB.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, stepB2.Kind);
        Assert.Equal(2, controllerB.FullRenderCount);
        Assert.Equal(0, controllerB.CachedRedrawCount);
        Assert.True(pixelsB[centerOffset] < 15 && pixelsB[centerOffset + 1] < 15 && pixelsB[centerOffset + 2] > 240);
    }

    [Fact]
    public void SharedBackend_DistinctHostPalettes_HeadlessAndSurfaceAdaptersApplyOwningPaletteAtomically()
    {
        // Part A: Real RaviaApp.HeadlessFrameRenderer sharing one native RaviaHeadlessRenderer
        // across two hosts with distinct palettes (Dark vs Light) and layout-only full renders.
        using (var arenaA = new FrameArena())
        using (var arenaB = new FrameArena())
        using (var gpuCtxA = new RaviaGpuContext())
        using (var gpuCtxB = new RaviaGpuContext())
        using (var headless = new RaviaHeadlessRenderer(64, 64))
        {
            var rootA = new ThemedBoxTestRoot();
            var rootB = new ThemedBoxTestRoot();
            var sceneA = new ComponentScene<ThemedBoxTestRoot>(rootA, ThemePalettes.Dark);
            var sceneB = new ComponentScene<ThemedBoxTestRoot>(rootB, ThemePalettes.Light);

            byte[] pixelsA = new byte[headless.RequiredBufferLength];
            byte[] pixelsB = new byte[headless.RequiredBufferLength];
            var rendererA = new RaviaApp.HeadlessFrameRenderer(gpuCtxA, headless, pixelsA);
            var rendererB = new RaviaApp.HeadlessFrameRenderer(gpuCtxB, headless, pixelsB);
            var controllerA = new FrameLoopController(sceneA, arenaA, rendererA, ViewportMetrics.FromLogical(64f, 64f, 1f));
            var controllerB = new FrameLoopController(sceneB, arenaB, rendererB, ViewportMetrics.FromLogical(64f, 64f, 1f));

            int center = ((32 * 64) + 32) * 4;

            // 1. Host A renders Dark palette (slate-950 / dark surface -> low RGB).
            Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
            Assert.True(pixelsA[center] < 45 && pixelsA[center + 1] < 45 && pixelsA[center + 2] < 65);

            // 2. Host B renders Light palette (bright white/light surface -> high RGB).
            Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
            Assert.True(pixelsB[center] > 230 && pixelsB[center + 1] > 230 && pixelsB[center + 2] > 230);

            // 3. Host A performs a layout-only FullRender (_themeDirty == false!).
            //    Must still apply Host A's Dark palette atomically instead of rendering with Host B's Light palette.
            rootA.BumpLayout();
            Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
            Assert.True(pixelsA[center] < 45 && pixelsA[center + 1] < 45 && pixelsA[center + 2] < 65);

            // 4. Host A owns cached generation -> SwapThemePalette to Light takes fast CachedThemeRedraw.
            ThemePalette light = ThemePalettes.Light;
            controllerA.SwapThemePalette(in light);
            Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerA.StepIfDirty().Kind);
            Assert.True(pixelsA[center] > 230 && pixelsA[center + 1] > 230 && pixelsA[center + 2] > 230);

            // 5. Host A switches back to Dark, then Host B does a layout-only FullRender (_themeDirty == false)
            //    -> Host B must render Light, not Host A's Dark palette.
            ThemePalette dark = ThemePalettes.Dark;
            controllerA.SwapThemePalette(in dark);
            Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerA.StepIfDirty().Kind);
            rootB.BumpLayout();
            Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
            Assert.True(pixelsB[center] > 230 && pixelsB[center + 1] > 230 && pixelsB[center + 2] > 230);

            // Exercise legacy/auxiliary IFrameRenderer paths on HeadlessFrameRenderer as well.
            rendererA.Resize(64, 64);
            Assert.True(rendererA.ComputeLayoutOnly(arenaA));
            _ = rendererA.RenderFrame(arenaA);
            _ = rendererA.RedrawCached();
            Assert.True(rendererA.TryRedrawCached(out _));
            Assert.True(rendererA.TryRedrawCached(headless.CachedFrameGeneration, out _));
        }

        // Part B: Real RaviaApp.SurfaceFrameRenderer sharing one IRaviaSurfaceRenderTarget across two hosts.
        using (var arenaA = new FrameArena())
        using (var arenaB = new FrameArena())
        using (var gpuCtxA = new RaviaGpuContext())
        using (var gpuCtxB = new RaviaGpuContext())
        {
            var sharedSurface = new RecordingSurfaceRenderTarget();
            var rootA = new ThemedBoxTestRoot();
            var rootB = new ThemedBoxTestRoot();
            var sceneA = new ComponentScene<ThemedBoxTestRoot>(rootA, ThemePalettes.Dark);
            var sceneB = new ComponentScene<ThemedBoxTestRoot>(rootB, ThemePalettes.Light);

            var surfaceAdapterA = new RaviaApp.SurfaceFrameRenderer(gpuCtxA, sharedSurface);
            var surfaceAdapterB = new RaviaApp.SurfaceFrameRenderer(gpuCtxB, sharedSurface);
            var controllerA = new FrameLoopController(sceneA, arenaA, surfaceAdapterA, ViewportMetrics.FromLogical(64f, 64f, 1f));
            var controllerB = new FrameLoopController(sceneB, arenaB, surfaceAdapterB, ViewportMetrics.FromLogical(64f, 64f, 1f));

            ThemeColorRgba darkBg = ThemePalettes.Dark.GetColor(ThemeColorId.AppBackground);
            ThemeColorRgba lightBg = ThemePalettes.Light.GetColor(ThemeColorId.AppBackground);
            Assert.NotEqual(darkBg, lightBg);

            // 1. Host A renders Dark atomically (0 standalone SetTheme calls).
            Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
            Assert.Equal(darkBg, sharedSurface.LastRenderedBgPrimary);
            Assert.Equal(0, sharedSurface.StandaloneSetThemeCalls);

            // 2. Host B renders Light atomically.
            Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
            Assert.Equal(lightBg, sharedSurface.LastRenderedBgPrimary);
            Assert.Equal(0, sharedSurface.StandaloneSetThemeCalls);

            // 3. Host A triggers layout-only FullRender (_themeDirty == false) -> MUST apply Dark atomically!
            rootA.BumpLayout();
            Assert.Equal(FrameStepKind.FullRender, controllerA.StepIfDirty().Kind);
            Assert.Equal(darkBg, sharedSurface.LastRenderedBgPrimary);
            Assert.Equal(0, sharedSurface.StandaloneSetThemeCalls);

            // 4. Host A owns the cache -> theme swap takes atomic CachedThemeRedraw with Light palette.
            ThemePalette light = ThemePalettes.Light;
            controllerA.SwapThemePalette(in light);
            Assert.Equal(FrameStepKind.CachedThemeRedraw, controllerA.StepIfDirty().Kind);
            Assert.Equal(lightBg, sharedSurface.LastRenderedBgPrimary);
            Assert.Equal(0, sharedSurface.StandaloneSetThemeCalls);

            // 5. Host B (stale generation) swaps theme to Dark -> atomic generation check rejects without
            //    mutating shared theme before fallback, then atomic FullRender applies Dark cleanly.
            ThemePalette dark = ThemePalettes.Dark;
            controllerB.SwapThemePalette(in dark);
            Assert.Equal(FrameStepKind.FullRender, controllerB.StepIfDirty().Kind);
            Assert.Equal(darkBg, sharedSurface.LastRenderedBgPrimary);
            Assert.Equal(1, sharedSurface.RejectedStaleCachedRedraws);
            Assert.Equal(0, sharedSurface.StandaloneSetThemeCalls);

            // Exercise remaining adapter methods cleanly.
            surfaceAdapterA.Resize(80, 80);
            Assert.Equal((80u, 80u), sharedSurface.LastResize);
            Assert.True(surfaceAdapterA.ComputeLayoutOnly(arenaA));
            _ = surfaceAdapterA.RenderFrame(arenaA);
            Assert.True(surfaceAdapterA.TryRedrawCached(out _));
            Assert.True(surfaceAdapterA.TryRedrawCached(sharedSurface.CachedGeneration, out _));
            _ = surfaceAdapterA.RedrawCached();
        }
    }

    [Fact]
    public void SharedBackend_ContextDispose_AutomaticallyDetachesImageResourcesWhilePeerContinues()
    {
        byte[] redPng = BuildSolidPngBytes(16, 16, 240, 20, 20, 255);
        byte[] bluePng = BuildSolidPngBytes(16, 16, 20, 20, 240, 255);

        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var arenaB = new FrameArena();
        using var gpuCtxB = new RaviaGpuContext();

        Assert.True(gpuCtxB.TryDecodeOffThread(bluePng, 64, out nint decodedB, out _));
        Assert.True(gpuCtxB.TryStageOnUiThread(decodedB, out ImageHandle imgB));

        byte[] pixelsA = new byte[headless.RequiredBufferLength];
        byte[] pixelsB = new byte[headless.RequiredBufferLength];
        ThemePalette dark = ThemePalettes.Dark;
        int center = ((32 * 64) + 32) * 4;

        // Render host B first so both contexts share the renderer's image shelf atlas.
        BuildSingleImageFrame(arenaB, imgB);
        _ = headless.RenderFrame(gpuCtxB, arenaB, in dark, pixelsB);
        Assert.True(pixelsB[center] < 30 && pixelsB[center + 2] > 220);

        using (var arenaA = new FrameArena())
        using (var gpuCtxA = new RaviaGpuContext())
        {
            Assert.True(gpuCtxA.TryDecodeOffThread(redPng, 64, out nint decodedA, out _));
            Assert.True(gpuCtxA.TryStageOnUiThread(decodedA, out ImageHandle imgA));

            BuildSingleImageFrame(arenaA, imgA);
            _ = headless.RenderFrame(gpuCtxA, arenaA, in dark, pixelsA);
            Assert.True(pixelsA[center] > 220 && pixelsA[center + 2] < 30);
            Assert.Equal(2u, headless.GetImageCacheStats().AtlasImageCount);
        } // gpuCtxA.Dispose() must automatically detach its GPU image entry and invalidate its cached batch!

        Assert.Equal(1u, headless.GetImageCacheStats().AtlasImageCount);
        Assert.False(headless.TrySetThemeAndRedraw(in dark, out _, pixelsA));

        // Peer host B continues using the shared renderer with its BLUE image intact.
        BuildSingleImageFrame(arenaB, imgB);
        _ = headless.RenderFrame(gpuCtxB, arenaB, in dark, pixelsB);
        Assert.True(pixelsB[center] < 30 && pixelsB[center + 2] > 220);

        // Disposing the last remaining context automatically reclaims the 16 MiB shelf atlas immediately.
        gpuCtxB.Dispose();
        RaviaImageCacheStats finalStats = headless.GetImageCacheStats();
        Assert.Equal(0UL, finalStats.ResidentBytes);
        Assert.Equal(0u, finalStats.AtlasImageCount);
        Assert.Equal(0u, finalStats.AtlasAllocated);

        // Multi-renderer context attach + disposing one renderer before context dispose must not throw.
        using var ctxMulti = new RaviaGpuContext();
        using var arenaMulti = new FrameArena();
        var headlessExtra = new RaviaHeadlessRenderer(32, 32);
        BuildSingleImageFrame(arenaMulti, ImageHandle.None);
        _ = headless.RenderFrame(ctxMulti, arenaMulti);
        _ = headlessExtra.RenderFrame(ctxMulti, arenaMulti);
        headlessExtra.Dispose();
        ctxMulti.Dispose();
    }

    [Fact]
    public void ImageCacheManager_EnforcesSingleContextAndSingleHostOwnership()
    {
        using var gpuCtx = new RaviaGpuContext();
        using var manager = new ImageCacheManager(gpuCtx);

        // Cannot attach a second active ImageCacheManager to the same RaviaGpuContext.
        Assert.Throws<InvalidOperationException>(() => new ImageCacheManager(gpuCtx));

        var sceneA = new ComponentScene<ThemedBoxTestRoot>(new ThemedBoxTestRoot(), ThemePalettes.Dark);
        var sceneB = new ComponentScene<ThemedBoxTestRoot>(new ThemedBoxTestRoot(), ThemePalettes.Dark);

        // Attaching to host A succeeds (and idempotent re-attach to host A succeeds).
        sceneA.AttachPlatformServices(gpuCtx, clipboard: null, manager);
        sceneA.AttachPlatformServices(gpuCtx, clipboard: null, manager);

        // Cannot share the same ImageCacheManager across a second ComponentHost.
        Assert.Throws<InvalidOperationException>(() => sceneB.AttachPlatformServices(gpuCtx, clipboard: null, manager));

        // Detaching from host A allows binding to host B, and disposing releases context ownership.
        sceneA.AttachPlatformServices(gpuCtx, clipboard: null, images: null);
        sceneB.AttachPlatformServices(gpuCtx, clipboard: null, manager);

        manager.Dispose();
        using var replacementManager = new ImageCacheManager(gpuCtx);
        Assert.Equal(0, replacementManager.EntryCount);
    }

    private static unsafe void BuildSingleImageFrame(FrameArena arena, ImageHandle handle)
    {
        FrameBuilder b = arena.BeginFrame(64f, 64f, 1f);
        Style root = Style.Default with { Width = Dimension.Px(64f), Height = Dimension.Px(64f) };
        b.OpenBox(in root, 1u, 1u);
        if (handle.IsValid)
        {
            uint imgIdx = b.OpenBox(in root, 1u, 2u);
            b.CloseBox();
            ElementNode* node = arena.GetActiveNodesPointer() + imgIdx;
            node->Kind = ElementKind.Image;
            node->ImageHandle = handle;
        }

        b.CloseBox();
    }

    private static byte[] BuildSolidPngBytes(int width, int height, byte r, byte g, byte b, byte a)
    {
        using var ms = new MemoryStream();
        ms.Write([137, 80, 78, 71, 13, 10, 26, 10]);

        byte[] ihdr = new byte[13];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), width);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        WritePngChunk(ms, "IHDR"u8, ihdr);

        byte[] raw = new byte[height * (1 + (width * 4))];
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * (1 + (width * 4));
            raw[rowStart] = 0; // filter None
            for (int x = 0; x < width; x++)
            {
                int px = rowStart + 1 + (x * 4);
                raw[px] = r;
                raw[px + 1] = g;
                raw[px + 2] = b;
                raw[px + 3] = a;
            }
        }

        using var compressed = new MemoryStream();
        using (var zlib = new System.IO.Compression.ZLibStream(compressed, System.IO.Compression.CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }

        WritePngChunk(ms, "IDAT"u8, compressed.ToArray());
        WritePngChunk(ms, "IEND"u8, []);
        return ms.ToArray();
    }

    private static void WritePngChunk(Stream dst, ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        dst.Write(lenBytes);
        dst.Write(type);
        dst.Write(data);

        uint crc = 0xFFFF_FFFFu;
        crc = UpdateCrc32(crc, type);
        crc = UpdateCrc32(crc, data);
        Span<byte> crcBytes = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc ^ 0xFFFF_FFFFu);
        dst.Write(crcBytes);
    }

    private static uint UpdateCrc32(uint crc, ReadOnlySpan<byte> bytes)
    {
        for (int i = 0; i < bytes.Length; i++)
        {
            crc ^= bytes[i];
            for (int bit = 0; bit < 8; bit++)
            {
                crc = (crc & 1u) != 0 ? (crc >> 1) ^ 0xEDB8_8320u : (crc >> 1);
            }
        }

        return crc;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool IsWeakTargetAlive(WeakReference<GpuViewportManager> weak)
    {
        bool alive = weak.TryGetTarget(out GpuViewportManager? target);
        _ = target;
        return alive;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference<GpuViewportManager> CreateAbandonedManagerForBackend(IGpuViewportBackend backend)
    {
        var abandoned = new GpuViewportManager(backend);
        return new WeakReference<GpuViewportManager>(abandoned);
    }

    [Fact]
    public void ReadinessSignalDuringDeferredDestroy_BeforeEnqueue_IsNotLostAndWakesIdleLoop()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var backend = new StrictBudgetViewportBackend(64UL * 1024);
        using var vpManager = new GpuViewportManager(backend);

        var vpA = new CountingClearViewport();
        var vpB = new CountingClearViewport();
        var root = new TwoResizableViewportsRoot(vpA, vpB, sizeA: 64f, sizeB: 0f);
        var scene = new ComponentScene<TwoResizableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        var renderer = new LayoutOnlyRenderer(gpuCtx);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128f, 128f, 1f));

        // Frame 1: vpA occupies 16 KiB.
        _ = controller.StepIfDirty();
        Assert.Equal(16UL * 1024, backend.GetViewportStats().ResidentBytes);

        // Interleave readiness notification AFTER TryDestroyViewport decides to return false and BEFORE
        // the handle is enqueued during Stage A zero-size collapse (after the frame's initial drain).
        backend.DeferDestroy = true;
        backend.OnBeforeReturnFalseFromTryDestroy = () =>
        {
            backend.DeferDestroy = false;
            backend.SignalCleanupReady();
        };

        root.SetSizes(sizeA: 0f, sizeB: 0f);
        _ = controller.StepIfDirty();

        // Readiness generation check must have preserved the wakeup so the idle loop retries automatically.
        Assert.True(vpManager.HasPendingHandleDestroys);
        Assert.True(vpManager.HasPendingCleanupRetry);
        Assert.True(controller.IsDirty);

        // Stepping without manual MarkDirty() drains the deferred handle cleanly and returns to idle.
        _ = controller.StepIfDirty();
        Assert.False(vpManager.HasPendingHandleDestroys);
        Assert.Equal(0UL, backend.GetViewportStats().ResidentBytes);
        Assert.False(controller.IsDirty);
    }

    [Fact]
    public void SharedBackend_IndependentCleanupSubscriptions_WakeRemainingManagerAfterOtherDisposes()
    {
        using var arena1 = new FrameArena();
        using var arena2 = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        var sharedBackend = new StrictBudgetViewportBackend(64UL * 1024);
        var manager1 = new GpuViewportManager(sharedBackend);
        using var manager2 = new GpuViewportManager(sharedBackend);
        Assert.Equal(2, sharedBackend.SubscriberCount);

        var vp1 = new CountingClearViewport();
        var root1 = new SingleViewportTestRoot(vp1);
        var scene1 = new ComponentScene<SingleViewportTestRoot>(root1);
        scene1.AttachViewportManager(manager1);
        var controller1 = new FrameLoopController(scene1, arena1, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 64f, 1f));

        var vp2 = new CountingClearViewport();
        var vp2Spare = new CountingClearViewport();
        var root2 = new ToggleableViewportsRoot(vp2, vp2Spare) { ShowFirst = true, ShowSecond = false };
        var scene2 = new ComponentScene<ToggleableViewportsRoot>(root2);
        scene2.AttachViewportManager(manager2);
        var controller2 = new FrameLoopController(scene2, arena2, new LayoutOnlyRenderer(gpuCtx), ViewportMetrics.FromLogical(64f, 64f, 1f));

        _ = controller1.StepIfDirty();
        _ = controller2.StepIfDirty();
        Assert.Equal(32UL * 1024, sharedBackend.GetViewportStats().ResidentBytes);

        // Disposing manager1 removes only manager1's subscription, leaving manager2 subscribed.
        manager1.Dispose();
        Assert.Equal(1, sharedBackend.SubscriberCount);
        Assert.Equal(16UL * 1024, sharedBackend.GetViewportStats().ResidentBytes);

        // Unmounting manager2's sole viewport while deferred returns to idle; signaling readiness wakes manager2.
        sharedBackend.DeferDestroy = true;
        root2.SetVisibility(showFirst: false, showSecond: false);
        _ = controller2.StepIfDirty();
        Assert.True(manager2.HasPendingHandleDestroys);
        Assert.False(controller2.IsDirty);

        sharedBackend.DeferDestroy = false;
        sharedBackend.SignalCleanupReady();
        Assert.True(controller2.IsDirty);
        _ = controller2.StepIfDirty();
        Assert.False(manager2.HasPendingHandleDestroys);
        Assert.Equal(0UL, sharedBackend.GetViewportStats().ResidentBytes);
        Assert.False(controller2.IsDirty);
    }

    [Fact]
    public void BudgetExceeded_MultiViewport_RetriesWhenSiblingShrinksInSamePass_AndOnRedrawAfterBudgetIncrease()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(128, 128);
        using var vpManager = new GpuViewportManager(headless);

        // Budget fits one 64x64 (16 KiB) + one 16x16 (1 KiB) = 17 KiB, NOT two 64x64 (32 KiB).
        headless.SetViewportBudget(18UL * 1024);

        var vpA = new CountingClearViewport();
        var vpB = new CountingClearViewport();
        var root = new TwoResizableViewportsRoot(vpA, vpB, sizeA: 0f, sizeB: 64f);
        var scene = new ComponentScene<TwoResizableViewportsRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessSimpleRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(128f, 128f, 1f));

        // Frame 1: A is collapsed (0x0), B occupies 64x64 (16 KiB).
        _ = controller.StepIfDirty();
        Assert.Equal(0, vpA.RenderCount);
        Assert.Equal(1, vpB.RenderCount);
        Assert.Equal(64UL * 64 * 4, vpManager.GetStats().ResidentBytes);

        // Frame 2 (same PrepareViewports pass): A (slot 0) expands to 64x64 BEFORE B (slot 1) shrinks to 16x16.
        // Stage A sees A fail BudgetExceeded, then B shrinks freeing 15 KiB -> Stage B retries A in the SAME pass!
        root.SetSizes(sizeA: 64f, sizeB: 16f);
        _ = controller.StepIfDirty();
        Assert.Equal(1, vpA.RenderCount);
        Assert.Equal(2, vpB.RenderCount);
        Assert.Equal((64UL * 64 * 4) + (16UL * 16 * 4), vpManager.GetStats().ResidentBytes);

        // Frame 3: Expand B back to 64x64 (exceeds 18 KiB budget; B stays at 16x16).
        root.SetSizes(sizeA: 64f, sizeB: 64f);
        _ = controller.StepIfDirty();
        Assert.Equal((64UL * 64 * 4) + (16UL * 16 * 4), vpManager.GetStats().ResidentBytes);

        // Frame 4: Raise budget to 40 KiB and trigger RequestRedraw() ONLY (no layout dirty):
        // RenderDirtyViewportsOnly must detect freed capacity via stats and upgrade once to FullRender!
        headless.SetViewportBudget(40UL * 1024);
        vpB.RequestRedraw();
        FrameStepResult upgraded = controller.StepIfDirty();
        Assert.Equal(FrameStepKind.FullRender, upgraded.Kind);
        Assert.Equal(2UL * 64 * 64 * 4, vpManager.GetStats().ResidentBytes);
        Assert.False(controller.IsDirty);
        Assert.Equal(FrameStepKind.Idle, controller.StepIfDirty().Kind);
    }

    [Fact]
    public void LogicalSizeOrDpiChange_WithIdenticalPhysicalDimensions_RedrawsViewportWithUpdatedMetrics()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(64, 64);
        using var vpManager = new GpuViewportManager(headless);

        var vp = new CountingClearViewport();
        var root = new SingleViewportTestRoot(vp);
        var scene = new ComponentScene<SingleViewportTestRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessSimpleRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(64f, 64f, 1f));

        // Frame 1: 64x64 logical @ 1x => 64x64 physical.
        _ = controller.StepIfDirty();
        Assert.Equal(1, vp.RenderCount);
        Assert.Equal(64u, vp.LastPhysicalWidth);
        Assert.Equal(64f, vp.LastLogicalWidth);
        Assert.Equal(1f, vp.LastDpiScale);

        // Frame 2: 32x32 logical @ 2x => STILL 64x64 physical, but logical dimensions & DPI changed!
        FrameStepResult dpiStep = controller.HandleResize(ViewportMetrics.FromLogical(32f, 32f, 2f));
        Assert.Equal(FrameStepKind.FullRender, dpiStep.Kind);
        Assert.Equal(2, vp.RenderCount);
        Assert.Equal(64u, vp.LastPhysicalWidth);
        Assert.Equal(32f, vp.LastLogicalWidth);
        Assert.Equal(32f, vp.LastLogicalHeight);
        Assert.Equal(2f, vp.LastDpiScale);
    }

    [Fact]
    public void PointerMoveOnly_CapturesOnPointerDown_TracksOutOfBounds_BypassesMobileScroll_AndPreservesOverlayButtonZOrder()
    {
        using var arena = new FrameArena();
        using var gpuCtx = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(120, 120);
        using var vpManager = new GpuViewportManager(headless);

        var vp = new CountingClearViewport();
        var root = new PointerMoveOnlyViewportRoot(vp);
        var scene = new ComponentScene<PointerMoveOnlyViewportRoot>(root);
        scene.AttachViewportManager(vpManager);

        byte[] pixels = new byte[headless.RequiredBufferLength];
        var renderer = new HeadlessSimpleRenderer(gpuCtx, headless, pixels);
        var controller = new FrameLoopController(scene, arena, renderer, ViewportMetrics.FromLogical(120f, 120f, 1f));

        _ = controller.StepIfDirty();

        // 1. PointerDown on a PointerMove-only viewport (NO Clickable flag!) establishes drag capture.
        var downOnVp = new PointerInputEvent(PointerEventKind.Down, 80f, 80f, PointerButton.Primary);
        Assert.True(controller.HandlePointerEvent(in downOnVp));
        Assert.True(controller.HasRawPointerMoveCapture);

        // 2. Dragging outside viewport bounds still dispatches PointerMove to the captured viewport.
        var outsideMove = new PointerInputEvent(PointerEventKind.Move, 350f, 240f);
        Assert.True(controller.HandlePointerEvent(in outsideMove));
        Assert.Equal(1, root.MoveCount);
        Assert.Equal(350f, root.LastMoveX);
        Assert.Equal(240f, root.LastMoveY);

        // 3. Releasing inside the viewport clears capture and does NOT fire a spurious Click event.
        var upOnVp = new PointerInputEvent(PointerEventKind.Up, 80f, 80f, PointerButton.Primary);
        Assert.True(controller.HandlePointerEvent(in upOnVp));
        Assert.False(controller.HasRawPointerMoveCapture);
        Assert.Equal(0, root.ViewportClickCount);

        // 4. Mobile TouchScrollGestureRecognizer bypasses 8pt scroll promotion on PointerMove-only viewport.
        var touch = new TouchScrollGestureRecognizer(controller);
        Assert.True(touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Down, 1, 70f, 70f, 0.0)));
        Assert.True(controller.HasRawPointerMoveCapture);
        Assert.True(touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Move, 1, 110f, 110f, 0.016)));
        Assert.True(controller.HasRawPointerMoveCapture);
        Assert.True(root.MoveCount >= 2);
        Assert.True(touch.ProcessTouch(new TouchInputEvent(TouchEventKind.Up, 1, 110f, 110f, 0.032)));
        Assert.False(controller.HasRawPointerMoveCapture);

        // 5. Overlaid <Button> (Clickable) on top at (15, 15) still wins pointer capture and Click!
        var downOnBtn = new PointerInputEvent(PointerEventKind.Down, 15f, 15f, PointerButton.Primary);
        var upOnBtn = new PointerInputEvent(PointerEventKind.Up, 15f, 15f, PointerButton.Primary);
        Assert.True(controller.HandlePointerEvent(in downOnBtn));
        Assert.False(controller.HasRawPointerMoveCapture);
        Assert.True(controller.HandlePointerEvent(in upOnBtn));
        Assert.Equal(1, root.OverlayButtonClickCount);
    }

    private sealed class MinimalViewport : IGpuViewport
    {
        public void Render(ref GpuViewportRenderContext ctx) => ctx.Clear(0f, 0f, 0f, 1f);
    }

    private sealed class MinimalTrackedViewport : IGpuViewport
    {
        private IGpuViewportInvalidationHost? _host;
        public bool HostAttached => _host is not null;
        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;
        public void RequestRedraw() => _host?.RequestRedraw();
        public void Render(ref GpuViewportRenderContext ctx) => ctx.Clear(0.1f, 0.2f, 0.3f, 1f);
    }

    private sealed class CountingClearViewport : IGpuViewport
    {
        private IGpuViewportInvalidationHost? _host;
        public int RenderCount { get; private set; }
        public GpuViewportHandle LastHandle { get; private set; }
        public uint LastPhysicalWidth { get; private set; }
        public float LastLogicalWidth { get; private set; }
        public float LastLogicalHeight { get; private set; }
        public float LastDpiScale { get; private set; }
        public Action? BeforeClear { get; set; }
        public bool EmitClear { get; set; } = true;
        public float ClearR { get; set; } = 0.2f;
        public float ClearG { get; set; } = 0.4f;
        public float ClearB { get; set; } = 0.6f;
        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;
        public void RequestRedraw() => _host?.RequestRedraw();

        public void Render(ref GpuViewportRenderContext ctx)
        {
            RenderCount++;
            LastHandle = ctx.ViewportHandle;
            LastPhysicalWidth = ctx.PhysicalWidth;
            LastLogicalWidth = ctx.LogicalWidth;
            LastLogicalHeight = ctx.LogicalHeight;
            LastDpiScale = ctx.DpiScale;
            BeforeClear?.Invoke();
            if (EmitClear)
            {
                ctx.Clear(ClearR, ClearG, ClearB, 1f);
            }
        }
    }

    private sealed class TwoResizableViewportsRoot(
        IGpuViewport vpA,
        IGpuViewport vpB,
        float sizeA,
        float sizeB) : RaviaComponent
    {
        private float _sizeA = sizeA;
        private float _sizeB = sizeB;

        public void SetSizes(float sizeA, float sizeB)
        {
            _sizeA = sizeA;
            _sizeB = sizeB;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenCol(in root, selfId.Value, 1u);

            Style styleA = Style.Default with
            {
                Width = Dimension.Px(_sizeA),
                Height = Dimension.Px(_sizeA),
                FlexShrink = 0f,
            };
            b.OpenGpuViewport(in styleA, vpA, selfId.Value, 10u);
            b.CloseGpuViewport();

            Style styleB = Style.Default with
            {
                Width = Dimension.Px(_sizeB),
                Height = Dimension.Px(_sizeB),
                FlexShrink = 0f,
            };
            b.OpenGpuViewport(in styleB, vpB, selfId.Value, 20u);
            b.CloseGpuViewport();

            b.CloseCol();
        }
    }

    private sealed class TwoRectViewportsRoot(
        IGpuViewport vpA,
        IGpuViewport vpB,
        float wA,
        float hA,
        float wB,
        float hB) : RaviaComponent
    {
        private float _wA = wA;
        private float _hA = hA;
        private float _wB = wB;
        private float _hB = hB;

        public void SetRects(float wA, float hA, float wB, float hB)
        {
            _wA = wA;
            _hA = hA;
            _wB = wB;
            _hB = hB;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenCol(in root, selfId.Value, 1u);

            Style styleA = Style.Default with { Width = Dimension.Px(_wA), Height = Dimension.Px(_hA), FlexShrink = 0f };
            b.OpenGpuViewport(in styleA, vpA, selfId.Value, 10u);
            b.CloseGpuViewport();

            Style styleB = Style.Default with { Width = Dimension.Px(_wB), Height = Dimension.Px(_hB), FlexShrink = 0f };
            b.OpenGpuViewport(in styleB, vpB, selfId.Value, 20u);
            b.CloseGpuViewport();

            b.CloseCol();
        }
    }

    private sealed class ThreeResizableViewportsRoot(
        IGpuViewport vpA,
        IGpuViewport vpB,
        IGpuViewport vpC,
        float sizeA,
        float sizeB,
        float sizeC) : RaviaComponent
    {
        private float _sizeA = sizeA;
        private float _sizeB = sizeB;
        private float _sizeC = sizeC;

        public void SetSizes(float sizeA, float sizeB, float sizeC)
        {
            _sizeA = sizeA;
            _sizeB = sizeB;
            _sizeC = sizeC;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style root = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenCol(in root, selfId.Value, 1u);

            Style styleA = Style.Default with { Width = Dimension.Px(_sizeA), Height = Dimension.Px(_sizeA), FlexShrink = 0f };
            b.OpenGpuViewport(in styleA, vpA, selfId.Value, 10u);
            b.CloseGpuViewport();

            Style styleB = Style.Default with { Width = Dimension.Px(_sizeB), Height = Dimension.Px(_sizeB), FlexShrink = 0f };
            b.OpenGpuViewport(in styleB, vpB, selfId.Value, 20u);
            b.CloseGpuViewport();

            Style styleC = Style.Default with { Width = Dimension.Px(_sizeC), Height = Dimension.Px(_sizeC), FlexShrink = 0f };
            b.OpenGpuViewport(in styleC, vpC, selfId.Value, 30u);
            b.CloseGpuViewport();

            b.CloseCol();
        }
    }

    private sealed class PointerMoveOnlyViewportRoot(IGpuViewport viewport) : RaviaComponent
    {
        public int MoveCount { get; private set; }
        public float LastMoveX { get; private set; }
        public float LastMoveY { get; private set; }
        public int ViewportClickCount { get; private set; }
        public int OverlayButtonClickCount { get; private set; }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style vpStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            // Matches exact compiler flags emitted for `<GpuViewport Viewport="@_vp" OnPointerMove="@OnMove(e)">` (NO Clickable!).
            b.OpenGpuViewport(
                in vpStyle,
                viewport,
                selfId.Value,
                10u,
                InteractionFlags.Hoverable | InteractionFlags.PointerMove | InteractionFlags.PointerCapture,
                eventSlotId: 1);

            Style btnStyle = Style.Default with
            {
                Position = PositionMode.Absolute,
                Inset = new Edges(top: 5f, right: float.NaN, bottom: float.NaN, left: 5f),
                Width = Dimension.Px(24f),
                Height = Dimension.Px(24f),
            };
            b.OpenButton(in btnStyle, selfId.Value, 20u, eventSlotId: 2);
            b.CloseButton();

            b.CloseGpuViewport();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.PointerMove)
            {
                MoveCount++;
                LastMoveX = e.PointerX;
                LastMoveY = e.PointerY;
            }
            else if (slotId == 1 && e.Kind == UiEventKind.Click)
            {
                ViewportClickCount++;
            }
            else if (slotId == 2 && e.Kind == UiEventKind.Click)
            {
                OverlayButtonClickCount++;
            }
        }
    }

    private sealed class FullApiExerciserViewport : IGpuViewport
    {
        private IGpuViewportInvalidationHost? _host;
        private GpuPipelineHandle _uniformPipe;
        private GpuPipelineHandle _plainPipe;
        private GpuBufferHandle _vb;
        private uint _epoch;

        public bool UsePreservePrevious { get; set; }
        public bool PreserveDepth { get; set; } = true;
        public bool CleanupOnRender { get; set; }
        public bool CleanedUp { get; private set; }
        public bool ObservedValidHandle { get; private set; }
        public uint ObservedPhysWidth { get; private set; }
        public uint ObservedPhysHeight { get; private set; }
        public float ObservedLogicalWidth { get; private set; }
        public float ObservedLogicalHeight { get; private set; }
        public float ObservedDpiScale { get; private set; }
        public int ObservedCommandCount { get; private set; }

        public GpuViewportOptions Options => new(GpuViewportDepthFormat.Depth24Plus, 1, GpuViewportFlags.None);

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;
        public void RequestRedraw() => _host?.RequestRedraw();

        public void OnGpuDeviceLost()
        {
            _uniformPipe = GpuPipelineHandle.None;
            _plainPipe = GpuPipelineHandle.None;
            _vb = GpuBufferHandle.None;
            _epoch = 0;
        }

        public void Render(ref GpuViewportRenderContext ctx)
        {
            ObservedValidHandle = ctx.ViewportHandle.IsValid;
            ObservedPhysWidth = ctx.PhysicalWidth;
            ObservedPhysHeight = ctx.PhysicalHeight;
            ObservedLogicalWidth = ctx.LogicalWidth;
            ObservedLogicalHeight = ctx.LogicalHeight;
            ObservedDpiScale = ctx.DpiScale;

            if (!_uniformPipe.IsValid || _epoch != ctx.DeviceEpoch)
            {
                var uDesc = GpuPipelineDescriptor.Fullscreen<ColorUniform>(
                    SimpleUniformWgsl,
                    depthMode: GpuDepthMode.AlwaysNoWrite);
                _uniformPipe = ctx.CreatePipeline(in uDesc);

                var pDesc = GpuPipelineDescriptor.Fullscreen(
                    NoUniformWgsl,
                    depthMode: GpuDepthMode.AlwaysNoWrite);
                _plainPipe = ctx.CreatePipeline(in pDesc);

                ReadOnlySpan<byte> rawInit = [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
                _vb = ctx.CreateBuffer(GpuBufferUsage.Vertex, 64, rawInit);
                ctx.UpdateBuffer(_vb, 0, rawInit);
                ReadOnlySpan<ColorUniform> typedData = [new ColorUniform { R = 1f, G = 0f, B = 0f, A = 1f }];
                ctx.UpdateBuffer(_vb, 16, typedData);
                _epoch = ctx.DeviceEpoch;
            }

            if (CleanupOnRender)
            {
                ctx.PreservePrevious(preserveDepth: PreserveDepth);
                ctx.DestroyBuffer(_vb);
                ctx.DestroyPipeline(_uniformPipe);
                ctx.DestroyPipeline(_plainPipe);
                _vb = GpuBufferHandle.None;
                _uniformPipe = GpuPipelineHandle.None;
                _plainPipe = GpuPipelineHandle.None;
                CleanedUp = true;
                return;
            }

            if (UsePreservePrevious)
            {
                ctx.PreservePrevious(preserveDepth: PreserveDepth);
            }
            else
            {
                ctx.Clear(0f, 0f, 0f, 1f, clearDepth: 1f);
            }

            ctx.SetScissor(0, 0, ctx.PhysicalWidth / 2, ctx.PhysicalHeight / 2);
            ctx.SetPipeline(_uniformPipe);

            // Exercise SetUniformBytes (empty + non-empty) and grow both command (>256) & uniform (>64 KiB) slabs!
            ctx.SetUniformBytes(ReadOnlySpan<byte>.Empty);
            Span<byte> rawUniform = stackalloc byte[16];
            MemoryMarshal.Write(rawUniform, new ColorUniform { R = 0.5f, G = 0.5f, B = 1f, A = 1f });
            for (int i = 0; i < 260; i++)
            {
                ctx.SetUniformBytes(rawUniform);
                ctx.Draw(3);
            }

            // Push enough extra inline bytes to trigger _uniformSlab Realloc (>64 KiB) cleanly before clearing uniform.
            BigUniform big = default;
            for (int i = 0; i < 1050; i++)
            {
                ctx.SetUniform(in big);
            }

            ctx.ResetScissor();
            ctx.ClearUniform();
            ctx.SetPipeline(_plainPipe);
            ctx.Draw(3);
            ObservedCommandCount = ctx.CommandCount;
        }
    }

    private sealed class SingleViewportTestRoot(IGpuViewport viewport) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenGpuViewport(in s, viewport, selfId.Value, 1u);
            b.CloseGpuViewport();
        }
    }

    private sealed class MultiViewportTestRoot : RaviaComponent
    {
        private readonly bool _includeZeroSize;
        private int _count;

        public MultiViewportTestRoot(int count, bool includeZeroSize)
        {
            _count = count;
            _includeZeroSize = includeZeroSize;
            Viewports = new MinimalTrackedViewport[count];
            for (int i = 0; i < count; i++)
            {
                Viewports[i] = new MinimalTrackedViewport();
            }
        }

        public MinimalTrackedViewport[] Viewports { get; }
        public MinimalTrackedViewport? PreviousFirstViewport { get; private set; }
        public int HoverMoveCount { get; private set; }
        public bool MountChildViewport { get; set; } = true;

        public void ReplaceFirstViewport(MinimalTrackedViewport next)
        {
            PreviousFirstViewport = Viewports[0];
            Viewports[0] = next;
            StateHasChanged();
        }

        public void SetCount(int nextCount)
        {
            _count = nextCount;
            StateHasChanged();
        }

        public void SetMountChildViewport(bool mount)
        {
            MountChildViewport = mount;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenCol(in rootStyle, selfId.Value, 1u);

            for (int i = 0; i < _count; i++)
            {
                Style s = Style.Default with
                {
                    Width = Dimension.Px(20f),
                    Height = Dimension.Px(20f),
                    FlexShrink = i == 0 ? 0f : 1f,
                };
                b.OpenGpuViewport(
                    in s,
                    Viewports[i],
                    selfId.Value,
                    (uint)(100 + i),
                    i == 0 ? InteractionFlags.Hoverable | InteractionFlags.PointerMove : InteractionFlags.None,
                    eventSlotId: i == 0 ? (ushort)1 : ElementNode.NoEventSlot);
                b.CloseGpuViewport();
            }

            if (_includeZeroSize)
            {
                Style zero = Style.Default with { Width = Dimension.Px(0f), Height = Dimension.Px(0f) };
                b.OpenGpuViewport(in zero, new MinimalTrackedViewport(), selfId.Value, 999u);
                b.CloseGpuViewport();
            }

            if (MountChildViewport)
            {
                if (!b.TryGetChild<ChildViewportHolder>(selfId, 500u, 0u, out ChildViewportHolder? child, out ComponentId cid))
                {
                    child = new ChildViewportHolder();
                    cid = b.MountChild(selfId, 500u, 0u, child);
                }

                b.RenderChild(child, cid, false);
            }

            b.CloseCol();
        }

        public override void DispatchEvent(int slotId, in UiEvent e)
        {
            if (slotId == 1 && e.Kind == UiEventKind.PointerMove)
            {
                HoverMoveCount++;
            }
        }
    }

    private sealed class ChildViewportHolder : RaviaComponent
    {
        private readonly MinimalTrackedViewport _vp = new();

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Px(4f), Height = Dimension.Px(4f) };
            b.OpenGpuViewport(in s, _vp, selfId.Value, 1u);
            b.CloseGpuViewport();
        }
    }

    private sealed class HeadlessSimpleRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless, byte[] pixels) : IFrameRenderer
    {
        private ThemePalette _palette = ThemePalettes.Dark;
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) => _palette = palette;
        public bool ComputeLayoutOnly(FrameArena arena) { ctx.ComputeLayout(arena); return true; }
        public RaviaRenderStats RenderFrame(FrameArena arena) => headless.RenderFrame(ctx, arena, in _palette, pixels);
        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration) =>
            headless.RenderFrame(ctx, arena, in _palette, out cachedFrameGeneration, pixels);
        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _palette = palette;
            return headless.RenderFrame(ctx, arena, in palette, out cachedFrameGeneration, pixels);
        }
        public RaviaRenderStats RedrawCached() => headless.SetThemeAndRedraw(in _palette, pixels);
        public bool TryRedrawCached(out RaviaRenderStats stats) => headless.TrySetThemeAndRedraw(in _palette, out stats, pixels);
        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats) =>
            headless.TrySetThemeAndRedraw(in _palette, expectedFrameGeneration, out stats, pixels);
        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _palette = palette;
            return headless.TrySetThemeAndRedraw(in palette, expectedFrameGeneration, out stats, pixels);
        }
    }

    private sealed class ThemedBoxTestRoot : RaviaComponent
    {
        private int _revision;

        public void BumpLayout()
        {
            _revision++;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            float pad = (_revision & 1) == 0 ? 0f : 1f;
            Style s = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
                Padding = new Edges(pad, pad, pad, pad),
                Background = ColorToken.FromTheme(ThemeColorId.AppBackground),
            };
            b.OpenBox(in s, selfId.Value, 1u);
            b.CloseBox();
        }
    }

    private sealed class RecordingSurfaceRenderTarget : IRaviaSurfaceRenderTarget
    {
        private readonly Lock _lock = new();
        private long _generation;
        private ThemePalette _activePalette;

        public int StandaloneSetThemeCalls { get; private set; }
        public int RejectedStaleCachedRedraws { get; private set; }
        public ThemeColorRgba LastRenderedBgPrimary { get; private set; }
        public (uint Width, uint Height) LastResize { get; private set; }
        public long CachedGeneration => Volatile.Read(ref _generation);

        public void Resize(uint physicalWidth, uint physicalHeight) => LastResize = (physicalWidth, physicalHeight);

        public void SetTheme(in ThemePalette palette)
        {
            lock (_lock)
            {
                StandaloneSetThemeCalls++;
                _activePalette = palette;
            }
        }

        public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena) => RenderFrame(context, arena, out _);

        public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena, out long renderedFrameGeneration)
        {
            lock (_lock)
            {
                context.ComputeLayout(arena);
                renderedFrameGeneration = Interlocked.Increment(ref _generation);
                LastRenderedBgPrimary = _activePalette.GetColor(ThemeColorId.AppBackground);
                return default;
            }
        }

        public RaviaRenderStats RenderFrame(
            RaviaGpuContext context,
            FrameArena arena,
            in ThemePalette palette,
            out long renderedFrameGeneration)
        {
            lock (_lock)
            {
                context.ComputeLayout(arena);
                renderedFrameGeneration = Interlocked.Increment(ref _generation);
                _activePalette = palette;
                LastRenderedBgPrimary = _activePalette.GetColor(ThemeColorId.AppBackground);
                return default;
            }
        }

        public RaviaRenderStats RedrawCached()
        {
            lock (_lock)
            {
                LastRenderedBgPrimary = _activePalette.GetColor(ThemeColorId.AppBackground);
                return default;
            }
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            lock (_lock)
            {
                LastRenderedBgPrimary = _activePalette.GetColor(ThemeColorId.AppBackground);
                stats = default;
                return true;
            }
        }

        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats)
        {
            lock (_lock)
            {
                if (_generation == 0 || _generation != expectedFrameGeneration)
                {
                    RejectedStaleCachedRedraws++;
                    stats = default;
                    return false;
                }

                LastRenderedBgPrimary = _activePalette.GetColor(ThemeColorId.AppBackground);
                stats = default;
                return true;
            }
        }

        public bool TrySetThemeAndRedraw(in ThemePalette palette, long expectedFrameGeneration, out RaviaRenderStats stats)
        {
            lock (_lock)
            {
                if (_generation == 0 || _generation != expectedFrameGeneration)
                {
                    RejectedStaleCachedRedraws++;
                    stats = default;
                    return false;
                }

                _activePalette = palette;
                LastRenderedBgPrimary = _activePalette.GetColor(ThemeColorId.AppBackground);
                stats = default;
                return true;
            }
        }
    }

    private sealed class LayoutOnlyRenderer(RaviaGpuContext ctx) : IFrameRenderer
    {
        public void Resize(uint physicalWidth, uint physicalHeight) { }
        public void SetTheme(in ThemePalette palette) { }
        public bool ComputeLayoutOnly(FrameArena arena) { ctx.ComputeLayout(arena); return true; }
        public RaviaRenderStats RenderFrame(FrameArena arena) { ctx.ComputeLayout(arena); return default; }
        public RaviaRenderStats RedrawCached() => default;
        public bool TryRedrawCached(out RaviaRenderStats stats) { stats = default; return true; }
    }

    private sealed class ToggleableViewportsRoot(IGpuViewport first, IGpuViewport second) : RaviaComponent
    {
        public bool ShowFirst { get; set; } = true;
        public bool ShowSecond { get; set; }

        public void SetVisibility(bool showFirst, bool showSecond)
        {
            ShowFirst = showFirst;
            ShowSecond = showSecond;
            StateHasChanged();
        }

        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style rootStyle = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            Style vpStyle = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenCol(in rootStyle, selfId.Value, 1u);
            if (ShowFirst)
            {
                b.OpenGpuViewport(in vpStyle, first, selfId.Value, 777u);
                b.CloseGpuViewport();
            }

            if (ShowSecond)
            {
                b.OpenGpuViewport(in vpStyle, second, selfId.Value, 778u);
                b.CloseGpuViewport();
            }

            b.CloseCol();
        }
    }

    private sealed class StrictBudgetViewportBackend(ulong initialBudget) : IGpuViewportBackend
    {
        private readonly Dictionary<uint, ulong> _slotBytes = [];
        private readonly Dictionary<uint, int> _resizeAttempts = [];
        private uint _nextId = 1;
        private ulong _budget = initialBudget;
        private ulong _resident;
        private readonly List<Action> _cleanupReadySubscribers = [];
        private bool _disposed;

        public bool ThrowOutOfMemoryOnNextResize { get; set; }
        public bool RetainBackingOnThrow { get; set; }
        public bool ThrowOnNextDestroy { get; set; }
        public bool ThrowObjectDisposedOnNextDestroy { get; set; }
        public bool AlwaysThrowOnDestroy { get; set; }
        public bool ReleaseHandleBeforeThrowOnDestroy { get; set; }
        public bool DeferDestroy { get; set; }
        public Action? OnBeforeReturnFalseFromTryDestroy { get; set; }
        public Action? OnBeforeReturnFalseFromTryResize { get; set; }
        public int SubscriberCount => _cleanupReadySubscribers.Count;
        public bool HasCleanupReadyCallback => _cleanupReadySubscribers.Count > 0;
        public int DestroyCount { get; private set; }

        public void MarkDisposed()
        {
            _disposed = true;
            _slotBytes.Clear();
            _resident = 0;
        }

        public bool SubscribeCleanupReady(Action notifyCleanupReady)
        {
            if (!_cleanupReadySubscribers.Contains(notifyCleanupReady))
            {
                _cleanupReadySubscribers.Add(notifyCleanupReady);
            }

            return true;
        }

        public void UnsubscribeCleanupReady(Action notifyCleanupReady) =>
            _cleanupReadySubscribers.Remove(notifyCleanupReady);

        public void SignalCleanupReady()
        {
            foreach (Action subscriber in _cleanupReadySubscribers.ToArray())
            {
                subscriber();
            }
        }

        public void ResetResizeAttemptCounts() => _resizeAttempts.Clear();
        public int GetResizeAttemptsForHandle(GpuViewportHandle h) => _resizeAttempts.GetValueOrDefault(h.Id);

        public void SetViewportBudget(ulong maxBytes) => _budget = maxBytes;

        public GpuViewportHandle CreateViewport(in GpuViewportOptions options)
        {
            uint id = _nextId++;
            _slotBytes[id] = 0;
            return new GpuViewportHandle(id, 1);
        }

        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
        {
            if (!TryResizeViewport(handle, physicalWidth, physicalHeight))
            {
                throw new InvalidOperationException("Budget exceeded");
            }
        }

        public bool TryResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
        {
            _resizeAttempts[handle.Id] = _resizeAttempts.GetValueOrDefault(handle.Id) + 1;
            ulong oldBytes = _slotBytes.GetValueOrDefault(handle.Id);
            if (ThrowOutOfMemoryOnNextResize)
            {
                ThrowOutOfMemoryOnNextResize = false;
                if (!RetainBackingOnThrow)
                {
                    _slotBytes[handle.Id] = 0;
                    _resident -= oldBytes;
                }

                throw new RaviaNativeException("simulated_oom", RaviaStatus.OutOfMemory);
            }

            ulong newBytes = (ulong)physicalWidth * physicalHeight * 4UL;
            ulong projected = _resident - oldBytes + newBytes;
            if (projected > _budget)
            {
                Action? hook = OnBeforeReturnFalseFromTryResize;
                OnBeforeReturnFalseFromTryResize = null;
                hook?.Invoke();
                return false;
            }

            _slotBytes[handle.Id] = newBytes;
            _resident = projected;
            return true;
        }

        public void DestroyViewport(GpuViewportHandle handle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            DestroyCount++;
            if (AlwaysThrowOnDestroy)
            {
                throw new InvalidOperationException("simulated_persistent_destroy_fault");
            }

            if (ThrowObjectDisposedOnNextDestroy)
            {
                ThrowObjectDisposedOnNextDestroy = false;
                throw new ObjectDisposedException("internal_dependency");
            }

            if (ThrowOnNextDestroy)
            {
                ThrowOnNextDestroy = false;
                if (ReleaseHandleBeforeThrowOnDestroy && _slotBytes.Remove(handle.Id, out ulong releasedBytes))
                {
                    _resident -= releasedBytes;
                }

                throw new InvalidOperationException("simulated_destroy_fault");
            }

            if (!_slotBytes.Remove(handle.Id, out ulong bytes))
            {
                if (ReleaseHandleBeforeThrowOnDestroy)
                {
                    throw new RaviaNativeException("destroy_viewport", RaviaStatus.InvalidHandle);
                }

                return;
            }

            _resident -= bytes;
        }

        public bool TryDestroyViewport(GpuViewportHandle handle)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (DeferDestroy)
            {
                DestroyCount++;
                Action? hook = OnBeforeReturnFalseFromTryDestroy;
                OnBeforeReturnFalseFromTryDestroy = null;
                hook?.Invoke();
                return false;
            }

            try
            {
                DestroyViewport(handle);
                return true;
            }
            catch (RaviaNativeException ex) when (ex.Status == RaviaStatus.InvalidHandle)
            {
                return true;
            }
        }

        public void PurgeViewports(bool aggressive)
        {
            foreach (uint id in _slotBytes.Keys.ToList())
            {
                _slotBytes[id] = 0;
            }

            _resident = 0;
        }

        public GpuViewportStats GetViewportStats() => new(
            residentBytes: _resident,
            budgetBytes: _budget,
            activeViewportCount: (uint)_slotBytes.Count,
            allocatedTextureCount: (uint)_slotBytes.Values.Count(b => b > 0),
            pipelineCount: 0,
            bufferCount: 0);

        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => new(1, 1);
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => new(1, 1);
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
    }

    // Intentionally inherits IGpuViewportBackend's default no-op SubscribeCleanupReady / UnsubscribeCleanupReady.
    private sealed class DefaultSubscriptionDeferringBackend(ulong initialBudget) : IGpuViewportBackend
    {
        private readonly StrictBudgetViewportBackend _inner = new(initialBudget);

        public bool DeferDestroy
        {
            get => _inner.DeferDestroy;
            set => _inner.DeferDestroy = value;
        }

        public void SetViewportBudget(ulong maxBytes) => _inner.SetViewportBudget(maxBytes);
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => _inner.CreateViewport(in options);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) =>
            _inner.ResizeViewport(handle, physicalWidth, physicalHeight);
        public bool TryResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) =>
            _inner.TryResizeViewport(handle, physicalWidth, physicalHeight);
        public void DestroyViewport(GpuViewportHandle handle) => _inner.DestroyViewport(handle);
        public bool TryDestroyViewport(GpuViewportHandle handle) => _inner.TryDestroyViewport(handle);
        public void PurgeViewports(bool aggressive) => _inner.PurgeViewports(aggressive);
        public GpuViewportStats GetViewportStats() => _inner.GetViewportStats();
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => _inner.CreatePipeline(in descriptor);
        public void DestroyPipeline(GpuPipelineHandle handle) => _inner.DestroyPipeline(handle);
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) =>
            _inner.CreateBuffer(usage, sizeBytes, initialData);
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data) =>
            _inner.UpdateBuffer(handle, offsetBytes, data);
        public void DestroyBuffer(GpuBufferHandle handle) => _inner.DestroyBuffer(handle);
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
            GpuDepthLoadOp depthLoadOp) =>
            _inner.ExecuteViewportPass(handle, commands, inlineUniformBytes, clearR, clearG, clearB, clearA, clearDepth, loadOp, depthLoadOp);
    }

    private sealed class ConcurrencyTrackingViewportBackend(ulong initialBudget, ManualResetEventSlim resizeEntered) : IGpuViewportBackend
    {
        private readonly StrictBudgetViewportBackend _inner = new(initialBudget);
        private int _activeCalls;
        private int _overlapViolations;
        private int _resizeCount;
        private int _purgeCount;
        private int _signalNextResize;

        public bool SignalAndDelayOnNextResize
        {
            get => Volatile.Read(ref _signalNextResize) != 0;
            set => Volatile.Write(ref _signalNextResize, value ? 1 : 0);
        }

        public int OverlapViolations => Volatile.Read(ref _overlapViolations);
        public int ResizeCount => Volatile.Read(ref _resizeCount);
        public int PurgeCount => Volatile.Read(ref _purgeCount);

        private T Track<T>(Func<T> action)
        {
            if (Interlocked.Increment(ref _activeCalls) > 1)
            {
                Interlocked.Increment(ref _overlapViolations);
            }

            try
            {
                return action();
            }
            finally
            {
                Interlocked.Decrement(ref _activeCalls);
            }
        }

        private void Track(Action action)
        {
            if (Interlocked.Increment(ref _activeCalls) > 1)
            {
                Interlocked.Increment(ref _overlapViolations);
            }

            try
            {
                action();
            }
            finally
            {
                Interlocked.Decrement(ref _activeCalls);
            }
        }

        public void SetViewportBudget(ulong maxBytes) => Track(() => _inner.SetViewportBudget(maxBytes));

        public GpuViewportHandle CreateViewport(in GpuViewportOptions options)
        {
            GpuViewportOptions copy = options;
            return Track(() => _inner.CreateViewport(in copy));
        }

        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) =>
            Track(() => _inner.ResizeViewport(handle, physicalWidth, physicalHeight));

        public bool TryResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) =>
            Track(() =>
            {
                Interlocked.Increment(ref _resizeCount);
                if (Interlocked.Exchange(ref _signalNextResize, 0) != 0)
                {
                    resizeEntered.Set();
                    Thread.Sleep(15);
                }
                else
                {
                    Thread.SpinWait(200);
                }

                return _inner.TryResizeViewport(handle, physicalWidth, physicalHeight);
            });

        public void DestroyViewport(GpuViewportHandle handle) => Track(() => _inner.DestroyViewport(handle));
        public bool TryDestroyViewport(GpuViewportHandle handle) => Track(() => _inner.TryDestroyViewport(handle));

        public void PurgeViewports(bool aggressive) =>
            Track(() =>
            {
                Interlocked.Increment(ref _purgeCount);
                Thread.SpinWait(200);
                _inner.PurgeViewports(aggressive);
            });

        public GpuViewportStats GetViewportStats() => Track(_inner.GetViewportStats);

        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor)
        {
            GpuPipelineDescriptor copy = descriptor;
            return Track(() => _inner.CreatePipeline(in copy));
        }

        public void DestroyPipeline(GpuPipelineHandle handle) => Track(() => _inner.DestroyPipeline(handle));

        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default)
        {
            byte[]? copy = initialData.IsEmpty ? null : initialData.ToArray();
            return Track(() => _inner.CreateBuffer(usage, sizeBytes, copy));
        }

        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data)
        {
            byte[] copy = data.ToArray();
            Track(() => _inner.UpdateBuffer(handle, offsetBytes, copy));
        }

        public void DestroyBuffer(GpuBufferHandle handle) => Track(() => _inner.DestroyBuffer(handle));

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
            if (Interlocked.Increment(ref _activeCalls) > 1)
            {
                Interlocked.Increment(ref _overlapViolations);
            }

            try
            {
                _inner.ExecuteViewportPass(handle, commands, inlineUniformBytes, clearR, clearG, clearB, clearA, clearDepth, loadOp, depthLoadOp);
            }
            finally
            {
                Interlocked.Decrement(ref _activeCalls);
            }
        }
    }
}
