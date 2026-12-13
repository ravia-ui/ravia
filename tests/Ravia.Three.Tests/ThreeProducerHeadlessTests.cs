using Ravia.Gpu;
using Ravia.Host;
using Xunit;

namespace Ravia.Three.Tests;

/// <summary>
/// F0b: a <see cref="ThreeRenderer"/> attached as a <see cref="GpuNativeProducerKind.Three"/> producer renders
/// through <see cref="GpuViewportManager"/> on the headless backend of the three-flavour engine.
/// </summary>
public sealed class ThreeProducerHeadlessTests
{
    private const int Size = 32;

    [Theory]
    [InlineData(1u)]
    [InlineData(4u)]
    public void ThreeProducer_RendersClearColor_AndFollowsSetClearColor(uint sampleCount)
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        using (renderer)
        {
            renderer.SetClearColor(0f, 0f, 1f, 1f);
            var viewport = new ThreeViewport(renderer, new GpuViewportOptions(sampleCount: sampleCount));
            using var harness = new Harness(viewport);
            _ = harness.Controller.StepIfDirty();
            Assert.True(viewport.LastAttachResult);
            Assert.Equal(1, viewport.AttachCount);
            Assert.Equal(sampleCount, viewport.LastSampleCount);
            Assert.Equal([0, 0, 255, 255], harness.Pixels[..4]);

            renderer.SetClearColor(1f, 0f, 0f, 1f);
            viewport.Invalidate();
            _ = harness.Controller.StepIfDirty();
            Assert.Equal(1, viewport.AttachCount);
            Assert.Equal([255, 0, 0, 255], harness.Pixels[..4]);
        }
    }

    [Fact]
    public void ThreeProducer_IsExclusive_PerRenderer()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        using (renderer)
        {
            var first = new ThreeViewport(renderer, GpuViewportOptions.Default);
            using var firstHarness = new Harness(first);
            _ = firstHarness.Controller.StepIfDirty();
            Assert.True(first.LastAttachResult);

            var second = new ThreeViewport(renderer, GpuViewportOptions.Default);
            using var secondHarness = new Harness(second);
            _ = secondHarness.Controller.StepIfDirty();
            Assert.False(second.LastAttachResult);
        }
    }

    [Fact]
    public void ThreeProducer_KeepsRendering_AfterRendererDispose()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        renderer.SetClearColor(0f, 1f, 0f, 1f);
        var viewport = new ThreeViewport(renderer, GpuViewportOptions.Default);
        using var harness = new Harness(viewport);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal([0, 255, 0, 255], harness.Pixels[..4]);

        renderer.Dispose();
        harness.Pixels.AsSpan().Clear();
        viewport.Invalidate();
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(1, viewport.AttachCount);
        Assert.Equal([0, 255, 0, 255], harness.Pixels[..4]);
    }

    [Fact]
    public void ThreeProducer_TryAttachAfterDispose_Throws()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        renderer.Dispose();
        var viewport = new ThreeViewport(renderer, GpuViewportOptions.Default) { CatchDisposed = true };
        using var harness = new Harness(viewport);
        _ = harness.Controller.StepIfDirty();
        Assert.Equal(1, viewport.DisposedAttempts);
        Assert.Equal(0, viewport.AttachCount);
    }

    [Fact]
    public void ThreeProducer_DisposeRacingAttach_NeverCrashes()
    {
        for (int i = 0; i < 25; i++)
        {
            Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
            var viewport = new ThreeViewport(renderer, GpuViewportOptions.Default) { CatchDisposed = true };
            using var harness = new Harness(viewport);
            using var go = new ManualResetEventSlim();
            var disposer = new Thread(() =>
            {
                go.Wait();
                renderer.Dispose();
            });
            disposer.Start();
            go.Set();
            _ = harness.Controller.StepIfDirty();
            disposer.Join();

            // Either the attach won (and the producer keeps the renderer alive) or it saw the disposed handle.
            Assert.Equal(1, viewport.AttachCount + viewport.DisposedAttempts);
            viewport.Invalidate();
            _ = harness.Controller.StepIfDirty();
        }
    }

    [Fact]
    public void ThreeProducer_SteadyStateFrames_AllocateNothing()
    {
        Assert.True(ThreeRenderer.TryCreate(out ThreeRenderer? renderer));
        using (renderer)
        {
            var viewport = new ThreeViewport(renderer, new GpuViewportOptions(sampleCount: 4));
            using var harness = new Harness(viewport);
            _ = harness.Controller.StepIfDirty();
            for (int i = 0; i < 3; i++)
            {
                renderer.SetClearColor(0f, 0f, 1f, 1f);
                viewport.Invalidate();
                _ = harness.Controller.StepIfDirty();
            }

            int rendersBefore = viewport.RenderCount;
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 100; i++)
            {
                renderer.SetClearColor((i & 1) == 0 ? 1f : 0f, 0f, 1f, 1f);
                viewport.Invalidate();
                _ = harness.Controller.StepIfDirty();
            }

            long delta = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.Equal(0L, delta);
            Assert.Equal(1, viewport.AttachCount);
            Assert.Equal(rendersBefore + 100, viewport.RenderCount);
        }
    }

    private sealed class ThreeViewport(ThreeRenderer renderer, GpuViewportOptions options) : IGpuViewport
    {
        private IGpuViewportInvalidationHost? _host;

        public GpuViewportOptions Options => options;

        public bool CatchDisposed { get; init; }

        public int AttachCount { get; private set; }

        public int DisposedAttempts { get; private set; }

        public int RenderCount { get; private set; }

        public bool LastAttachResult { get; private set; }

        public uint LastSampleCount { get; private set; }

        public void AttachInvalidationHost(IGpuViewportInvalidationHost? host) => _host = host;

        public void Invalidate() => _host?.RequestRedraw();

        public void Render(ref GpuViewportRenderContext context)
        {
            RenderCount++;
            LastSampleCount = context.SampleCount;
            if (!context.IsNativeProducerAttached)
            {
                try
                {
                    LastAttachResult = renderer.TryAttach(ref context);
                }
                catch (ObjectDisposedException) when (CatchDisposed)
                {
                    DisposedAttempts++;
                    context.Clear(0f, 0f, 0f, 1f);
                    return;
                }

                if (!LastAttachResult)
                {
                    context.Clear(0f, 0f, 0f, 1f);
                    return;
                }

                AttachCount++;
            }

            context.RenderNativeProducer();
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly FrameArena _arena = new();
        private readonly RaviaGpuContext _gpu = new();

        public Harness(IGpuViewport viewport)
        {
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

    private sealed class SingleViewportRoot(IGpuViewport viewport) : RaviaComponent
    {
        public override void Render(scoped ref FrameBuilder b, ComponentId selfId)
        {
            Style vpStyle = Style.Default with
            {
                Width = Dimension.Percent(100f),
                Height = Dimension.Percent(100f),
            };
            b.OpenGpuViewport(in vpStyle, viewport, selfId.Value, 10u);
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
}
