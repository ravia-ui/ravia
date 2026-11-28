namespace Ravia.Gpu;

/// <summary>
/// Live native GPU swapchain surface (<c>Bgra8Unorm</c>, <c>desired_maximum_frame_latency = 1</c>).
/// </summary>
public sealed unsafe class RaviaGpuSurface : IDisposable
{
    private nint _handle;

    /// <summary>Creates a GPU swapchain surface attached to a native OS handle.</summary>
    public RaviaGpuSurface(in RaviaSurfaceDesc desc)
    {
        RaviaSurfaceDesc local = desc;
        nint handle = 0;
        RaviaStatus status = NativeMethods.SurfaceCreate(&local, &handle);
        RaviaNativeException.ThrowIfFailed("ravia_surface_create", status);
        _handle = handle;
    }

    /// <summary>Reconfigures swapchain dimensions after a window resize or DPI change.</summary>
    public void Resize(uint physicalWidth, uint physicalHeight)
    {
        RaviaStatus status = NativeMethods.SurfaceResize(GetHandle(), physicalWidth, physicalHeight);
        RaviaNativeException.ThrowIfFailed("ravia_surface_resize", status);
    }

    /// <summary>Switches between VSync (<see cref="RaviaPresentMode.FifoVsync"/>) and unthrottled presentation.</summary>
    public void SetPresentMode(RaviaPresentMode presentMode)
    {
        RaviaStatus status = NativeMethods.SurfaceSetPresentMode(GetHandle(), presentMode);
        RaviaNativeException.ThrowIfFailed("ravia_surface_set_present_mode", status);
    }

    /// <summary>Updates the GPU <see cref="ThemePalette"/> uniform buffer in O(1) without relayout.</summary>
    public void SetTheme(in ThemePalette palette)
    {
        ThemePalette copy = palette;
        RaviaStatus status = NativeMethods.SurfaceSetTheme(GetHandle(), &copy);
        RaviaNativeException.ThrowIfFailed("ravia_surface_set_theme", status);
    }

    /// <summary>
    /// Computes Flexbox layout, writes back <see cref="LayoutBox"/> bounds to <paramref name="arena"/>,
    /// and presents a single-pass GPU frame with 0 managed GC allocations.
    /// </summary>
    public RaviaRenderStats RenderFrame(RaviaGpuContext context, FrameArena arena)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        FramePacket packet = arena.BuildPacket();
        RaviaRenderStats stats = default;
        RaviaStatus status = NativeMethods.SurfaceRenderFrame(GetHandle(), context.Handle, &packet, &stats);
        RaviaNativeException.ThrowIfFailed("ravia_surface_render_frame", status);
        return stats;
    }

    /// <summary>Re-presents cached GPU instances with the current <see cref="ThemePalette"/> UBO (zero relayout).</summary>
    public RaviaRenderStats RedrawCached()
    {
        RaviaRenderStats stats = default;
        RaviaStatus status = NativeMethods.SurfaceRedrawCached(GetHandle(), &stats);
        RaviaNativeException.ThrowIfFailed("ravia_surface_redraw_cached", status);
        return stats;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        nint handle = _handle;
        if (handle != 0)
        {
            _handle = 0;
            _ = NativeMethods.SurfaceDestroy(handle);
        }
    }

    private nint GetHandle()
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        return _handle;
    }
}
