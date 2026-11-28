namespace Ravia.Gpu;

/// <summary>
/// Reusable native Flexbox layout and glyph-atlas context (<c>ravia_native::RaviaContext</c>).
/// </summary>
/// <remarks>
/// Allocate once per UI thread and reuse across all frames for 0 steady-state GC and Rust heap allocations.
/// </remarks>
public sealed unsafe class RaviaGpuContext : IDisposable
{
    private nint _handle;

    /// <summary>Creates a new native layout and typography context.</summary>
    public RaviaGpuContext()
    {
        nint handle = 0;
        RaviaStatus status = NativeMethods.ContextCreate(&handle);
        RaviaNativeException.ThrowIfFailed("ravia_context_create", status);
        _handle = handle;
    }

    /// <summary>Raw opaque native pointer.</summary>
    internal nint Handle
    {
        get
        {
            ObjectDisposedException.ThrowIf(_handle == 0, this);
            return _handle;
        }
    }

    /// <summary>
    /// Computes Flexbox layout for the active frame in <paramref name="arena"/> and writes global
    /// logical <see cref="LayoutBox"/> bounds back into the active half-arena with 0 GC allocations.
    /// </summary>
    public RaviaStatus TryComputeLayout(FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(arena);
        nint handle = Handle;
        FramePacket packet = arena.BuildPacket();
        return NativeMethods.LayoutCompute(handle, &packet);
    }

    /// <summary>
    /// Computes Flexbox layout for the active frame in <paramref name="arena"/>, throwing
    /// <see cref="RaviaNativeException"/> on failure.
    /// </summary>
    public void ComputeLayout(FrameArena arena)
    {
        RaviaStatus status = TryComputeLayout(arena);
        RaviaNativeException.ThrowIfFailed("ravia_layout_compute", status);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        nint handle = _handle;
        if (handle != 0)
        {
            _handle = 0;
            _ = NativeMethods.ContextDestroy(handle);
        }
    }
}
