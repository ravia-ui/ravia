namespace Ravia;

public sealed unsafe partial class GpuViewportManager
{
    internal bool AttachNativeProducerLocked(
        IGpuViewportBackend backend,
        GpuViewportHandle handle,
        GpuNativeProducerKind kind,
        in GpuNativeProducerArgs args)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!backend.SupportsNativeProducers || !handle.IsValid)
        {
            return false;
        }

        SharedBackendPeers? peers = GetSharedBackendPeers(backend);
        peers?.EnterBackendLock();
        try
        {
            return backend.TryAttachNativeProducer(handle, kind, in args);
        }
        finally
        {
            peers?.ExitBackendLock();
        }
    }
}
