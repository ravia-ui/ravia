using Ravia.Host;
using Ravia.Three.Tests.Rendering;
using Xunit;

namespace Ravia.Three.Tests;

/// <summary>
/// F0b: a <see cref="ThreeRenderer"/> attached as a <see cref="GpuNativeProducerKind.Three"/> producer renders
/// through <see cref="GpuViewportManager"/> on the headless backend of the unified native engine.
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

    private sealed class Harness(IGpuViewport viewport) : IDisposable
    {
        private readonly HeadlessHarness _inner = new(viewport, Size, Size);

        public byte[] Pixels => _inner.Pixels;

        public FrameLoopController Controller => _inner.Controller;

        public void Dispose() => _inner.Dispose();
    }
}
