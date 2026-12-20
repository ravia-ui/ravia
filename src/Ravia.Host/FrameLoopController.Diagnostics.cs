using System.Diagnostics;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host.Diagnostics;

namespace Ravia.Host;

public sealed partial class FrameLoopController
{
    private const int MaxScreenshotByteLength = 128 * 1024 * 1024;

    private IRaviaDiagnosticsSession? _diagnosticsSession;
    private unsafe byte* _captureScratchPtr;
    private int _captureScratchCapacity;
    private RaviaRenderStats _lastRenderStats;
    private double _lastFrameCpuMs;
    private FramePhaseTimings _lastFrameTimings;
    private bool _suppressAfterRenderSync;

    /// <summary>Active ping-pong <see cref="FrameArena"/> managed by this controller.</summary>
    public FrameArena Arena => _arena;

    /// <summary>Hosted <see cref="IRaviaScene"/> driven by this controller.</summary>
    public IRaviaScene Scene => _scene;

    /// <summary>Render statistics recorded on the most recently submitted GPU frame.</summary>
    public RaviaRenderStats LastRenderStats => _lastRenderStats;

    /// <summary>Elapsed CPU duration in milliseconds of the most recently executed frame step.</summary>
    public double LastFrameCpuMs => _lastFrameCpuMs;

    /// <summary>Per-frame CPU phase timing breakdown recorded on the most recently executed frame step.</summary>
    public FramePhaseTimings LastFrameTimings => _lastFrameTimings;

    /// <summary>Queries live GPU image cache VRAM telemetry from the active renderer when supported and attached.</summary>
    public bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        if (!_surfaceAttached)
        {
            stats = default;
            return false;
        }

