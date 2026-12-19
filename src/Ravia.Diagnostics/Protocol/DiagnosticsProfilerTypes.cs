using Ravia.Host;

namespace Ravia.Diagnostics;

/// <summary>
/// Per-frame CPU phase timing and GPU telemetry sample returned by <c>profiler.getFrames</c>.
/// </summary>
public sealed record DiagnosticsFrameTimingRecord
{
    /// <summary>Monotonic 1-based frame sample sequence number.</summary>
    public long Sequence { get; init; }

    /// <summary>Total presented frame number reported by <see cref="FrameLoopController"/>.</summary>
    public int FrameNumber { get; init; }

    /// <summary>Elapsed milliseconds spent building the component tree into <see cref="FrameArena"/>.</summary>
    public double BuildMs { get; init; }

    /// <summary>Elapsed milliseconds spent in pre-render Flexbox layout passes (<c>ComputeLayoutOnly</c>).</summary>
    public double LayoutMs { get; init; }

    /// <summary>Elapsed milliseconds spent submitting the GPU frame (<c>RenderFrame</c> or <c>TryRedrawCached</c>).</summary>
    public double GpuMs { get; init; }

    /// <summary>Total elapsed wall-clock CPU milliseconds for the frame step.</summary>
    public double TotalMs { get; init; }

    /// <summary>
    /// <c>true</c> when Flexbox layout ran inside <c>RenderFrame</c> (so <see cref="GpuMs"/> includes layout cost
    /// rather than running a duplicate pre-render layout pass).
    /// </summary>
    public bool LayoutIncludedInGpu { get; init; }

    /// <summary>Managed GC heap bytes allocated on the UI thread during the frame step (<c>0</c> steady-state target).</summary>
    public long AllocBytes { get; init; }

    /// <summary>Number of instanced GPU draw calls executed in the frame.</summary>
    public uint DrawCalls { get; init; }

    /// <summary>Total GPU primitive instances submitted (shadows + quads + glyphs).</summary>
    public uint InstanceCount { get; init; }

    /// <summary>Number of glyph instances submitted.</summary>
    public uint GlyphCount { get; init; }

    /// <summary>Total arena <see cref="ElementNode"/> count emitted by the application.</summary>
    public uint NodeCount { get; init; }

    /// <summary>Number of child subtrees served from ping-pong memoization on this frame.</summary>
    public int MemoHits { get; init; }

    /// <summary>Number of child subtrees that missed ping-pong memoization on this frame.</summary>
    public int MemoMisses { get; init; }

    /// <summary>Classification of the executed frame step.</summary>
    public FrameStepKind StepKind { get; init; }

    /// <summary>UTC Unix timestamp in milliseconds when the frame completed.</summary>
    public long TimestampUtcMs { get; init; }

    /// <summary>Number of active Dual-Kawase backdrop blur/glass passes executed (capped at 16, 0 when degraded).</summary>
    public uint BackdropBlurCount { get; init; }

    /// <summary>Number of active foreground subtree blur passes executed (capped within the 16-pass blur budget).</summary>
    public uint ForegroundBlurCount { get; init; }

    /// <summary>Number of active Liquid/Fluted Glass backdrop refraction passes executed.</summary>
    public uint LiquidGlassCount { get; init; }

    /// <summary>Number of active Tier-1 core FX passes (Mesh Gradient, Dither/Grain, Shimmer, Border-Beam, Ring Glow).</summary>
    public uint FxCoreCount { get; init; }

    /// <summary>Number of active Tier-2 <c>Ravia.Fx</c> procedural WGSL passes.</summary>
    public uint FxProceduralCount { get; init; }

    /// <summary>Total active FX passes (<see cref="LiquidGlassCount"/> + <see cref="FxCoreCount"/> + <see cref="FxProceduralCount"/>).</summary>
    public uint FxPassCount { get; init; }

    /// <summary>Number of active analytic Gaussian inner shadow layers.</summary>
    public uint InnerShadowCount { get; init; }

    /// <summary>Number of active scoped 2.5D SDF <c>&lt;LightScene&gt;</c> passes.</summary>
    public uint LightSceneCount { get; init; }

    /// <summary>Total active 2.5D light sources across active light scenes.</summary>
    public uint LightSourceCount { get; init; }

    /// <summary>Total explicit/node-bound 2.5D light occluders across active light scenes.</summary>
    public uint LightOccluderCount { get; init; }

    /// <summary>Number of <c>&lt;GpuViewport&gt;</c> WGSL compute dispatches executed during the frame.</summary>
    public uint ComputeDispatchCount { get; init; }

