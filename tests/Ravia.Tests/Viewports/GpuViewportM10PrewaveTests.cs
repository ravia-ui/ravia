using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Tests.Viewports;

/// <summary>
/// M10.0 (F0a) pre-wave seams: 4× MSAA viewports and native viewport producers through
/// <see cref="GpuViewportManager"/> on the headless backend.
/// </summary>
public sealed class GpuViewportM10PrewaveTests
{
    private const int Size = 32;

    private const string DiagonalWgsl = """
        @vertex fn vs_main(@builtin(vertex_index) idx: u32) -> @builtin(position) vec4<f32> {
            var p = array<vec2<f32>, 3>(vec2(-1.0, -1.0), vec2(1.0, -1.0), vec2(-1.0, 1.0));
            return vec4<f32>(p[idx], 0.5, 1.0);
        }
        @fragment fn fs_main() -> @location(0) vec4<f32> { return vec4<f32>(1.0, 0.0, 0.0, 1.0); }
        """;

    [Theory]
    [InlineData(1u, 0)]
    [InlineData(4u, 16)]
    public void MsaaViewport_ResolvesAntiAliasedEdges_ThroughManager(uint sampleCount, int minBlended)
    {
        using var harness = new Harness(new DiagonalViewport(new GpuViewportOptions(sampleCount: sampleCount)));
        _ = harness.Controller.StepIfDirty();

        int blended = 0;
        for (int i = 0; i < harness.Pixels.Length; i += 4)
        {
            if (harness.Pixels[i] is > 30 and < 225)
            {
                blended++;
            }
        }

        Assert.Equal(sampleCount, ((DiagonalViewport)harness.Viewport).ObservedSampleCount);
        if (minBlended == 0)
        {
            Assert.Equal(0, blended);
        }
        else
        {
            Assert.True(blended >= minBlended, $"expected anti-aliased edge pixels, got {blended}");
        }
    }

    [Theory]
    [InlineData(1u, GpuViewportDepthFormat.None)]
    [InlineData(1u, GpuViewportDepthFormat.Depth24Plus)]
    [InlineData(4u, GpuViewportDepthFormat.None)]
    [InlineData(4u, GpuViewportDepthFormat.Depth24Plus)]
    public void EstimateSlotBytes_MatchesNativeResidentBytes(uint sampleCount, GpuViewportDepthFormat depth)
    {
        using var headless = new RaviaHeadlessRenderer(Size, Size);
        var options = new GpuViewportOptions(depth, sampleCount);
        GpuViewportHandle handle = headless.CreateViewport(in options);
        headless.ResizeViewport(handle, 24, 40);
        Assert.Equal(
            GpuViewportManager.EstimateSlotBytes(24, 40, in options),
            headless.GetViewportStats().ResidentBytes);
        Assert.Equal(0UL, GpuViewportManager.EstimateSlotBytes(24, 40, new GpuViewportOptions(flags: GpuViewportFlags.ExternalBacking)));
        headless.DestroyViewport(handle);
    }

    [Fact]
    public void DirectBackend_PipelineSampleCount_DefaultsToOne_AndMismatchFails()
    {
        using var headless = new RaviaHeadlessRenderer(Size, Size);
        GpuViewportHandle msaa = headless.CreateViewport(new GpuViewportOptions(sampleCount: 4));
        headless.ResizeViewport(msaa, Size, Size);
        GpuPipelineHandle single = headless.CreatePipeline(GpuPipelineDescriptor.Fullscreen(DiagonalWgsl));

        var cmd = new GpuDrawCommand { Pipeline = single, VertexOrIndexCount = 3, InstanceCount = 1 };
        RaviaNativeException ex = Assert.Throws<RaviaNativeException>(() => headless.ExecuteViewportPass(
            msaa, [cmd], default, 0f, 0f, 0f, 1f, 1f, GpuLoadOp.Clear, GpuDepthLoadOp.None));
        Assert.Equal(RaviaStatus.InvalidArgument, ex.Status);

        RaviaNativeException bad = Assert.Throws<RaviaNativeException>(() => headless.CreatePipeline(
            GpuPipelineDescriptor.Fullscreen(DiagonalWgsl) with { SampleCount = 2 }));
        Assert.Equal(RaviaStatus.InvalidArgument, bad.Status);
        RaviaNativeException external = Assert.Throws<RaviaNativeException>(() => headless.CreateViewport(
            new GpuViewportOptions(sampleCount: 4, flags: GpuViewportFlags.ExternalBacking)));
        Assert.Equal(RaviaStatus.InvalidArgument, external.Status);
    }

