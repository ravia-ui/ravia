namespace Ravia.Tests;

/// <summary>Helpers of the <c>M6a1ExternalTextureHostTests</c> cases, used by more than one suite.</summary>
internal static class M6a1ExternalTextureHostTestsSupport
{
    internal sealed class FakeRejectingViewportBackend : IGpuViewportBackend
    {
        private uint _nextHandle = 1;

        public void SetViewportBudget(ulong maxBytes) { }
        public GpuViewportHandle CreateViewport(in GpuViewportOptions options) => new(_nextHandle++, 1u);
        public void ResizeViewport(GpuViewportHandle handle, uint physicalWidth, uint physicalHeight) { }
        public void DestroyViewport(GpuViewportHandle handle) { }
        public void PurgeViewports(bool aggressive) { }
        public GpuViewportStats GetViewportStats() => default;
        public GpuPipelineHandle CreatePipeline(in GpuPipelineDescriptor descriptor) => default;
        public void DestroyPipeline(GpuPipelineHandle handle) { }
        public GpuBufferHandle CreateBuffer(GpuBufferUsage usage, uint sizeBytes, ReadOnlySpan<byte> initialData = default) => default;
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

        public bool TryImportAppleIoSurface(
            GpuViewportHandle handle,
            nint ioSurfaceRef,
            uint expectedWidth,
            uint expectedHeight,
            GpuViewportFlags flags,
            nint releaseCallback = 0,
            nint releaseContext = 0) => false;
    }

    internal static byte[] CreateSolidRgba(int width, int height, byte r, byte g, byte b, byte a)
    {
        byte[] data = new byte[width * height * 4];
        for (int i = 0; i < data.Length; i += 4)
        {
            data[i] = r;
            data[i + 1] = g;
            data[i + 2] = b;
            data[i + 3] = a;
        }

        return data;
    }
}
