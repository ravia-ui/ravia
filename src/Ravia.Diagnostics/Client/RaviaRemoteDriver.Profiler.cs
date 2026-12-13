namespace Ravia.Diagnostics;

public sealed partial class RaviaRemoteDriver
{
    /// <summary>
    /// Queries per-frame CPU phase timings (<c>BuildMs</c>, <c>LayoutMs</c>, <c>GpuMs</c>, <c>TotalMs</c>,
    /// <c>AllocBytes</c>, draw calls, memoization hits/misses), smoothed FPS, and cached VRAM breakdown.
    /// </summary>
    public Task<DiagnosticsProfilerFramesSnapshot> GetProfilerFramesAsync(
        int limit = 120,
        long sinceSequence = 0,
        CancellationToken ct = default) =>
        CallRequiredAsync(
            "profiler.getFrames",
            new RpcProfilerQueryParams(limit, sinceSequence),
            RaviaDiagnosticsJsonContext.Default.RpcProfilerQueryParams,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsProfilerFramesSnapshot,
            ct);

    /// <summary>
    /// Queries child component memoization-miss attribution records explaining why subtrees re-rendered.
    /// </summary>
    public Task<DiagnosticsMemoMissSnapshot> GetMemoMissesAsync(
        int limit = 100,
        long sinceSequence = 0,
        CancellationToken ct = default) =>
        CallRequiredAsync(
            "profiler.getMemoMisses",
            new RpcProfilerQueryParams(limit, sinceSequence),
            RaviaDiagnosticsJsonContext.Default.RpcProfilerQueryParams,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsMemoMissSnapshot,
            ct);

    /// <summary>
    /// Queries a fresh live GPU VRAM breakdown (glyph atlas, image cache, offscreen viewports, video textures,
    /// vector canvas staging, swapchain estimate, and process physical RAM footprint).
    /// </summary>
    public Task<DiagnosticsVramBreakdown> GetVramBreakdownAsync(CancellationToken ct = default) =>
        CallRequiredAsync(
            "profiler.getVram",
            RaviaDiagnosticsJsonContext.Default.DiagnosticsVramBreakdown,
            ct);

    /// <summary>Resets buffered profiler frame timing samples and memoization-miss counters.</summary>
    public async Task ResetProfilerAsync(CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "profiler.reset",
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }

    /// <summary>Queries redacted <see cref="System.Net.Http.HttpClient"/> network request/response captures.</summary>
    public Task<DiagnosticsNetworkSnapshot> GetNetworkRequestsAsync(
        int limit = 100,
        long sinceSequence = 0,
        CancellationToken ct = default) =>
        CallRequiredAsync(
            "network.getRequests",
            new RpcNetworkQueryParams(limit, sinceSequence),
            RaviaDiagnosticsJsonContext.Default.RpcNetworkQueryParams,
            RaviaDiagnosticsJsonContext.Default.DiagnosticsNetworkSnapshot,
            ct);

    /// <summary>Clears all buffered network inspector records on the remote agent.</summary>
    public async Task ClearNetworkRequestsAsync(CancellationToken ct = default)
    {
        _ = await CallRequiredAsync(
            "network.clear",
            RaviaDiagnosticsJsonContext.Default.RpcAckResult,
            ct).ConfigureAwait(false);
    }
}