    [Fact]
    public void ClearProducer_RendersThroughManager_WithZeroSteadyStateAllocations()
    {
        var viewport = new ClearProducerViewport(new GpuViewportOptions(sampleCount: 4));
        using var harness = new Harness(viewport);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(1, viewport.AttachCount);
        Assert.Equal([0, 255, 0, 255], harness.Pixels[..4]);

        // Warm the cached-redraw path, then measure 100 producer-only redraws.
        for (int i = 0; i < 3; i++)
        {
            viewport.Invalidate();
            _ = harness.Controller.StepIfDirty();
        }

        int rendersBefore = viewport.RenderCount;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            viewport.Invalidate();
            _ = harness.Controller.StepIfDirty();
        }

        long delta = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0L, delta);
        Assert.Equal(1, viewport.AttachCount);
        Assert.Equal(rendersBefore + 100, viewport.RenderCount);
    }

    [Fact]
    public void Producer_FailedAttach_IsRetriedOnTheNextFrame()
    {
        var viewport = new RetryViewport();
        using var harness = new Harness(viewport);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(1, viewport.Attempts);
        Assert.False(viewport.Attached);

        viewport.Invalidate();
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(2, viewport.Attempts);
        Assert.True(viewport.Attached);
        Assert.Equal([0, 0, 255, 255], harness.Pixels[..4]);

        // Once attached, later frames do not attach again.
        viewport.Invalidate();
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(2, viewport.Attempts);
    }

    [Fact]
    public void ClearProducer_ReattachesAfterDeviceLoss_Rebind_AndOptionsChange()
    {
        var viewport = new ClearProducerViewport(new GpuViewportOptions(sampleCount: 4));
        using var harness = new Harness(viewport);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(1, viewport.AttachCount);

        // Resize-only and purge keep the native attachment.
        harness.Manager.PurgeTextures(aggressive: true);
        viewport.Invalidate();
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(1, viewport.AttachCount);

        harness.Manager.NotifyDeviceLost();
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(2, viewport.AttachCount);

        using var second = new RaviaHeadlessRenderer(Size, Size);
        harness.Manager.RebindBackend(second);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(3, viewport.AttachCount);
        harness.Manager.RebindBackend(harness.Headless);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(4, viewport.AttachCount);

        viewport.CurrentOptions = new GpuViewportOptions(sampleCount: 1);
        viewport.Invalidate();
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(5, viewport.AttachCount);
        Assert.Equal(1u, viewport.LastSampleCount);
        Assert.Equal([0, 255, 0, 255], harness.Pixels[..4]);
    }

    [Fact]
    public void Producer_RejectedAttach_ReturnsFalse_AndMisuseThrows()
    {
        var viewport = new ProbeViewport();
        using var harness = new Harness(viewport);
        _ = harness.Controller.StepIfDirty();

        // Three without the native feature (or with a null handle) is rejected, not thrown.
        Assert.False(viewport.ThreeAttachResult);
        Assert.False(viewport.AttachedAfterFailure);
        Assert.IsType<InvalidOperationException>(viewport.RenderWithoutAttach);
        Assert.IsType<InvalidOperationException>(viewport.RenderAfterDraw);
        Assert.IsType<InvalidOperationException>(viewport.RenderAfterClear);
        Assert.IsType<InvalidOperationException>(viewport.PreserveOnMsaa);
        Assert.True(viewport.DetachResult);
        Assert.False(viewport.AttachedAfterDetach);

        // Drawing after RenderNativeProducer is caught when the pass is submitted.
        var mixer = new DrawAfterProducerViewport();
        using var mixHarness = new Harness(mixer);
        _ = Assert.Throws<InvalidOperationException>(() => mixHarness.Controller.StepIfDirty());
    }

    [Fact]
    public void BackendWithoutProducerSupport_UsesDefaultInterfaceMembers()
    {
        foreach (uint bad in new uint[] { 2, 3, 8 })
        {
            _ = Assert.Throws<ArgumentOutOfRangeException>(() => new GpuViewportOptions(sampleCount: bad));
        }

        Assert.Equal(1u, new GpuViewportOptions(sampleCount: 0).SampleCount);

        IGpuViewportBackend backend = new NoProducerBackend();
        Assert.False(backend.SupportsNativeProducers);
        Assert.False(backend.TryAttachNativeProducer(default, GpuNativeProducerKind.Clear, GpuNativeProducerArgs.FromClear(0f, 0f, 0f, 1f)));
        _ = Assert.Throws<NotSupportedException>(() => backend.RenderNativeProducer(default, 1f));

        using var manager = new GpuViewportManager(backend);
        Assert.False(manager.AttachNativeProducerLocked(backend, new GpuViewportHandle(1, 1), GpuNativeProducerKind.Clear, default));

        GpuNativeProducerArgs args = GpuNativeProducerArgs.FromHandle(0x1234);
        Assert.Equal(0x1234UL, args.Handle);
        Assert.Equal(0u, args.Flags);
    }

    private sealed class Harness : IDisposable
    {
        private readonly FrameArena _arena = new();
        private readonly RaviaGpuContext _gpu = new();

        public Harness(IGpuViewport viewport)
        {
            Viewport = viewport;
            Headless = new RaviaHeadlessRenderer(Size, Size);
            Manager = new GpuViewportManager(Headless);
            Pixels = new byte[Headless.RequiredBufferLength];
            var scene = new ComponentScene<SingleViewportRoot>(new SingleViewportRoot(viewport));
            scene.AttachViewportManager(Manager);
            Controller = new FrameLoopController(
                scene,
                _arena,
                new ReadbackRenderer(_gpu, Headless, Pixels),
                ViewportMetrics.FromLogical(Size, Size, 1f));
        }

        public IGpuViewport Viewport { get; }
        public RaviaHeadlessRenderer Headless { get; }
        public GpuViewportManager Manager { get; }
        public byte[] Pixels { get; }
        public FrameLoopController Controller { get; }

        public void Dispose()
        {
            Manager.Dispose();
            Headless.Dispose();
            _gpu.Dispose();
            _arena.Dispose();
        }
    }

    private abstract class TestViewport : IGpuViewport
    {
        private IGpuViewportInvalidationHost? _host;

        public virtual GpuViewportOptions Options => GpuViewportOptions.Default;

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;

        public void Invalidate() => _host?.RequestRedraw();

        public abstract void Render(ref GpuViewportRenderContext context);
    }

    private sealed class DiagonalViewport(GpuViewportOptions options) : TestViewport
    {
        private GpuPipelineHandle _pipe;

        public override GpuViewportOptions Options => options;

        public uint ObservedSampleCount { get; private set; }

        public override void Render(ref GpuViewportRenderContext context)
        {
            ObservedSampleCount = context.SampleCount;
            if (!_pipe.IsValid)
            {
                // SampleCount 0 => match the viewport.
                _pipe = context.CreatePipeline(GpuPipelineDescriptor.Fullscreen(DiagonalWgsl));
            }

            context.Clear(0f, 0f, 0f, 1f);
            context.SetPipeline(_pipe);
            context.Draw(3);
        }
    }

    private sealed class ClearProducerViewport(GpuViewportOptions options) : TestViewport
    {
        public GpuViewportOptions CurrentOptions { get; set; } = options;

        public override GpuViewportOptions Options => CurrentOptions;

        public int AttachCount { get; private set; }

        public int RenderCount { get; private set; }

        public uint LastSampleCount { get; private set; }

        public override void Render(ref GpuViewportRenderContext context)
        {
            RenderCount++;
            LastSampleCount = context.SampleCount;
            if (!context.IsNativeProducerAttached)
            {
                Assert.True(context.AttachNativeProducer(
                    GpuNativeProducerKind.Clear,
                    GpuNativeProducerArgs.FromClear(0f, 1f, 0f, 1f)));
                AttachCount++;
            }

            context.RenderNativeProducer();
        }
    }

    private sealed class RetryViewport : TestViewport
    {
        public int Attempts { get; private set; }

        public bool Attached { get; private set; }

        public override void Render(ref GpuViewportRenderContext context)
        {
            if (!context.IsNativeProducerAttached)
            {
                Attempts++;

                // First frame: an invalid Three handle is rejected; the next frame retries with Clear.
                Attached = Attempts == 1
                    ? context.AttachNativeProducer(GpuNativeProducerKind.Three, GpuNativeProducerArgs.FromHandle(0))
                    : context.AttachNativeProducer(GpuNativeProducerKind.Clear, GpuNativeProducerArgs.FromClear(0f, 0f, 1f, 1f));
            }

            if (context.IsNativeProducerAttached)
            {
                context.RenderNativeProducer();
            }
            else
            {
                context.Clear(1f, 0f, 0f, 1f);
            }
        }
    }

    private sealed class ProbeViewport : TestViewport
    {
        private GpuPipelineHandle _pipe;

        public override GpuViewportOptions Options => new(sampleCount: 4);

        public bool ThreeAttachResult { get; private set; } = true;
        public bool AttachedAfterFailure { get; private set; } = true;
        public Exception? RenderWithoutAttach { get; private set; }
        public Exception? RenderAfterDraw { get; private set; }
        public Exception? RenderAfterClear { get; private set; }
        public Exception? PreserveOnMsaa { get; private set; }
        public bool DetachResult { get; private set; }
        public bool AttachedAfterDetach { get; private set; } = true;

        public override void Render(ref GpuViewportRenderContext context)
        {
            ThreeAttachResult = context.AttachNativeProducer(GpuNativeProducerKind.Three, GpuNativeProducerArgs.FromHandle(0));
            AttachedAfterFailure = context.IsNativeProducerAttached;
            RenderWithoutAttach = Capture(ref context, static (ref GpuViewportRenderContext c) => c.RenderNativeProducer());
            PreserveOnMsaa = Capture(ref context, static (ref GpuViewportRenderContext c) => c.PreservePrevious());

            Assert.True(context.AttachNativeProducer(GpuNativeProducerKind.Clear, GpuNativeProducerArgs.FromClear(0f, 0f, 1f, 1f)));
            context.Clear(0f, 0f, 0f, 1f);
            RenderAfterClear = Capture(ref context, static (ref GpuViewportRenderContext c) => c.RenderNativeProducer());
            if (!_pipe.IsValid)
            {
                _pipe = context.CreatePipeline(GpuPipelineDescriptor.Fullscreen(DiagonalWgsl));
            }

            context.SetPipeline(_pipe);
            context.Draw(3);
            RenderAfterDraw = Capture(ref context, static (ref GpuViewportRenderContext c) => c.RenderNativeProducer());

            DetachResult = context.AttachNativeProducer(GpuNativeProducerKind.None, default);
            AttachedAfterDetach = context.IsNativeProducerAttached;
        }

        private delegate void ContextAction(ref GpuViewportRenderContext context);

        private static Exception? Capture(ref GpuViewportRenderContext context, ContextAction action)
        {
            try
            {
                action(ref context);
                return null;
            }
            catch (InvalidOperationException ex)
            {
                return ex;
            }
        }
    }

    private sealed class DrawAfterProducerViewport : TestViewport
    {
        public override void Render(ref GpuViewportRenderContext context)
        {
            Assert.True(context.AttachNativeProducer(GpuNativeProducerKind.Clear, GpuNativeProducerArgs.FromClear(0f, 0f, 0f, 1f)));
            context.RenderNativeProducer();
            context.Draw(3);
        }
    }

    private sealed class SingleViewportRoot(IGpuViewport viewport) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b)
        {
            ComponentId selfId = b.OwnerId;
            Style s = Style.Default with { Width = Dimension.Percent(100f), Height = Dimension.Percent(100f) };
            b.OpenGpuViewport(in s, viewport, selfId.Value, 1u);
            b.CloseGpuViewport();
        }
    }

    private sealed class ReadbackRenderer(RaviaGpuContext ctx, RaviaHeadlessRenderer headless, byte[] pixels) : IFrameRenderer
    {
        private ThemePalette _palette = ThemePalettes.Dark;

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
        }

        public void SetTheme(in ThemePalette palette) => _palette = palette;

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            ctx.ComputeLayout(arena);
            return true;
        }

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

    private sealed class NoProducerBackend : IGpuViewportBackend
    {
        private uint _next;

        public void SetViewportBudget(ulong maxBytes) => _ = maxBytes;
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(++_next, 1);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight)
        {
        }

        public void DestroyViewport(GpuViewportHandle handle)
        {
        }

        public void PurgeViewports(bool aggressive)
        {
        }

        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => new(1, 1);
        public void DestroyPipeline(GpuPipelineHandle handle)
        {
        }

        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => new(1, 1);
        public void UpdateBuffer(GpuBufferHandle handle, uint offsetBytes, ReadOnlySpan<byte> data)
        {
        }

        public void DestroyBuffer(GpuBufferHandle handle)
        {
        }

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
}
