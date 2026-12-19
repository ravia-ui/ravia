using System.Diagnostics;
using Ravia.Gpu;
using Ravia.Host;
using Ravia.Host.Diagnostics;

namespace Ravia.Diagnostics;

/// <summary>
/// Thread-safe, zero-GC-write profiler collector buffering the latest <see cref="Capacity"/> frame timing
/// samples, rolling EWMA FPS, throttled zero-GC process physical RAM, and surface-guarded GPU VRAM telemetry.
/// </summary>
internal sealed class DiagnosticsProfilerCollector
{
    public const int Capacity = 256;
    private const double FootprintRefreshIntervalMs = 500.0;
    private const double FpsEwmaAlpha = 0.2;
    private const uint MaxBlurPassesPerFrame = 16u;
    private const ulong FxInstanceGpuBytes = 112UL;
    private const ulong LightSceneUniformGpuBytes = 4736UL;
    private const ulong BlurPassUniformSlotBytes = 256UL;

    private struct ArenaFxTelemetry
    {
        public uint BackdropBlurCount;
        public uint ForegroundBlurCount;
        public uint LiquidGlassCount;
        public uint FxCoreCount;
        public uint FxProceduralCount;
        public uint FxPassCount;
        public uint InnerShadowCount;
        public uint LightSceneCount;
        public uint LightSourceCount;
        public uint LightOccluderCount;
        public uint ComputeDispatchCount;
        public uint ActiveCapabilitiesMask;
        public ulong FxStagingBytes;
    }

    private struct DiagnosticsFrameSample
    {
        public long Sequence;
        public int FrameNumber;
        public double BuildMs;
        public double LayoutMs;
        public double GpuMs;
        public double TotalMs;
        public bool LayoutIncludedInGpu;
        public long AllocBytes;
        public uint DrawCalls;
        public uint InstanceCount;
        public uint GlyphCount;
        public uint NodeCount;
        public int MemoHits;
        public int MemoMisses;
        public FrameStepKind StepKind;
        public long TimestampUtcMs;
        public uint BackdropBlurCount;
        public uint ForegroundBlurCount;
        public uint LiquidGlassCount;
        public uint FxCoreCount;
        public uint FxProceduralCount;
        public uint FxPassCount;
        public uint InnerShadowCount;
        public uint LightSceneCount;
        public uint LightSourceCount;
        public uint LightOccluderCount;
        public uint ComputeDispatchCount;
        public uint ActiveCapabilitiesMask;
        public RaviaRendererBackendKind ActiveBackend;
    }

    private readonly Lock _lock = new();
    private readonly DiagnosticsFrameSample[] _samples = new DiagnosticsFrameSample[Capacity];

    private int _writeIndex;
    private int _count;
    private long _nextSequence;
    private long _lastFrameTimestamp;
    private double _ewmaFps;
    private double _lastTotalMs;
    private uint _lastDrawCalls;
    private long _lastAllocBytes;
    private uint _lastBackdropBlurCount;
    private uint _lastFxPassCount;
    private uint _lastLightSceneCount;
    private uint _lastComputeDispatchCount;
    private int _lastActiveBackendRaw;

    // 500 ms throttled zero-GC physical RAM cache for Perf Pill rendering.
    private long _lastFootprintTimestamp;
    private ulong _cachedFootprintBytes;

    // Lightweight zero-GC cached VRAM snapshot fields updated under _lock on UI thread.
    private ulong _lastAtlasUsedBytes;
    private uint _lastCanvasCommandCount;
    private uint _lastCanvasPointCount;
    private ulong _lastSwapchainEstimatedBytes;
    private RaviaRendererBackendKind _lastActiveBackend;
    private RaviaRendererMode _lastRequestedMode;
    private bool _lastWgpuInitialized;
    private int _lastCpuPixelBufferCount;
    private ulong _lastCpuPixelBufferBytes;
    private ArenaFxTelemetry _lastFxTelemetry;
    private bool _lastComputeShadersSupported;
    private IGpuViewportBackend? _lastViewportBackend;
    private bool _lastViewportBackendSupportsCompute;
    private DiagnosticsVramBreakdown? _cachedVram;

    /// <summary>Smoothed frames-per-second estimate (0 B GC read).</summary>
    public double CurrentFps => Volatile.Read(ref _ewmaFps);

    /// <summary>Total CPU milliseconds of the most recently recorded frame (0 B GC read).</summary>
    public double LastTotalMs => Volatile.Read(ref _lastTotalMs);

    /// <summary>GPU draw call count of the most recently recorded frame (0 B GC read).</summary>
    public uint LastDrawCalls => Volatile.Read(ref _lastDrawCalls);

    /// <summary>Managed heap allocation bytes of the most recently recorded frame (0 B GC read).</summary>
    public long LastAllocBytes => Volatile.Read(ref _lastAllocBytes);

