using Xunit;

namespace Ravia.Runtime.Tests.Viewports;

/// <summary>
/// M10.0 (F0a) pre-wave seams: 4× MSAA viewports and native viewport producers through
/// <see cref="GpuViewportManager"/> on the headless backend.
/// </summary>
public sealed class GpuViewportM10PrewaveTests
{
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