    /// <summary>Raw <see cref="RenderCapabilities"/> bitmask active on the frame.</summary>
    public uint ActiveCapabilitiesMask { get; init; }

    /// <summary>Active rendering backend that produced this frame (<c>HardwareGpu</c>, <c>SystemSoftwareGpu</c>, or <c>BuiltInCpu</c>).</summary>
    public RaviaRendererBackendKind ActiveBackend { get; init; }
}

/// <summary>
/// Live GPU VRAM &amp; physical memory breakdown snapshot returned by <c>profiler.getVram</c> and <c>profiler.getFrames</c>.
/// </summary>
public sealed record DiagnosticsVramBreakdown
{
    /// <summary>Approximate occupied bytes in the GPU glyph atlas.</summary>
    public ulong GlyphAtlasUsedBytes { get; init; }

    /// <summary>Total resident GPU image cache bytes (shelf atlas + standalone textures).</summary>
    public ulong ImageCacheResidentBytes { get; init; }

    /// <summary>Configured GPU image cache VRAM budget in bytes.</summary>
    public ulong ImageCacheBudgetBytes { get; init; }

    /// <summary>Number of image tiles resident in the shared shelf atlas.</summary>
    public uint ImageAtlasCount { get; init; }

    /// <summary>Number of standalone image textures resident on the GPU.</summary>
    public uint ImageStandaloneCount { get; init; }

    /// <summary><c>true</c> when the lazy <c>2048x2048</c> image shelf atlas is allocated on the GPU.</summary>
    public bool ImageAtlasAllocated { get; init; }

    /// <summary>Total resident offscreen <c>&lt;GpuViewport&gt;</c> texture bytes.</summary>
    public ulong ViewportResidentBytes { get; init; }

    /// <summary>Configured offscreen <c>&lt;GpuViewport&gt;</c> VRAM budget in bytes.</summary>
    public ulong ViewportBudgetBytes { get; init; }

    /// <summary>Number of active registered <c>&lt;GpuViewport&gt;</c> handles.</summary>
    public uint ActiveViewportCount { get; init; }

    /// <summary>Total resident <c>&lt;Video&gt;</c> GPU texture bytes.</summary>
    public ulong VideoResidentBytes { get; init; }

    /// <summary>Configured <c>&lt;Video&gt;</c> VRAM budget in bytes.</summary>
    public ulong VideoBudgetBytes { get; init; }

    /// <summary>Number of active registered <c>&lt;Video&gt;</c> handles.</summary>
    public uint ActiveVideoCount { get; init; }

    /// <summary>Active frame vector <c>&lt;Canvas&gt;</c> command count.</summary>
    public uint CanvasCommandCount { get; init; }

    /// <summary>Active frame vector <c>&lt;Canvas&gt;</c> point count.</summary>
    public uint CanvasPointCount { get; init; }

    /// <summary>Estimated active frame vector <c>&lt;Canvas&gt;</c> staging bytes (<c>commands * 64 + points * 8</c>).</summary>
    public ulong CanvasStagingBytes { get; init; }

    /// <summary>Estimated swapchain framebuffer bytes (<c>physicalWidth * physicalHeight * 4 * 2</c> double-buffered).</summary>
    public ulong SwapchainEstimatedBytes { get; init; }

    /// <summary>Total estimated resident GPU VRAM across glyph atlas, images, viewports, video, canvas staging, and swapchain.</summary>
    public ulong TotalGpuEstimatedBytes { get; init; }

    /// <summary>Process physical RAM footprint in bytes (<c>TASK_VM_INFO.phys_footprint</c> on Apple, working set elsewhere).</summary>
    public ulong ProcessFootprintBytes { get; init; }

    /// <summary>Active Dual-Kawase backdrop blur/glass passes on the latest frame.</summary>
    public uint BackdropBlurPassCount { get; init; }

    /// <summary>Active Liquid/Fluted Glass backdrop passes on the latest frame.</summary>
    public uint LiquidGlassPassCount { get; init; }

    /// <summary>Total active FX descriptors on the latest frame (<see cref="LiquidGlassPassCount"/> + <see cref="FxCorePassCount"/> + <see cref="FxProceduralPassCount"/>).</summary>
    public uint FxDescriptorCount { get; init; }

    /// <summary>Active Tier-1 core FX passes on the latest frame.</summary>
    public uint FxCorePassCount { get; init; }

