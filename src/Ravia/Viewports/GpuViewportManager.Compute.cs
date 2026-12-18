namespace Ravia;

public sealed unsafe partial class GpuViewportManager
{
    /// <summary>
    /// Atomically reads and resets the count of WGSL compute dispatches executed since the last call
    /// (zero-GC telemetry hook consumed by <c>Ravia.Diagnostics</c>).
    /// </summary>
    public uint ExchangeFrameComputeDispatches() =>
        (uint)Interlocked.Exchange(ref _frameComputeDispatches, 0);

    internal bool SupportsComputeLocked(IGpuViewportBackend backend)
    {
        if ((_activeCapabilities & RenderCapabilities.ComputeShaders) == 0)
        {
            return false;
        }

        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.SupportsCompute;
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal GpuComputePipelineHandle CreateComputePipelineLocked(
        IGpuViewportBackend backend,
        in GpuComputePipelineDescriptor descriptor)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((_activeCapabilities & RenderCapabilities.ComputeShaders) == 0)
        {
            throw new NotSupportedException(
                "WGSL compute pipelines are disabled because RenderCapabilities.ComputeShaders is not enabled.");
        }

        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.CreateComputePipeline(in descriptor);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal void DestroyComputePipelineLocked(
        IGpuViewportBackend backend,
        GpuComputePipelineHandle handle)
    {
        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend.DestroyComputePipeline(handle);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }

    internal void DispatchComputeLocked(
        IGpuViewportBackend backend,
        in GpuComputeDispatchCommand command)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if ((_activeCapabilities & RenderCapabilities.ComputeShaders) == 0)
        {
            throw new NotSupportedException(
                "WGSL compute dispatches are disabled because RenderCapabilities.ComputeShaders is not enabled.");
        }

        if (_commandCount > 0)
        {
            throw new InvalidOperationException(
                "DispatchCompute cannot be called after Draw or DrawIndexed commands in the same viewport pass because draws are batched until Render returns. Record compute dispatches before draw commands.");
        }

        GpuComputeDispatchCommand forwarded = command;
        ReadOnlySpan<byte> uniformSlice = ReadOnlySpan<byte>.Empty;
        if (forwarded.UniformLength > 0u)
        {
            ulong end = (ulong)forwarded.UniformOffset + forwarded.UniformLength;
            if (end > (ulong)_uniformLength)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(command),
                    "Compute dispatch uniform slice exceeds the staged inline uniform slab length.");
            }

            uniformSlice = new ReadOnlySpan<byte>(_uniformSlab + forwarded.UniformOffset, (int)forwarded.UniformLength);
            forwarded.UniformOffset = 0u;
        }
        else
        {
            forwarded.UniformOffset = 0u;
        }

        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            backend.DispatchCompute(in forwarded, uniformSlice);
            Interlocked.Increment(ref _frameComputeDispatches);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }
}
