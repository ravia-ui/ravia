namespace Ravia.Gpu;

internal readonly record struct SurfaceDeadline(TimeProvider? Clock, long Start)
{
    internal bool Expired => Clock is { } clock &&
        clock.GetElapsedTime(Start) >= TimeSpan.FromMilliseconds(1250);
}

internal readonly record struct SurfaceSubmissionResult(RaviaStatus Status, bool Expired = false)
{
    internal void CheckFull() => RaviaNativeException.ThrowIfFailed("ravia_surface_render_frame", Status);

    internal bool CheckCached()
    {
        if (Status == RaviaStatus.CacheInvalidated)
        {
            return false;
        }

        RaviaNativeException.ThrowIfFailed("ravia_surface_redraw_cached", Status);
        return true;
    }
}

internal interface ISurfaceOps
{
    nint GetHandle();
    RaviaStatus Theme(nint handle, in ThemePalette palette);
    RaviaStatus Full(nint handle, RaviaGpuContext? context, in FramePacket packet, out RaviaRenderStats stats);
    RaviaStatus Cached(nint handle, out RaviaRenderStats stats);
}

internal static class SurfaceSubmission
{
    internal static SurfaceSubmissionResult Full<TOps>(
        Lock gate, ref long epoch, ref TOps ops, RaviaGpuContext? context, in FramePacket packet,
        bool applyTheme, in ThemePalette palette, in SurfaceDeadline deadline,
        out long generation, out RaviaRenderStats stats) where TOps : struct, ISurfaceOps
    {
        generation = 0;
        stats = default;
        lock (gate)
        {
            nint handle = ops.GetHandle();
            long next = Interlocked.Increment(ref epoch);
            if (applyTheme)
            {
                RaviaNativeException.ThrowIfFailed("ravia_surface_set_theme", ops.Theme(handle, in palette));
            }

            if (deadline.Expired)
            {
                return new(RaviaStatus.Ok, true);
            }

            RaviaStatus status = ops.Full(handle, context, in packet, out var submitted);
            if (status == RaviaStatus.Ok)
            {
                generation = next;
                stats = submitted;
            }

            return new(status);
        }
    }

    internal static SurfaceSubmissionResult Cached<TOps>(
        Lock gate, ref long epoch, ref TOps ops, long? expected, bool applyTheme,
        in ThemePalette palette, out RaviaRenderStats stats) where TOps : struct, ISurfaceOps
    {
        stats = default;
        lock (gate)
        {
            if (expected is long owner && (epoch == 0 || epoch != owner))
            {
                return new(RaviaStatus.CacheInvalidated);
            }

            nint handle = ops.GetHandle();
            if (applyTheme)
            {
                RaviaNativeException.ThrowIfFailed("ravia_surface_set_theme", ops.Theme(handle, in palette));
            }

            RaviaStatus status = ops.Cached(handle, out var submitted);
            if (status == RaviaStatus.Ok)
            {
                stats = submitted;
            }

            return new(status);
        }
    }
}

public sealed unsafe partial class RaviaGpuSurface
{
#if DEBUG
    // Arm per live surface in the debugger. Each failed submission consumes one count.
    internal int InjectFullTimeouts { get; set; }
    internal int InjectCachedTimeouts { get; set; }
#endif

    private readonly struct NativeOps(RaviaGpuSurface owner) : ISurfaceOps
    {
        public nint GetHandle() => owner.GetHandle();

        public RaviaStatus Theme(nint handle, in ThemePalette palette)
        {
            ThemePalette local = palette;
            return NativeMethods.SurfaceSetTheme(handle, &local);
        }

        public RaviaStatus Full(nint handle, RaviaGpuContext? context, in FramePacket packet, out RaviaRenderStats stats)
        {
#if DEBUG
            if (owner.InjectFullTimeouts > 0)
            {
                owner.InjectFullTimeouts--;
                stats = default;
                return RaviaStatus.SurfaceTimeout;
            }
#endif
            FramePacket local = packet;
            RaviaRenderStats output = default;
            RaviaStatus status = NativeMethods.SurfaceRenderFrame(handle, context!.Handle, &local, &output);
            stats = output;
            return status;
        }

        public RaviaStatus Cached(nint handle, out RaviaRenderStats stats)
        {
#if DEBUG
            if (owner.InjectCachedTimeouts > 0)
            {
                owner.InjectCachedTimeouts--;
                stats = default;
                return RaviaStatus.SurfaceTimeout;
            }
#endif
            RaviaRenderStats output = default;
            RaviaStatus status = NativeMethods.SurfaceRedrawCached(handle, &output);
            stats = output;
            return status;
        }
    }
}