    /// <summary>Active Tier-2 procedural FX passes on the latest frame.</summary>
    public uint FxProceduralPassCount { get; init; }

    /// <summary>Active analytic Gaussian inner shadows on the latest frame.</summary>
    public uint InnerShadowCount { get; init; }

    /// <summary>Active scoped 2.5D SDF light scenes on the latest frame.</summary>
    public uint LightSceneCount { get; init; }

    /// <summary>Active 2.5D light sources on the latest frame.</summary>
    public uint LightSourceCount { get; init; }

    /// <summary>Active 2.5D light occluders on the latest frame.</summary>
    public uint LightOccluderCount { get; init; }

    /// <summary>Estimated GPU staging bytes for active FX instances (<c>112 B</c>), light scene UBOs (<c>4,736 B</c>), and blur UBO slots (<c>256 B</c>).</summary>
    public ulong FxStagingBytes { get; init; }

    /// <summary>Number of live compiled custom WGSL render pipelines across <c>&lt;GpuViewport&gt;</c>s.</summary>
    public uint ViewportPipelineCount { get; init; }

    /// <summary>Number of live persistent GPU vertex/index/storage buffers across <c>&lt;GpuViewport&gt;</c>s.</summary>
    public uint ViewportBufferCount { get; init; }

    /// <summary><c>true</c> when the attached GPU backend supports <c>&lt;GpuViewport&gt;</c> WGSL compute shaders and <see cref="RenderCapabilities.ComputeShaders"/> is enabled.</summary>
    public bool ComputeShadersSupported { get; init; }

    /// <summary>Number of <c>&lt;GpuViewport&gt;</c> WGSL compute dispatches executed on the latest frame.</summary>
    public uint ComputeDispatchCount { get; init; }

    /// <summary>Raw <see cref="RenderCapabilities"/> bitmask active on the latest frame.</summary>
    public uint ActiveCapabilitiesMask { get; init; }

    /// <summary>Active rendering backend (<c>HardwareGpu</c>, <c>SystemSoftwareGpu</c>, or <c>BuiltInCpu</c>).</summary>
    public RaviaRendererBackendKind ActiveBackend { get; init; }

    /// <summary>Requested startup renderer policy (<c>Auto</c>, <c>HardwareOnly</c>, or <c>SoftwareOnly</c>).</summary>
    public RaviaRendererMode RequestedMode { get; init; }

    /// <summary><c>true</c> when <c>wgpu</c> is initialized on the host (<c>false</c> in <c>BuiltInCpu</c> mode).</summary>
    public bool WgpuInitialized { get; init; }

    /// <summary>Number of active CPU pixel buffers held in <c>BuiltInCpu</c> mode (<c>0</c> on GPU backends).</summary>
    public int CpuPixelBufferCount { get; init; }

    /// <summary>Estimated bytes occupied by active CPU pixel buffers (<c>0</c> on GPU backends).</summary>
    public ulong CpuPixelBufferBytes { get; init; }
}

/// <summary>
/// Response payload returned by <c>profiler.getFrames</c>.
/// </summary>
public sealed record DiagnosticsProfilerFramesSnapshot
{
    /// <summary>Latest monotonic frame sample sequence number recorded by the collector.</summary>
    public long LatestSequence { get; init; }

    /// <summary>Smoothed frames-per-second estimate computed from recent frame intervals.</summary>
    public double CurrentFps { get; init; }

    /// <summary>Chronologically ordered frame timing records matching the query.</summary>
    public required DiagnosticsFrameTimingRecord[] Frames { get; init; }

    /// <summary>Most recently captured GPU VRAM and physical memory breakdown.</summary>
    public required DiagnosticsVramBreakdown Vram { get; init; }
}

/// <summary>
/// Individual child component memoization-miss record returned by <c>profiler.getMemoMisses</c>.
/// </summary>
public sealed record DiagnosticsMemoMissRecord
{
    /// <summary>Monotonic 1-based miss sequence number.</summary>
    public long Sequence { get; init; }

    /// <summary>Host frame number on which the miss occurred.</summary>
    public uint FrameNumber { get; init; }

    /// <summary>Raw <see cref="ComponentId.Value"/> of the component that re-rendered.</summary>
    public uint ComponentId { get; init; }

    /// <summary>Raw <see cref="ComponentId.Value"/> of the parent component, or <c>0</c>.</summary>
    public uint ParentComponentId { get; init; }

    /// <summary>CLR type name of the component that missed memoization.</summary>
    public required string ComponentTypeName { get; init; }

