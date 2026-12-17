namespace Ravia;

public sealed unsafe partial class GpuViewportManager
{
    internal GpuComputePipelineHandle CreateComputePipelineLocked(
        IGpuViewportBackend backend,
        in GpuComputePipelineDescriptor descriptor)
    {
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
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }
}
