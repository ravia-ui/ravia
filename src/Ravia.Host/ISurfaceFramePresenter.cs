using Ravia.Gpu;

namespace Ravia.Host;

internal readonly record struct HostDeadline(TimeProvider? Clock, long Start);
internal readonly record struct HostSubmission(RaviaStatus Status, bool Expired);

internal interface ISurfaceFramePresenter
{
    HostSubmission Present(FrameArena arena, in ThemePalette palette, in HostDeadline deadline,
        out long generation, out RaviaRenderStats stats);

    HostSubmission PresentCached(long generation, in ThemePalette palette, out RaviaRenderStats stats);
}

internal static class SurfacePresenter
{
    internal static HostSubmission Full(IRaviaSurfaceRenderTarget surface, RaviaGpuContext context,
        FrameArena arena, in ThemePalette palette, in HostDeadline deadline, out long generation, out RaviaRenderStats stats)
    {
        var result = surface.Present(context, arena, in palette, new SurfaceDeadline(deadline.Clock, deadline.Start),
            out generation, out stats);
        return new(result.Status, result.Expired);
    }

    internal static HostSubmission Cached(IRaviaSurfaceRenderTarget surface, long generation,
        in ThemePalette palette, out RaviaRenderStats stats)
    {
        var result = surface.PresentCached(generation, in palette, out stats);
        return new(result.Status, result.Expired);
    }

    internal static HostSubmission Full(RaviaGpuSurface surface, RaviaGpuContext context,
        FrameArena arena, in ThemePalette palette, in HostDeadline deadline, out long generation, out RaviaRenderStats stats) =>
        Full((IRaviaSurfaceRenderTarget)surface, context, arena, in palette, in deadline, out generation, out stats);

    internal static HostSubmission Cached(RaviaGpuSurface surface, long generation,
        in ThemePalette palette, out RaviaRenderStats stats) =>
        Cached((IRaviaSurfaceRenderTarget)surface, generation, in palette, out stats);
}
