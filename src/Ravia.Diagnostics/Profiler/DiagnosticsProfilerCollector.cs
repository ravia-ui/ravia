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

    // 500 ms throttled zero-GC physical RAM cache for Perf Pill rendering.
    private long _lastFootprintTimestamp;
    private ulong _cachedFootprintBytes;

    // Lightweight zero-GC cached VRAM snapshot fields updated on UI thread.
    private ulong _lastAtlasUsedBytes;
    private uint _lastCanvasCommandCount;
    private uint _lastCanvasPointCount;
    private ulong _lastSwapchainEstimatedBytes;
    private DiagnosticsVramBreakdown? _cachedVram;

    /// <summary>Smoothed frames-per-second estimate (0 B GC read).</summary>
    public double CurrentFps => Volatile.Read(ref _ewmaFps);

    /// <summary>Total CPU milliseconds of the most recently recorded frame (0 B GC read).</summary>
    public double LastTotalMs => Volatile.Read(ref _lastTotalMs);

    /// <summary>GPU draw call count of the most recently recorded frame (0 B GC read).</summary>
    public uint LastDrawCalls => Volatile.Read(ref _lastDrawCalls);

    /// <summary>Managed heap allocation bytes of the most recently recorded frame (0 B GC read).</summary>
    public long LastAllocBytes => Volatile.Read(ref _lastAllocBytes);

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

        Volatile.Write(ref _ewmaFps, nextFps);
        Volatile.Write(ref _lastTotalMs, totalMs);
        Volatile.Write(ref _lastDrawCalls, stats.DrawCalls);
        Volatile.Write(ref _lastAllocBytes, Math.Max(0L, frameAllocatedBytes));

        _lastAtlasUsedBytes = stats.AtlasUsedBytes;
        _lastCanvasCommandCount = controller.Arena.CanvasCommandCount;
        _lastCanvasPointCount = controller.Arena.CanvasPointCount;
        ViewportMetrics metrics = controller.CurrentMetrics;
        _lastSwapchainEstimatedBytes = controller.IsSurfaceAttached
            ? (ulong)metrics.PhysicalWidth * metrics.PhysicalHeight * 4UL * 2UL
            : 0UL;
        _ = GetOrRefreshFootprintBytesZeroGc();

        long utcMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        lock (_lock)
        {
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

        ulong processFootprint = ProcessMetrics.GetPhysicalFootprintBytes();
        uint canvasCmds = controller.Arena.CanvasCommandCount;
        uint canvasPts = controller.Arena.CanvasPointCount;
        ulong canvasStagingBytes = (canvasCmds * 64UL) + (canvasPts * 8UL);

        ulong glyphAtlasBytes = 0UL;
        RaviaImageCacheStats imageStats = default;
        GpuViewportStats viewportStats = default;
        VideoGpuStats videoStats = default;
        ulong swapchainBytes = 0UL;

        if (controller.IsSurfaceAttached)
        {
            ViewportMetrics metrics = controller.CurrentMetrics;
            swapchainBytes = (ulong)metrics.PhysicalWidth * metrics.PhysicalHeight * 4UL * 2UL;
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

            try
            {
                if (host?.Viewports is { } viewports)
                {
                    viewportStats = viewports.GetStats();
                }
            }
            catch (ObjectDisposedException)
            {
                viewportStats = default;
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

        ulong totalGpuBytes =
            glyphAtlasBytes +
            imageStats.ResidentBytes +
            viewportStats.ResidentBytes +
            videoStats.ResidentBytes +
            canvasStagingBytes +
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
        };

        lock (_lock)
        {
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
            vram = _cachedVram ?? BuildFallbackVramLocked();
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
        }

        Volatile.Write(ref _ewmaFps, 0d);
    }

    private DiagnosticsVramBreakdown BuildFallbackVramLocked()
    {
        ulong canvasStaging = (_lastCanvasCommandCount * 64UL) + (_lastCanvasPointCount * 8UL);
        ulong footprint = _cachedFootprintBytes != 0UL
            ? _cachedFootprintBytes
            : ProcessMetrics.GetPhysicalFootprintBytesZeroGc();
        ulong totalGpu = _lastAtlasUsedBytes + canvasStaging + _lastSwapchainEstimatedBytes;

        return new DiagnosticsVramBreakdown
        {
            GlyphAtlasUsedBytes = _lastAtlasUsedBytes,
            CanvasCommandCount = _lastCanvasCommandCount,
            CanvasPointCount = _lastCanvasPointCount,
            CanvasStagingBytes = canvasStaging,
            SwapchainEstimatedBytes = _lastSwapchainEstimatedBytes,
            TotalGpuEstimatedBytes = totalGpu,
            ProcessFootprintBytes = footprint,
        };
    }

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
