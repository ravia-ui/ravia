namespace Ravia.Gpu;

public sealed unsafe partial class RaviaHeadlessRenderer
{
    /// <inheritdoc />
    public bool SupportsCompute
    {
        get
        {
            lock (_nativeLock)
            {
                return GpuViewportBackendHelpers.SupportsCompute(GetHandle(), isSurface: false);
            }
        }
    }

    /// <inheritdoc />
    public GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor)
    {
        lock (_nativeLock)
        {
            return GpuViewportBackendHelpers.CreateComputePipeline(GetHandle(), isSurface: false, in descriptor);
        }
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(GpuComputePipelineHandle handle)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.DestroyComputePipeline(GetHandle(), isSurface: false, handle);
        }
    }

    /// <inheritdoc />
    public void DispatchCompute(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.DispatchCompute(GetHandle(), isSurface: false, in command, inlineUniformBytes);
        }
    }
}
