namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuSurface
{
    /// <inheritdoc />
    public bool SupportsNativeProducers => true;

    /// <inheritdoc />
    public bool TryAttachNativeProducer(
        GpuViewportHandle handle,
        GpuNativeProducerKind kind,
        in GpuNativeProducerArgs args)
    {
        lock (_nativeLock)
        {
            return GpuViewportBackendHelpers.TryAttachProducer(GetHandle(), isSurface: true, handle, kind, in args);
        }
    }

    /// <inheritdoc />
    public void RenderNativeProducer(GpuViewportHandle handle, float dpiScale)
    {
        lock (_nativeLock)
        {
            GpuViewportBackendHelpers.RenderProducer(GetHandle(), isSurface: true, handle, dpiScale);
        }
    }
}
