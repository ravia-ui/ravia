namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuSurface
{
    /// <summary>
    /// Returns <c>true</c> when this swapchain was configured with <c>Rgba16Float</c> Extended Dynamic
    /// Range (Apple EDR) via <see cref="RaviaSurfaceFlags.EnableEdr"/>.
    /// </summary>
    public bool IsEdrActive
    {
        get
        {
            lock (_nativeLock)
            {
                byte active = 0;
                RaviaStatus status = NativeMethods.SurfaceIsEdrActive(GetHandle(), &active);
                RaviaNativeException.ThrowIfFailed("ravia_surface_is_edr_active", status);
                return active != 0;
            }
        }
    }

    /// <inheritdoc />
    public bool SupportsCompute
    {
        get
        {
            lock (_nativeLock)
            {
                return GpuViewportBackendHelpers.SupportsCompute(GetHandle(), isSurface: true);
            }
        }
    }

    /// <inheritdoc />
    public GpuComputePipelineHandle CreateComputePipeline(in GpuComputePipelineDescriptor descriptor)
    {
        lock (_nativeLock)
        {
            return GpuViewportBackendHelpers.CreateComputePipeline(GetHandle(), isSurface: true, in descriptor);
        }
    }

    /// <inheritdoc />
    public void DestroyComputePipeline(GpuComputePipelineHandle handle)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.DestroyComputePipeline(GetHandle(), isSurface: true, handle);
        }
    }

    /// <inheritdoc />
    public void DispatchCompute(in GpuComputeDispatchCommand command, ReadOnlySpan<byte> inlineUniformBytes)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.DispatchCompute(GetHandle(), isSurface: true, in command, inlineUniformBytes);
        }
    }
}
