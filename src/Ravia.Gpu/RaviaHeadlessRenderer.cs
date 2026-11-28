namespace Ravia.Gpu;

/// <summary>
/// Deterministic offscreen <c>Rgba8Unorm</c> GPU renderer sharing the exact single-pass pipeline
/// as <see cref="RaviaGpuSurface"/> for headless CI tests and fallback smoke checks.
/// </summary>
public sealed unsafe class RaviaHeadlessRenderer : IDisposable
{
    private nint _handle;

    /// <summary>Creates an offscreen GPU renderer of <paramref name="width"/> × <paramref name="height"/> physical pixels.</summary>
    public RaviaHeadlessRenderer(uint width, uint height)
    {
        nint handle = 0;
        RaviaStatus status = NativeMethods.HeadlessCreate(width, height, &handle);
        RaviaNativeException.ThrowIfFailed("ravia_headless_create", status);
        Width = width;
        Height = height;
        _handle = handle;
    }

    /// <summary>Offscreen render target width in physical pixels.</summary>
    public uint Width { get; }

    /// <summary>Offscreen render target height in physical pixels.</summary>
    public uint Height { get; }

    /// <summary>Required RGBA8 readback buffer size in bytes (<c>Width × Height × 4</c>).</summary>
    public int RequiredBufferLength => checked((int)(Width * Height * 4));

    /// <summary>
    /// Computes layout, renders the active <paramref name="arena"/> frame using the previously set
    /// <see cref="ThemePalette"/> UBO (0 redundant UBO uploads), and optionally reads back <c>Rgba8Unorm</c>.
    /// </summary>
    public RaviaRenderStats RenderFrame(
        RaviaGpuContext context,
        FrameArena arena,
        Span<byte> rgbaOutput = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        FramePacket packet = arena.BuildPacket();
        RaviaRenderStats stats = default;

        fixed (byte* dstPtr = rgbaOutput)
        {
            RaviaStatus status = NativeMethods.HeadlessRenderRgba8(
                GetHandle(),
                context.Handle,
                &packet,
                null,
                rgbaOutput.IsEmpty ? null : dstPtr,
                (uint)rgbaOutput.Length,
                &stats);
            RaviaNativeException.ThrowIfFailed("ravia_headless_render_rgba8", status);
        }

        return stats;
    }

    /// <summary>
    /// Computes layout, uploads <paramref name="palette"/>, renders the active <paramref name="arena"/>
    /// frame in 1 pass, and copies <c>Rgba8Unorm</c> pixels into <paramref name="rgbaOutput"/>.
    /// </summary>
    public RaviaRenderStats RenderFrame(
        RaviaGpuContext context,
        FrameArena arena,
        in ThemePalette palette,
        Span<byte> rgbaOutput = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(arena);
        FramePacket packet = arena.BuildPacket();
        ThemePalette localPalette = palette;
        RaviaRenderStats stats = default;

        fixed (byte* dstPtr = rgbaOutput)
        {
            RaviaStatus status = NativeMethods.HeadlessRenderRgba8(
                GetHandle(),
                context.Handle,
                &packet,
                &localPalette,
                rgbaOutput.IsEmpty ? null : dstPtr,
                (uint)rgbaOutput.Length,
                &stats);
            RaviaNativeException.ThrowIfFailed("ravia_headless_render_rgba8", status);
        }

        return stats;
    }

    /// <summary>
    /// Updates the <see cref="ThemePalette"/> UBO in O(1), re-renders cached GPU instances with zero
    /// relayout, and optionally reads back <c>Rgba8Unorm</c> pixels.
    /// </summary>
    public RaviaRenderStats SetThemeAndRedraw(in ThemePalette palette, Span<byte> rgbaOutput = default)
    {
        ThemePalette localPalette = palette;
        RaviaRenderStats stats = default;

        fixed (byte* dstPtr = rgbaOutput)
        {
            RaviaStatus status = NativeMethods.HeadlessSetThemeAndRedrawRgba8(
                GetHandle(),
                &localPalette,
                rgbaOutput.IsEmpty ? null : dstPtr,
                (uint)rgbaOutput.Length,
                &stats);
            RaviaNativeException.ThrowIfFailed("ravia_headless_set_theme_and_redraw_rgba8", status);
        }

        return stats;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        nint handle = _handle;
        if (handle != 0)
        {
            _handle = 0;
            _ = NativeMethods.HeadlessDestroy(handle);
        }
    }

    private nint GetHandle()
    {
        ObjectDisposedException.ThrowIf(_handle == 0, this);
        return _handle;
    }
}
