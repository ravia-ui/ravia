namespace Ravia.Gpu;

/// <summary>
/// Reusable native Flexbox layout and glyph-atlas context (<c>ravia_native::RaviaContext</c>).
/// </summary>
/// <remarks>
/// Allocate once per UI thread and reuse across all frames for 0 steady-state GC and Rust heap allocations.
/// </remarks>
public sealed unsafe class RaviaGpuContext : ITextMetricsProvider, IDisposable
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
    public float MeasureCaretX(
        ReadOnlySpan<byte> utf8Text,
        int byteIndex,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        if (utf8Text.IsEmpty || byteIndex <= 0)
        {
            return 0f;
        }

        nint handle = Handle;
        uint clampedIndex = (uint)Math.Clamp(byteIndex, 0, utf8Text.Length);
        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        float caretX = 0f;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextMeasureCaretX(
                handle,
                ptr,
                (uint)utf8Text.Length,
                clampedIndex,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                &caretX);
            RaviaNativeException.ThrowIfFailed("ravia_text_measure_caret_x", status);
        }

        return caretX;
    }

    /// <inheritdoc />
    public int HitTestX(
        ReadOnlySpan<byte> utf8Text,
        float logicalX,
        float fontSize,
        float lineHeight,
        ushort fontWeight,
        float dpiScale)
    {
        if (utf8Text.IsEmpty || !float.IsFinite(logicalX) || logicalX <= 0f)
        {
            return 0;
        }

        nint handle = Handle;
        float safeDpi = float.IsFinite(dpiScale) && dpiScale > 0f ? dpiScale : 1f;
        uint byteIndex = 0;
        fixed (byte* ptr = utf8Text)
        {
            RaviaStatus status = NativeMethods.TextHitTestX(
                handle,
                ptr,
                (uint)utf8Text.Length,
                logicalX,
                fontSize,
                lineHeight,
                fontWeight,
                safeDpi,
                &byteIndex);
            RaviaNativeException.ThrowIfFailed("ravia_text_hit_test_x", status);
        }

        return (int)Math.Min(byteIndex, (uint)utf8Text.Length);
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
