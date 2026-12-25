namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuContext : INativeTextContext
{
    /// <inheritdoc />
    nint INativeTextContext.AcquireTextContext()
    {
        if (_handle != 0)
        {
            SyncRegisteredFontsIfNeeded();
        }

        return _handle;
    }
}