    /// <summary>Active Dual-Kawase backdrop blur/glass passes of the most recently recorded frame (0 B GC read).</summary>
    public uint LastBackdropBlurCount => Volatile.Read(ref _lastBackdropBlurCount);

    /// <summary>Total active FX passes (<c>LiquidGlass + FxCore + FxProcedural</c>) of the most recently recorded frame (0 B GC read).</summary>
    public uint LastFxPassCount => Volatile.Read(ref _lastFxPassCount);

    /// <summary>Active 2.5D SDF light scenes of the most recently recorded frame (0 B GC read).</summary>
    public uint LastLightSceneCount => Volatile.Read(ref _lastLightSceneCount);

    /// <summary>Active <c>&lt;GpuViewport&gt;</c> compute dispatches of the most recently recorded frame (0 B GC read).</summary>
    public uint LastComputeDispatchCount => Volatile.Read(ref _lastComputeDispatchCount);

    /// <summary>Active rendering backend observed on the most recently recorded frame (0 B GC read).</summary>
    public RaviaRendererBackendKind LastActiveBackend => (RaviaRendererBackendKind)Volatile.Read(ref _lastActiveBackendRaw);

    /// <summary>
    /// Returns the cached physical RAM footprint in bytes, refreshing at most once every 500 ms
    /// via <see cref="ProcessMetrics.GetPhysicalFootprintBytesZeroGc"/> (strictly 0 B GC).
    /// </summary>
    public ulong GetOrRefreshFootprintBytesZeroGc()
    {
        long now = Stopwatch.GetTimestamp();
        if (_lastFootprintTimestamp == 0L ||
            Stopwatch.GetElapsedTime(_lastFootprintTimestamp, now).TotalMilliseconds >= FootprintRefreshIntervalMs)
        {
            _lastFootprintTimestamp = now;
            _cachedFootprintBytes = ProcessMetrics.GetPhysicalFootprintBytesZeroGc();
        }

        return _cachedFootprintBytes;
    }