    /// <summary>Root cause explaining why the child missed memoization.</summary>
    public MemoizationMissReason Reason { get; init; }

    /// <summary>Number of arena nodes emitted by the re-render.</summary>
    public uint NodeCount { get; init; }
}

/// <summary>
/// Response payload returned by <c>profiler.getMemoMisses</c>.
/// </summary>
public sealed record DiagnosticsMemoMissSnapshot
{
    /// <summary>Latest monotonic memoization-miss sequence number.</summary>
    public long LatestSequence { get; init; }

    /// <summary>Cumulative memoization-miss count since host start or last <c>profiler.reset</c>.</summary>
    public long TotalMemoMissCount { get; init; }

    /// <summary>Cumulative memoization cache-hit count reported by <see cref="ComponentHost"/>.</summary>
    public long TotalMemoHitCount { get; init; }

    /// <summary>Chronologically ordered memoization-miss records matching the query.</summary>
    public required DiagnosticsMemoMissRecord[] Misses { get; init; }
}

/// <summary>
/// Redacted HTTP header name/value pair captured by <see cref="RaviaDiagnosticsHttpHandler"/>.
/// </summary>
public sealed record DiagnosticsHttpHeader(string Name, string Value);

/// <summary>
/// Redacted HTTP request/response telemetry entry captured by <see cref="RaviaDiagnosticsHttpHandler"/>.
/// </summary>
public sealed record DiagnosticsHttpRecord
{
    /// <summary>Monotonic 1-based HTTP capture sequence number.</summary>
    public long Sequence { get; init; }

    /// <summary>HTTP method (e.g., <c>GET</c>, <c>POST</c>).</summary>
    public required string Method { get; init; }

    /// <summary>Sanitized full URL with sensitive <c>userinfo</c>, query values, and <c>#fragment</c> tokens redacted.</summary>
    public required string Url { get; init; }

    /// <summary>Pre-computed redacted compact path/host summary for zero-GC in-engine Dev Menu rendering.</summary>
    public required string DisplayPath { get; init; }

    /// <summary>HTTP status code, or <c>0</c> if the request failed before receiving a response.</summary>
    public int StatusCode { get; init; }

    /// <summary><c>true</c> when the response succeeded (<c>200..299</c>) without transport exception.</summary>
    public bool IsSuccess { get; init; }

    /// <summary>Total elapsed round-trip duration in milliseconds.</summary>
    public double DurationMs { get; init; }

    /// <summary>Observed or declared request body size in bytes.</summary>
    public long RequestBytes { get; init; }

    /// <summary>Observed or declared response body size in bytes.</summary>
    public long ResponseBytes { get; init; }

    /// <summary>Redacted request headers.</summary>
    public required DiagnosticsHttpHeader[] RequestHeaders { get; init; }

    /// <summary>Redacted response headers.</summary>
    public required DiagnosticsHttpHeader[] ResponseHeaders { get; init; }

    /// <summary>Optional truncated textual request body preview (when opted in and rewindable).</summary>
    public string? RequestBodyPreview { get; init; }

    /// <summary>Optional truncated textual response body preview (when opted in and textual).</summary>
    public string? ResponseBodyPreview { get; init; }

    /// <summary><c>true</c> when either request or response body preview was truncated at <c>MaxBodyPreviewBytes</c>.</summary>
    public bool BodyTruncated { get; init; }

    /// <summary>Transport or cancellation error message when the request failed.</summary>
    public string? Error { get; init; }

    /// <summary>UTC timestamp when the HTTP request started.</summary>
    public DateTimeOffset StartedAtUtc { get; init; }
}

/// <summary>
/// Response payload returned by <c>network.getRequests</c>.
/// </summary>
public sealed record DiagnosticsNetworkSnapshot
{
    /// <summary>Latest monotonic HTTP capture sequence number.</summary>
    public long LatestSequence { get; init; }

    /// <summary>Total HTTP requests captured since startup or last <c>network.clear</c>.</summary>
    public long TotalCapturedCount { get; init; }

    /// <summary>Chronologically ordered redacted HTTP records matching the query.</summary>
    public required DiagnosticsHttpRecord[] Requests { get; init; }
}

/// <summary>Optional query parameters for <c>profiler.getFrames</c> and <c>profiler.getMemoMisses</c>.</summary>
internal sealed record RpcProfilerQueryParams(int? Limit = null, long? SinceSequence = null);

/// <summary>Optional query parameters for <c>network.getRequests</c>.</summary>
internal sealed record RpcNetworkQueryParams(int? Limit = null, long? SinceSequence = null);
