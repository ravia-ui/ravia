namespace Ravia.Gpu;

public sealed unsafe partial class RaviaGpuContext
{
    /// <summary>
    /// Queries lazy OS system-font fallback telemetry (<see cref="RaviaFontFallbackStats"/>) for
    /// this context with <c>0 B</c> managed GC allocations.
    /// </summary>
    /// <returns>
    /// A blittable snapshot of OS query count, loaded fallback faces, negative-cache entries,
    /// mapped file count, and whether lazy OS fallback is enabled.
    /// </returns>
    public RaviaFontFallbackStats GetFontFallbackStats()
    {
        nint handle = Handle;
        RaviaFontFallbackStats stats = default;
        RaviaStatus status = NativeMethods.FontGetFallbackStats(handle, &stats);
        RaviaNativeException.ThrowIfFailed("ravia_font_get_fallback_stats", status);
        return stats;
    }

    /// <summary>
    /// Enables or disables lazy OS system-font fallback on this context with <c>0 B</c> managed GC allocations.
    /// </summary>
    /// <param name="enabled">
    /// <c>true</c> (default) to lazily resolve missing glyphs via OS system fonts; <c>false</c> to
    /// disable OS fallback, purge any previously loaded OS fallback faces from native <c>fontdb</c>,
    /// and invalidate shaping and layout caches.
    /// </param>
    public void SetOsFontFallbackEnabled(bool enabled)
    {
        nint handle = Handle;
        RaviaStatus status = NativeMethods.FontSetOsFallbackEnabled(handle, enabled ? (byte)1 : (byte)0);
        RaviaNativeException.ThrowIfFailed("ravia_font_set_os_fallback_enabled", status);
    }
}