        return _renderer.TryGetImageCacheStats(out stats);
    }

    /// <summary>Currently attached <see cref="IRaviaDiagnosticsSession"/>, or <c>null</c> when detached.</summary>
    public IRaviaDiagnosticsSession? DiagnosticsSession => _diagnosticsSession;

    /// <summary>
    /// Attaches or detaches an <see cref="IRaviaDiagnosticsSession"/> and wires synchronous/asynchronous
    /// component exception forwarding on the underlying <see cref="ComponentHost"/>.
    /// </summary>
    public void AttachDiagnosticsSession(IRaviaDiagnosticsSession? session)
    {
        _diagnosticsSession = session;
        ComponentHost? host = _scene.DiagnosticsComponentHost;
        if (host is not null)
        {
            host.SetDiagnosticsErrorSink(session is null ? null : session.RecordRuntimeError);
        }

        if (session is null)
        {
            FreeCaptureScratch();
        }
        else if (session.IsOverlayActive)
        {
            _layoutDirty = true;
        }
    }

    /// <summary>
    /// Disposes any attached <see cref="IRaviaDiagnosticsSession"/> and releases reusable unmanaged screenshot scratch memory.
    /// </summary>
    public void ReleaseDiagnosticsResources()
    {
        IRaviaDiagnosticsSession? session = _diagnosticsSession;
        _diagnosticsSession = null;
        _scene.DiagnosticsComponentHost?.SetDiagnosticsErrorSink(null);
        session?.Dispose();
        FreeCaptureScratch();
    }

    /// <summary>
    /// Captures the active window or headless target into a tightly packed <c>Rgba8Unorm</c> byte array,
    /// flushing any pending dirty frame (and temporarily unsuppressing focused mobile <c>&lt;TextInput&gt;</c>
    /// GPU glyphs without disturbing the native OS text overlay). Returns <c>false</c> when detached or unconfigured.
    /// </summary>
    public unsafe bool TryCaptureScreenshotRgba8(out byte[] rgbaBytes, out int width, out int height)
    {
        rgbaBytes = Array.Empty<byte>();
        width = 0;
        height = 0;

        if (_isolated || _stepping || !SurfaceEligible || !Recovery.Eligible)
        {
            return false;
        }

        bool restoreMobileOverlay = _scene.HasSuppressedMobileGpuText;
        try
        {
            if (restoreMobileOverlay)
            {
                _suppressAfterRenderSync = true;
                SceneInvalidation inv = default;
                _scene.SetUseNativeTextInputOverlayForCapture(enabled: false, ref inv);
                MergeInvalidation(in inv);
                _layoutDirty = true;
            }

            if (IsDirty)
            {
                if (StepIfDirty().Kind is FrameStepKind.Idle or FrameStepKind.SurfaceTimeout) return false;
            }

            _renderer.GetConfiguredDimensions(out uint physW, out uint physH);
            if (physW == 0 || physH == 0)
            {
                physW = _metrics.PhysicalWidth;
                physH = _metrics.PhysicalHeight;
            }

            if (physW == 0 || physH == 0)
            {
                return false;
            }

            long byteLen64 = (long)physW * physH * 4L;
            if (byteLen64 <= 0 || byteLen64 > MaxScreenshotByteLength)
            {
                return false;
            }

            int byteLen = (int)byteLen64;
            Span<byte> scratch = EnsureCaptureScratch(byteLen);
            RaviaStatus status = _renderer.TryCaptureRgba8(scratch, out uint capW, out uint capH, out _);
            if (status == RaviaStatus.CacheInvalidated)
            {
                _layoutDirty = true;
                if (StepIfDirty().Kind is FrameStepKind.Idle or FrameStepKind.SurfaceTimeout) return false;
                _renderer.GetConfiguredDimensions(out physW, out physH);
                if (physW == 0 || physH == 0)
                {
                    physW = _metrics.PhysicalWidth;
                    physH = _metrics.PhysicalHeight;
                }

                byteLen64 = (long)physW * physH * 4L;
                if (byteLen64 <= 0 || byteLen64 > MaxScreenshotByteLength)
                {
                    return false;
                }

                byteLen = (int)byteLen64;
                scratch = EnsureCaptureScratch(byteLen);
                status = _renderer.TryCaptureRgba8(scratch, out capW, out capH, out _);
            }

            if (status != RaviaStatus.Ok || capW == 0 || capH == 0)
            {
                return false;
            }

            long actualBytes64 = (long)capW * capH * 4L;
            if (actualBytes64 <= 0 || actualBytes64 > scratch.Length)
            {
                return false;
            }

            int actualBytes = (int)actualBytes64;
            rgbaBytes = new byte[actualBytes];
            scratch[..actualBytes].CopyTo(rgbaBytes);
            width = (int)capW;
            height = (int)capH;
            return true;
        }
        finally
        {
            if (restoreMobileOverlay)
            {
                SceneInvalidation restoreInv = default;
                _scene.SetUseNativeTextInputOverlayForCapture(enabled: true, ref restoreInv);
                MergeInvalidation(in restoreInv);
                _layoutDirty = true;
                _suppressAfterRenderSync = false;
            }
        }
    }

    private long SampleDiagnosticsThreadAllocBeforeFrame() =>
        RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null
            ? GC.GetAllocatedBytesForCurrentThread()
            : -1L;

    private bool RunComputeLayoutOnlyTimed(bool recordPhaseTimings, ref long layoutTicks)
    {
        long start = recordPhaseTimings ? Stopwatch.GetTimestamp() : 0L;
        bool ok = _renderer.ComputeLayoutOnly(_arena);
        if (recordPhaseTimings)
        {
            layoutTicks += Stopwatch.GetTimestamp() - start;
        }

        return ok;
    }

    private RaviaRenderStats RenderFrameWithDiagnosticsOverlayIfActive(
        bool hasFreshLayout,
        long frameStartTimestamp,
        long diagAllocBefore,
        long buildTicks,
        long layoutTicks,
        out long renderedFrameGen,
        out long frameAllocBytes)
    {
        frameAllocBytes = 0;
        RaviaRenderStats stats;
        if (!RaviaDiagnosticsRegistry.IsSupported || _diagnosticsSession is not { } session)
        {
            stats = PresentFull(out renderedFrameGen);
            if (SubmissionFailed) return default;
            _lastRenderStats = stats;
            _lastFrameCpuMs = Stopwatch.GetElapsedTime(frameStartTimestamp).TotalMilliseconds;
            frameAllocBytes = 0L;
            return stats;
        }

        bool overlayActive = session.IsOverlayActive;
        bool needPreLayout = !hasFreshLayout &&
            (session.NeedsPreOverlayLayoutBoxes || (session.IsProfilerRecording && !overlayActive));
        if (needPreLayout)
        {
            hasFreshLayout = RunComputeLayoutOnlyTimed(recordPhaseTimings: true, ref layoutTicks);
        }

        bool layoutIncludedInGpu = !hasFreshLayout;
        long gpuStart;
        if (overlayActive && _arena.BeginDiagnosticsOverlayPass(out FrameBuilder overlayBuilder, out ArenaOverlayCheckpoint checkpoint))
        {
            try
            {
                session.AppendOverlay(ref overlayBuilder, this, _arena);
                gpuStart = Stopwatch.GetTimestamp();
                stats = PresentFull(out renderedFrameGen);
            }
            finally
            {
                _arena.RestoreOverlayCheckpoint(in checkpoint);
            }
        }
        else
        {
            gpuStart = Stopwatch.GetTimestamp();
            stats = PresentFull(out renderedFrameGen);
        }

        if (SubmissionFailed) return default;
        long gpuTicks = Stopwatch.GetTimestamp() - gpuStart;
        double totalMs = Stopwatch.GetElapsedTime(frameStartTimestamp).TotalMilliseconds;
        _lastRenderStats = stats;
        _lastFrameCpuMs = totalMs;
        ComponentHost? host = _scene.DiagnosticsComponentHost;
        _lastFrameTimings = new FramePhaseTimings(
            TicksToMilliseconds(buildTicks),
            TicksToMilliseconds(layoutTicks),
            TicksToMilliseconds(gpuTicks),
            totalMs,
            layoutIncludedInGpu,
            FrameStepKind.FullRender,
            host?.LastFrameMemoHitCount ?? 0,
            host?.LastFrameMemoMissCount ?? 0);
        frameAllocBytes = diagAllocBefore >= 0L
            ? Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - diagAllocBefore)
            : 0L;
        return stats;
    }

    private void NotifyDiagnosticsAfterFrame(in RaviaRenderStats stats, long frameAllocBytes)
    {
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null)
        {
            _diagnosticsSession.OnAfterFrame(this, in stats, frameAllocBytes);
        }
    }

    private void RecordCachedFrameTelemetry(
        long frameStartTimestamp,
        long diagAllocBefore,
        long gpuTicks,
        FrameStepKind stepKind,
        in RaviaRenderStats stats)
    {
        double totalMs = Stopwatch.GetElapsedTime(frameStartTimestamp).TotalMilliseconds;
        _lastRenderStats = stats;
        _lastFrameCpuMs = totalMs;
        if (RaviaDiagnosticsRegistry.IsSupported && _diagnosticsSession is not null)
        {
            _lastFrameTimings = new FramePhaseTimings(
                buildMs: 0d,
                layoutMs: 0d,
                gpuMs: TicksToMilliseconds(gpuTicks),
                totalMs: totalMs,
                layoutIncludedInGpu: false,
                stepKind: stepKind,
                memoHits: 0,
                memoMisses: 0);
            long allocBytes = diagAllocBefore >= 0L
                ? Math.Max(0L, GC.GetAllocatedBytesForCurrentThread() - diagAllocBefore)
                : 0L;
            _diagnosticsSession.OnAfterFrame(this, in stats, allocBytes);
        }
    }

    private static double TicksToMilliseconds(long ticks) =>
        ticks <= 0L ? 0d : ticks * (1000.0 / Stopwatch.Frequency);

    private unsafe Span<byte> EnsureCaptureScratch(int requiredBytes)
    {
        if (_captureScratchPtr == null || _captureScratchCapacity < requiredBytes)
        {
            if (_captureScratchPtr != null)
            {
                NativeMemory.Free(_captureScratchPtr);
                _captureScratchPtr = null;
                _captureScratchCapacity = 0;
            }

            _captureScratchPtr = (byte*)NativeMemory.Alloc((nuint)requiredBytes);
            _captureScratchCapacity = requiredBytes;
        }

        return new Span<byte>(_captureScratchPtr, requiredBytes);
    }

    private unsafe void FreeCaptureScratch()
    {
        if (_captureScratchPtr != null)
        {
            NativeMemory.Free(_captureScratchPtr);
            _captureScratchPtr = null;
            _captureScratchCapacity = 0;
        }
    }
}