    /// <summary>
    /// Records one completed frame into the bounded ring buffer with <c>0 B</c> managed heap allocation.
    /// </summary>
    public void RecordFrameZeroGc(
        FrameLoopController controller,
        in RaviaRenderStats stats,
        long frameAllocatedBytes)
    {
        long nowTs = Stopwatch.GetTimestamp();
        FramePhaseTimings timings = controller.LastFrameTimings;
        double totalMs = timings.TotalMs > 0d ? timings.TotalMs : controller.LastFrameCpuMs;

        double instantFps;
        if (_lastFrameTimestamp != 0L)
        {
            double deltaMs = Stopwatch.GetElapsedTime(_lastFrameTimestamp, nowTs).TotalMilliseconds;
            if (deltaMs is >= 0.5 and <= 1000.0)
            {
                instantFps = 1000.0 / deltaMs;
            }
            else
            {
                instantFps = totalMs > 0.05 ? Math.Min(120.0, 1000.0 / totalMs) : 60.0;
            }
        }
        else
        {
            instantFps = totalMs > 0.05 ? Math.Min(120.0, 1000.0 / totalMs) : 60.0;
        }

        _lastFrameTimestamp = nowTs;
        double clampedInstant = Math.Clamp(instantFps, 1.0, 240.0);
        double nextFps = _ewmaFps <= 0.0
            ? clampedInstant
            : (_ewmaFps * (1.0 - FpsEwmaAlpha)) + (clampedInstant * FpsEwmaAlpha);

        RaviaRendererInfo rendererInfo = controller.RendererInfo;
        bool isBuiltInCpu = rendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu;
        ArenaFxTelemetry fx = CollectArenaFxTelemetryZeroGc(controller.Arena);
        ComponentHost? host = controller.Scene.DiagnosticsComponentHost;
        fx.ComputeDispatchCount = isBuiltInCpu ? 0u : (host?.Viewports?.ExchangeFrameComputeDispatches() ?? 0u);
        bool computeSupported = !isBuiltInCpu && ResolveComputeSupportedZeroGc(controller, host);

        Volatile.Write(ref _ewmaFps, nextFps);
        Volatile.Write(ref _lastTotalMs, totalMs);
        Volatile.Write(ref _lastDrawCalls, stats.DrawCalls);
        Volatile.Write(ref _lastAllocBytes, Math.Max(0L, frameAllocatedBytes));
        Volatile.Write(ref _lastBackdropBlurCount, fx.BackdropBlurCount);
        Volatile.Write(ref _lastFxPassCount, fx.FxPassCount);
        Volatile.Write(ref _lastLightSceneCount, fx.LightSceneCount);
        Volatile.Write(ref _lastComputeDispatchCount, fx.ComputeDispatchCount);
        Volatile.Write(ref _lastActiveBackendRaw, (int)rendererInfo.ActiveBackend);

        int cpuBufCount = isBuiltInCpu ? Math.Max(0, controller.ActiveCpuPixelBufferCount) : 0;
        ulong cpuBufBytes = isBuiltInCpu && cpuBufCount > 0
            ? (ulong)cpuBufCount * controller.CurrentMetrics.PhysicalWidth * controller.CurrentMetrics.PhysicalHeight * 4UL
            : 0UL;
        ulong swapchainEst = !isBuiltInCpu && controller.IsSurfaceAttached
            ? (ulong)controller.CurrentMetrics.PhysicalWidth * controller.CurrentMetrics.PhysicalHeight * 4UL * 2UL
            : 0UL;
        _ = GetOrRefreshFootprintBytesZeroGc();

        long utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_lock)
        {
            _lastAtlasUsedBytes = stats.AtlasUsedBytes;
            _lastCanvasCommandCount = controller.Arena.CanvasCommandCount;
            _lastCanvasPointCount = controller.Arena.CanvasPointCount;
            _lastSwapchainEstimatedBytes = swapchainEst;
            _lastActiveBackend = rendererInfo.ActiveBackend;
            _lastRequestedMode = rendererInfo.RequestedMode;
            _lastWgpuInitialized = rendererInfo.WgpuInitialized;
            _lastCpuPixelBufferCount = cpuBufCount;
            _lastCpuPixelBufferBytes = cpuBufBytes;
            _lastFxTelemetry = fx;
            _lastComputeShadersSupported = computeSupported;

            long seq = ++_nextSequence;
            _samples[_writeIndex] = new DiagnosticsFrameSample
            {
                Sequence = seq,
                FrameNumber = controller.TotalPresentedFrames,
                BuildMs = timings.BuildMs,
                LayoutMs = timings.LayoutMs,
                GpuMs = timings.GpuMs,
                TotalMs = totalMs,
                LayoutIncludedInGpu = timings.LayoutIncludedInGpu,
                AllocBytes = Math.Max(0L, frameAllocatedBytes),
                DrawCalls = stats.DrawCalls,
                InstanceCount = stats.InstanceCount,
                GlyphCount = stats.GlyphCount,
                NodeCount = controller.Arena.NodeCount,
                MemoHits = timings.MemoHits,
                MemoMisses = timings.MemoMisses,
                StepKind = timings.StepKind,
                TimestampUtcMs = utcMs,
                BackdropBlurCount = fx.BackdropBlurCount,
                ForegroundBlurCount = fx.ForegroundBlurCount,
                LiquidGlassCount = fx.LiquidGlassCount,
                FxCoreCount = fx.FxCoreCount,
                FxProceduralCount = fx.FxProceduralCount,
                FxPassCount = fx.FxPassCount,
                InnerShadowCount = fx.InnerShadowCount,
                LightSceneCount = fx.LightSceneCount,
                LightSourceCount = fx.LightSourceCount,
                LightOccluderCount = fx.LightOccluderCount,
                ComputeDispatchCount = fx.ComputeDispatchCount,
                ActiveCapabilitiesMask = fx.ActiveCapabilitiesMask,
                ActiveBackend = rendererInfo.ActiveBackend,
            };
            _writeIndex = (_writeIndex + 1) % _samples.Length;
            if (_count < _samples.Length)
            {
                _count++;
            }
        }
    }

    /// <summary>
    /// Captures live GPU VRAM and process physical RAM telemetry on the UI thread, guarding all native
    /// surface queries against detached surfaces and <see cref="ObjectDisposedException"/>.
    /// </summary>
    public DiagnosticsVramBreakdown CaptureVramBreakdown(FrameLoopController controller)
    {
        ArgumentNullException.ThrowIfNull(controller);

        RaviaRendererInfo rendererInfo = controller.RendererInfo;
        bool isBuiltInCpu = rendererInfo.ActiveBackend == RaviaRendererBackendKind.BuiltInCpu;
        ulong processFootprint = ProcessMetrics.GetPhysicalFootprintBytes();
        uint canvasCmds = controller.Arena.CanvasCommandCount;
        uint canvasPts = controller.Arena.CanvasPointCount;
        ulong canvasStagingBytes = (canvasCmds * 64UL) + (canvasPts * 8UL);

        ulong glyphAtlasBytes = 0UL;
        RaviaImageCacheStats imageStats = default;
        GpuViewportStats viewportStats = default;
        VideoGpuStats videoStats = default;
        ulong swapchainBytes = 0UL;
        int cpuBufCount = 0;
        ulong cpuBufBytes = 0UL;
        bool computeShadersSupported = false;
        ArenaFxTelemetry fx = CollectArenaFxTelemetryZeroGc(controller.Arena);

        if (controller.IsSurfaceAttached)
        {
            ViewportMetrics metrics = controller.CurrentMetrics;
            if (isBuiltInCpu)
            {
                cpuBufCount = Math.Max(0, controller.ActiveCpuPixelBufferCount);
                cpuBufBytes = cpuBufCount > 0
                    ? (ulong)cpuBufCount * metrics.PhysicalWidth * metrics.PhysicalHeight * 4UL
                    : 0UL;
            }
            else
            {
                swapchainBytes = (ulong)metrics.PhysicalWidth * metrics.PhysicalHeight * 4UL * 2UL;
            }

            glyphAtlasBytes = controller.LastRenderStats.AtlasUsedBytes;
            ComponentHost? host = controller.Scene.DiagnosticsComponentHost;

            try
            {
                if (!controller.TryGetImageCacheStats(out imageStats))
                {
                    _ = TryQueryImageCacheStatsFromHostBackends(host, out imageStats);
                }
            }
            catch (ObjectDisposedException)
            {
                imageStats = default;
            }

            if (!isBuiltInCpu)
            {
                try
                {
                    if (host?.Viewports is { } viewports)
                    {
                        viewportStats = viewports.GetStats();
                        computeShadersSupported = (controller.Arena.ActiveCapabilities & RenderCapabilities.ComputeShaders) != 0 &&
                            viewports.Backend is { SupportsCompute: true };
                    }
                }
                catch (ObjectDisposedException)
                {
                    viewportStats = default;
                    computeShadersSupported = false;
                }

                try
                {
                    if (host?.Videos is { } videos)
                    {
                        videoStats = videos.GetStats();
                    }
                }
                catch (ObjectDisposedException)
                {
                    videoStats = default;
                }
            }
        }

        ulong totalGpuBytes = isBuiltInCpu
            ? 0UL
            : glyphAtlasBytes +
              imageStats.ResidentBytes +
              viewportStats.ResidentBytes +
              videoStats.ResidentBytes +
              canvasStagingBytes +
              fx.FxStagingBytes +
              swapchainBytes;

        var breakdown = new DiagnosticsVramBreakdown
        {
            GlyphAtlasUsedBytes = glyphAtlasBytes,
            ImageCacheResidentBytes = imageStats.ResidentBytes,
            ImageCacheBudgetBytes = imageStats.BudgetBytes,
            ImageAtlasCount = imageStats.AtlasImageCount,
            ImageStandaloneCount = imageStats.StandaloneImageCount,
            ImageAtlasAllocated = imageStats.IsAtlasAllocated,
            ViewportResidentBytes = viewportStats.ResidentBytes,
            ViewportBudgetBytes = viewportStats.BudgetBytes,
            ActiveViewportCount = viewportStats.ActiveViewportCount,
            VideoResidentBytes = videoStats.ResidentBytes,
            VideoBudgetBytes = videoStats.BudgetBytes,
            ActiveVideoCount = videoStats.ActiveVideoCount,
            CanvasCommandCount = canvasCmds,
            CanvasPointCount = canvasPts,
            CanvasStagingBytes = canvasStagingBytes,
            SwapchainEstimatedBytes = swapchainBytes,
            TotalGpuEstimatedBytes = totalGpuBytes,
            ProcessFootprintBytes = processFootprint,
            BackdropBlurPassCount = fx.BackdropBlurCount,
            LiquidGlassPassCount = fx.LiquidGlassCount,
            FxDescriptorCount = fx.FxPassCount,
            FxCorePassCount = fx.FxCoreCount,
            FxProceduralPassCount = fx.FxProceduralCount,
            InnerShadowCount = fx.InnerShadowCount,
            LightSceneCount = fx.LightSceneCount,
            LightSourceCount = fx.LightSourceCount,
            LightOccluderCount = fx.LightOccluderCount,
            FxStagingBytes = fx.FxStagingBytes,
            ViewportPipelineCount = viewportStats.PipelineCount,
            ViewportBufferCount = viewportStats.BufferCount,
            ComputeShadersSupported = computeShadersSupported,
            ComputeDispatchCount = fx.ComputeDispatchCount,
            ActiveCapabilitiesMask = fx.ActiveCapabilitiesMask,
            ActiveBackend = rendererInfo.ActiveBackend,
            RequestedMode = rendererInfo.RequestedMode,
            WgpuInitialized = rendererInfo.WgpuInitialized,
            CpuPixelBufferCount = cpuBufCount,
            CpuPixelBufferBytes = cpuBufBytes,
        };

        Volatile.Write(ref _lastActiveBackendRaw, (int)rendererInfo.ActiveBackend);
        lock (_lock)
        {
            _lastActiveBackend = rendererInfo.ActiveBackend;
            _lastRequestedMode = rendererInfo.RequestedMode;
            _lastWgpuInitialized = rendererInfo.WgpuInitialized;
            _lastCpuPixelBufferCount = cpuBufCount;
            _lastCpuPixelBufferBytes = cpuBufBytes;
            _lastSwapchainEstimatedBytes = swapchainBytes;
            _lastFxTelemetry = fx;
            _lastComputeShadersSupported = computeShadersSupported;
            _cachedVram = breakdown;
        }

        return breakdown;
    }

    /// <summary>
    /// Builds a thread-safe <see cref="DiagnosticsProfilerFramesSnapshot"/> directly from the lock-protected
    /// ring buffer without requiring UI-thread dispatch.
    /// </summary>
    public DiagnosticsProfilerFramesSnapshot GetFramesSnapshot(int limit, long sinceSequence)
    {
        int clampedLimit = Math.Clamp(limit <= 0 ? 120 : limit, 1, Capacity);
        DiagnosticsFrameTimingRecord[] result;
        long latestSeq;
        DiagnosticsVramBreakdown vram;

        lock (_lock)
        {
            latestSeq = _nextSequence;
            vram = _cachedVram is not null
                ? RefreshCachedVramFxLocked(_cachedVram)
                : BuildFallbackVramLocked();
            if (_count == 0)
            {
                result = Array.Empty<DiagnosticsFrameTimingRecord>();
            }
            else
            {
                int cap = _samples.Length;
                int oldest = (_writeIndex - _count + cap) % cap;
                int matching = 0;
                for (int i = 0; i < _count; i++)
                {
                    int idx = (oldest + i) % cap;
                    if (_samples[idx].Sequence > sinceSequence)
                    {
                        matching++;
                    }
                }

                if (matching == 0)
                {
                    result = Array.Empty<DiagnosticsFrameTimingRecord>();
                }
                else
                {
                    int take = Math.Min(matching, clampedLimit);
                    int skip = matching - take;
                    result = new DiagnosticsFrameTimingRecord[take];
                    int dst = 0;
                    for (int i = 0; i < _count && dst < take; i++)
                    {
                        int idx = (oldest + i) % cap;
                        ref readonly DiagnosticsFrameSample s = ref _samples[idx];
                        if (s.Sequence <= sinceSequence)
                        {
                            continue;
                        }

                        if (skip > 0)
                        {
                            skip--;
                            continue;
                        }

                        result[dst++] = new DiagnosticsFrameTimingRecord
                        {
                            Sequence = s.Sequence,
                            FrameNumber = s.FrameNumber,
                            BuildMs = s.BuildMs,
                            LayoutMs = s.LayoutMs,
                            GpuMs = s.GpuMs,
                            TotalMs = s.TotalMs,
                            LayoutIncludedInGpu = s.LayoutIncludedInGpu,
                            AllocBytes = s.AllocBytes,
                            DrawCalls = s.DrawCalls,
                            InstanceCount = s.InstanceCount,
                            GlyphCount = s.GlyphCount,
                            NodeCount = s.NodeCount,
                            MemoHits = s.MemoHits,
                            MemoMisses = s.MemoMisses,
                            StepKind = s.StepKind,
                            TimestampUtcMs = s.TimestampUtcMs,
                            BackdropBlurCount = s.BackdropBlurCount,
                            ForegroundBlurCount = s.ForegroundBlurCount,
                            LiquidGlassCount = s.LiquidGlassCount,
                            FxCoreCount = s.FxCoreCount,
                            FxProceduralCount = s.FxProceduralCount,
                            FxPassCount = s.FxPassCount,
                            InnerShadowCount = s.InnerShadowCount,
                            LightSceneCount = s.LightSceneCount,
                            LightSourceCount = s.LightSourceCount,
                            LightOccluderCount = s.LightOccluderCount,
                            ComputeDispatchCount = s.ComputeDispatchCount,
                            ActiveCapabilitiesMask = s.ActiveCapabilitiesMask,
                            ActiveBackend = s.ActiveBackend,
                        };
                    }
                }
            }
        }

        return new DiagnosticsProfilerFramesSnapshot
        {
            LatestSequence = latestSeq,
            CurrentFps = CurrentFps,
            Frames = result,
            Vram = vram,
        };
    }

    /// <summary>Clears buffered frame timing samples while preserving monotonic sequence continuity.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            Array.Clear(_samples, 0, _samples.Length);
            _writeIndex = 0;
            _count = 0;
            _lastFrameTimestamp = 0L;
            _lastFxTelemetry = default;
            _cachedVram = null;
        }

        Volatile.Write(ref _ewmaFps, 0d);
        Volatile.Write(ref _lastBackdropBlurCount, 0u);
        Volatile.Write(ref _lastFxPassCount, 0u);
        Volatile.Write(ref _lastLightSceneCount, 0u);
        Volatile.Write(ref _lastComputeDispatchCount, 0u);
    }

    private DiagnosticsVramBreakdown BuildFallbackVramLocked()
    {
        bool isBuiltInCpu = _lastActiveBackend == RaviaRendererBackendKind.BuiltInCpu;
        ulong canvasStaging = (_lastCanvasCommandCount * 64UL) + (_lastCanvasPointCount * 8UL);
        ulong footprint = _cachedFootprintBytes != 0UL
            ? _cachedFootprintBytes
            : ProcessMetrics.GetPhysicalFootprintBytesZeroGc();
        ArenaFxTelemetry fx = _lastFxTelemetry;
        ulong swapchainBytes = isBuiltInCpu ? 0UL : _lastSwapchainEstimatedBytes;
        ulong totalGpu = isBuiltInCpu ? 0UL : _lastAtlasUsedBytes + canvasStaging + fx.FxStagingBytes + swapchainBytes;

        return new DiagnosticsVramBreakdown
        {
            GlyphAtlasUsedBytes = _lastAtlasUsedBytes,
            CanvasCommandCount = _lastCanvasCommandCount,
            CanvasPointCount = _lastCanvasPointCount,
            CanvasStagingBytes = canvasStaging,
            SwapchainEstimatedBytes = swapchainBytes,
            TotalGpuEstimatedBytes = totalGpu,
            ProcessFootprintBytes = footprint,
            BackdropBlurPassCount = fx.BackdropBlurCount,
            LiquidGlassPassCount = fx.LiquidGlassCount,
            FxDescriptorCount = fx.FxPassCount,
            FxCorePassCount = fx.FxCoreCount,
            FxProceduralPassCount = fx.FxProceduralCount,
            InnerShadowCount = fx.InnerShadowCount,
            LightSceneCount = fx.LightSceneCount,
            LightSourceCount = fx.LightSourceCount,
            LightOccluderCount = fx.LightOccluderCount,
            FxStagingBytes = fx.FxStagingBytes,
            ComputeShadersSupported = !isBuiltInCpu && _lastComputeShadersSupported,
            ComputeDispatchCount = isBuiltInCpu ? 0u : fx.ComputeDispatchCount,
            ActiveCapabilitiesMask = fx.ActiveCapabilitiesMask,
            ActiveBackend = _lastActiveBackend,
            RequestedMode = _lastRequestedMode,
            WgpuInitialized = !isBuiltInCpu && _lastWgpuInitialized,
            CpuPixelBufferCount = isBuiltInCpu ? _lastCpuPixelBufferCount : 0,
            CpuPixelBufferBytes = isBuiltInCpu ? _lastCpuPixelBufferBytes : 0UL,
        };
    }

    private static ArenaFxTelemetry CollectArenaFxTelemetryZeroGc(FrameArena arena)
    {
        RenderCapabilities caps = arena.ActiveCapabilities;
        var result = new ArenaFxTelemetry
        {
            ComputeDispatchCount = 0u,
            ActiveCapabilitiesMask = (uint)caps,
        };

        if (arena.NodeEffectCount == 0 && arena.FxDescriptorCount == 0 && arena.LightSceneCount == 0)
        {
            return result;
        }

        bool degradeGlass = arena.AccessibilityPreferences.ShouldDegradeGlass;
        bool hasBlurCap = (caps & RenderCapabilities.BackdropBlur) != 0;
        bool hasGlassCap = (caps & RenderCapabilities.LiquidGlass) != 0;
        bool hasInnerShadowCap = (caps & RenderCapabilities.InnerShadow) != 0;
        bool hasLightCap = (caps & RenderCapabilities.SdfLighting) != 0;

        ReadOnlySpan<ElementNode> nodes = arena.ActiveNodes;
        uint maxNodes = (uint)nodes.Length;
        if (maxNodes == 0u || arena.RootNodeIndex == ElementNode.NoneIndex || arena.RootNodeIndex >= maxNodes)
        {
            return result;
        }

        uint totalBlurBudgetUsed = 0u;
        Span<uint> siblingStack = stackalloc uint[128];
        int sp = 0;
        uint cur = arena.RootNodeIndex;
        uint visited = 0u;

        while (cur != ElementNode.NoneIndex && cur < maxNodes && visited < maxNodes)
        {
            visited++;
            ref readonly ElementNode node = ref nodes[(int)cur];
            uint nextSibling = node.NextSiblingIndex;

            if (!node.Style.IsDisplayNone)
            {
                if (arena.TryGetNodeEffect(cur, out NodeEffectExt fx))
                {
                    AccumulateNodeFxTelemetryZeroGc(
                        arena,
                        cur,
                        in fx,
                        caps,
                        degradeGlass,
                        hasBlurCap,
                        hasGlassCap,
                        hasInnerShadowCap,
                        hasLightCap,
                        ref totalBlurBudgetUsed,
                        ref result);
                }

                if (node.FirstChildIndex != ElementNode.NoneIndex && node.FirstChildIndex < maxNodes)
                {
                    if (nextSibling != ElementNode.NoneIndex && nextSibling < maxNodes && sp < siblingStack.Length)
                    {
                        siblingStack[sp++] = nextSibling;
                    }

                    cur = node.FirstChildIndex;
                    continue;
                }
            }

            if (nextSibling != ElementNode.NoneIndex && nextSibling < maxNodes)
            {
                cur = nextSibling;
            }
            else if (sp > 0)
            {
                cur = siblingStack[--sp];
            }
            else
            {
                break;
            }
        }

        result.FxPassCount = result.LiquidGlassCount + result.FxCoreCount + result.FxProceduralCount;
        result.FxStagingBytes =
            ((ulong)(result.FxCoreCount + result.FxProceduralCount) * FxInstanceGpuBytes) +
            ((ulong)result.LightSceneCount * LightSceneUniformGpuBytes) +
            ((ulong)result.BackdropBlurCount * BlurPassUniformSlotBytes);
        return result;
    }

    private static void AccumulateNodeFxTelemetryZeroGc(
        FrameArena arena,
        uint nodeIndex,
        in NodeEffectExt fx,
        RenderCapabilities caps,
        bool degradeGlass,
        bool hasBlurCap,
        bool hasGlassCap,
        bool hasInnerShadowCap,
        bool hasLightCap,
        ref uint totalBlurBudgetUsed,
        ref ArenaFxTelemetry result)
    {
        ReadOnlySpan<GpuFxDescriptor> fxs = arena.GetNodeFxDescriptors(nodeIndex);
        bool hasBackdropGlassDesc = false;

        for (int f = 0; f < fxs.Length; f++)
        {
            ref readonly GpuFxDescriptor desc = ref fxs[f];
            if (desc.Kind == GpuFxKind.None || !float.IsFinite(desc.Intensity) || desc.Intensity <= 1e-4f)
            {
                continue;
            }

            if (desc.LayerMode == GpuFxLayerMode.Backdrop &&
                desc.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass)
            {
                hasBackdropGlassDesc = true;
                continue;
            }

            if (desc.Kind is GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass ||
                desc.LayerMode is not (GpuFxLayerMode.Fill or GpuFxLayerMode.Overlay))
            {
                continue;
            }

            RenderCapabilities reqCap = GetRequiredCapabilityForFxKind(desc.Kind);
            if (reqCap == RenderCapabilities.None || (caps & reqCap) == 0)
            {
                continue;
            }

            if ((byte)desc.Kind >= (byte)GpuFxKind.LiquidMetal)
            {
                result.FxProceduralCount++;
            }
            else
            {
                result.FxCoreCount++;
            }
        }

        // Native renderer (mod.rs:754-763 / emit_m6c.rs:232) consumes blur budget for foreground blur first
        // and suppresses same-node backdrop blur/glass while in_foreground_blur is active.
        bool inForegroundBlur = false;
        if (fx.ForegroundBlurPx > 0f && hasBlurCap && totalBlurBudgetUsed < MaxBlurPassesPerFrame)
        {
            result.ForegroundBlurCount++;
            totalBlurBudgetUsed++;
            inForegroundBlur = true;
        }

        if (!inForegroundBlur &&
            (fx.Flags & NodeEffectFlags.BackdropActive) != 0 &&
            !degradeGlass &&
            (fx.Flags & NodeEffectFlags.BackdropFallbackSolid) == 0 &&
            totalBlurBudgetUsed < MaxBlurPassesPerFrame)
        {
            bool activeGlass = hasBackdropGlassDesc && hasGlassCap;
            bool activeSat = (fx.Flags & NodeEffectFlags.HasBackdropSaturation) != 0 &&
                float.IsFinite(fx.BackdropSaturation) &&
                MathF.Abs(fx.BackdropSaturation - 1f) > 1e-4f;
            bool activeBlur = hasBlurCap && (fx.BackdropBlurPx > 0f || activeSat);
            if (activeBlur || activeGlass)
            {
                result.BackdropBlurCount++;
                totalBlurBudgetUsed++;
                if (activeGlass)
                {
                    result.LiquidGlassCount++;
                }
            }
        }

        if (fx.InnerShadowCount > 0 && hasInnerShadowCap)
        {
            result.InnerShadowCount += fx.InnerShadowCount;
        }

        if (fx.LightSceneIndex != 0 &&
            hasLightCap &&
            result.LightSceneCount < FrameArena.MaxLightScenes &&
            arena.TryGetNodeLightScene(nodeIndex, out LightSceneDesc lightScene) &&
            (lightScene.LightCount > 0 || (float.IsFinite(lightScene.AmbientIntensity) && lightScene.AmbientIntensity > 1e-4f)))
        {
            result.LightSceneCount++;
            result.LightSourceCount += lightScene.LightCount;
            result.LightOccluderCount += lightScene.OccluderCount;
        }
    }

    private bool ResolveComputeSupportedZeroGc(FrameLoopController controller, ComponentHost? host)
    {
        if (!controller.IsSurfaceAttached ||
            (controller.Arena.ActiveCapabilities & RenderCapabilities.ComputeShaders) == 0)
        {
            _lastViewportBackend = null;
            _lastViewportBackendSupportsCompute = false;
            return false;
        }

        IGpuViewportBackend? backend = host?.Viewports?.Backend;
        if (backend is null)
        {
            _lastViewportBackend = null;
            _lastViewportBackendSupportsCompute = false;
            return false;
        }

        if (ReferenceEquals(backend, _lastViewportBackend))
        {
            return _lastViewportBackendSupportsCompute;
        }

        try
        {
            bool supported = backend.SupportsCompute;
            _lastViewportBackend = backend;
            _lastViewportBackendSupportsCompute = supported;
            return supported;
        }
        catch (ObjectDisposedException)
        {
            _lastViewportBackend = null;
            _lastViewportBackendSupportsCompute = false;
            return false;
        }
    }

    private DiagnosticsVramBreakdown RefreshCachedVramFxLocked(DiagnosticsVramBreakdown cached)
    {
        bool hasLiveBackend = _lastActiveBackend != RaviaRendererBackendKind.Unknown;
        RaviaRendererBackendKind activeBackend = hasLiveBackend
            ? _lastActiveBackend
            : cached.ActiveBackend;
        bool isBuiltInCpu = activeBackend == RaviaRendererBackendKind.BuiltInCpu;
        ArenaFxTelemetry fx = _lastFxTelemetry;
        ulong baseGpuWithoutOldFx = cached.TotalGpuEstimatedBytes >= cached.FxStagingBytes
            ? cached.TotalGpuEstimatedBytes - cached.FxStagingBytes
            : 0UL;
        ulong totalGpu = isBuiltInCpu ? 0UL : baseGpuWithoutOldFx + fx.FxStagingBytes;
        return cached with
        {
            SwapchainEstimatedBytes = isBuiltInCpu ? 0UL : cached.SwapchainEstimatedBytes,
            BackdropBlurPassCount = fx.BackdropBlurCount,
            LiquidGlassPassCount = fx.LiquidGlassCount,
            FxDescriptorCount = fx.FxPassCount,
            FxCorePassCount = fx.FxCoreCount,
            FxProceduralPassCount = fx.FxProceduralCount,
            InnerShadowCount = fx.InnerShadowCount,
            LightSceneCount = fx.LightSceneCount,
            LightSourceCount = fx.LightSourceCount,
            LightOccluderCount = fx.LightOccluderCount,
            FxStagingBytes = fx.FxStagingBytes,
            TotalGpuEstimatedBytes = totalGpu,
            ComputeShadersSupported = !isBuiltInCpu && _lastComputeShadersSupported,
            ComputeDispatchCount = isBuiltInCpu ? 0u : fx.ComputeDispatchCount,
            ActiveCapabilitiesMask = fx.ActiveCapabilitiesMask,
            ActiveBackend = activeBackend,
            RequestedMode = hasLiveBackend ? _lastRequestedMode : cached.RequestedMode,
            WgpuInitialized = !isBuiltInCpu && (hasLiveBackend ? _lastWgpuInitialized : cached.WgpuInitialized),
            CpuPixelBufferCount = isBuiltInCpu ? (hasLiveBackend ? _lastCpuPixelBufferCount : cached.CpuPixelBufferCount) : 0,
            CpuPixelBufferBytes = isBuiltInCpu ? (hasLiveBackend ? _lastCpuPixelBufferBytes : cached.CpuPixelBufferBytes) : 0UL,
        };
    }

    private static RenderCapabilities GetRequiredCapabilityForFxKind(GpuFxKind kind) => kind switch
    {
        GpuFxKind.LiquidGlass or GpuFxKind.FlutedGlass => RenderCapabilities.LiquidGlass,
        GpuFxKind.MeshGradient => RenderCapabilities.MeshGradient,
        GpuFxKind.DitherGrain => RenderCapabilities.DitherAndGrain,
        GpuFxKind.Shimmer or GpuFxKind.BorderBeam or GpuFxKind.RingGlow => RenderCapabilities.ShimmerAndBeam,
        >= GpuFxKind.LiquidMetal and <= GpuFxKind.Sparkles => RenderCapabilities.ProceduralFx,
        _ => RenderCapabilities.None,
    };

    private static bool TryQueryImageCacheStatsFromHostBackends(ComponentHost? host, out RaviaImageCacheStats stats)
    {
        if (host is not null)
        {
            if (host.Viewports?.Backend is RaviaGpuSurface vpSurface)
            {
                stats = vpSurface.GetImageCacheStats();
                return true;
            }

            if (host.Viewports?.Backend is RaviaHeadlessRenderer vpHeadless)
            {
                stats = vpHeadless.GetImageCacheStats();
                return true;
            }

            if (host.Videos?.Backend is RaviaGpuSurface vidSurface)
            {
                stats = vidSurface.GetImageCacheStats();
                return true;
            }

            if (host.Videos?.Backend is RaviaHeadlessRenderer vidHeadless)
            {
                stats = vidHeadless.GetImageCacheStats();
                return true;
            }
        }

        stats = default;
        return false;
    }
}
