using Ravia.Gpu;
using Ravia.Host;

namespace Ravia.Testing;

public partial class RaviaTestHost
{
    /// <summary>Resolved <c>M14</c> <c>SW1</c> renderer policy for this test host.</summary>
    public RaviaRendererResolution RendererResolution => _renderer.Resolution;

    /// <summary>
    /// Bounded startup attempt history recorded during initial renderer activation (never polluted by post-startup resizes).
    /// </summary>
    public IReadOnlyList<RaviaRendererAttemptRecord> RendererStartupAttempts => _renderer.StartupAttempts;

    /// <summary>Last terminal renderer selection failure recorded on this host, if any.</summary>
    public RaviaRendererFailureInfo? LastRendererFailure => _renderer.LastFailure;

    /// <summary>
    /// Number of active CPU pixel buffers currently allocated by the test host (<c>0</c> in GPU or layout-only mode,
    /// <c>1</c> or <c>2</c> in active CPU mode).
    /// </summary>
    public int ActivePixelBufferCount => _renderer.ActivePixelBufferCount;

    /// <summary>
    /// Creates a forced <see cref="RaviaRendererMode.SoftwareOnly"/> test host that never initializes <c>wgpu</c>,
    /// defaulting to eager CPU pixel producer activation (<paramref name="eagerActivate"/> = <c>true</c>) and
    /// bounded <c>48 MiB</c> CPU image cache budget (<c>M14</c> <c>E7a</c>).
    /// </summary>
    public static RaviaTestHost<TRoot> CreateSoftwareOnly<TRoot>(
        TRoot root,
        float logicalWidth = 960f,
        float logicalHeight = 620f,
        float dpiScale = 1f,
        Func<uint, uint, ICpuPixelProducer>? cpuPixelProducerFactory = null,
        bool useDeterministicTestFont = true,
        bool eagerActivate = true)
        where TRoot : RaviaComponent =>
        Create(
            root,
            RaviaTestHostOptions.ForSoftwareOnly(
                logicalWidth,
                logicalHeight,
                dpiScale,
                cpuPixelProducerFactory,
                useDeterministicTestFont,
                eagerActivate));

    /// <summary>
    /// Creates a forced <see cref="RaviaRendererMode.HardwareOnly"/> GPU test host, defaulting to eager headless
    /// GPU activation (<paramref name="eagerActivate"/> = <c>true</c>) (<c>M14</c> <c>E7a</c>).
    /// </summary>
    public static RaviaTestHost<TRoot> CreateHardwareOnly<TRoot>(
        TRoot root,
        float logicalWidth = 960f,
        float logicalHeight = 620f,
        float dpiScale = 1f,
        bool useDeterministicTestFont = true,
        bool eagerActivate = true)
        where TRoot : RaviaComponent =>
        Create(
            root,
            RaviaTestHostOptions.ForHardwareOnly(
                logicalWidth,
                logicalHeight,
                dpiScale,
                useDeterministicTestFont,
                eagerActivate));

    /// <summary>
    /// Asserts that this test host has never initialized <c>wgpu</c> and is actively running on
    /// <see cref="RaviaRendererBackendKind.BuiltInCpu"/>.
    /// </summary>
    /// <exception cref="RaviaAssertionException">Thrown if <c>wgpu</c> was initialized or another backend is active.</exception>
    public void AssertNoWgpuInitialized()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        RaviaRendererInfo info = RendererInfo;
        if (info.WgpuInitialized || info.ActiveBackend != RaviaRendererBackendKind.BuiltInCpu)
        {
            throw new RaviaAssertionException(
                $"Expected BuiltInCpu backend with WgpuInitialized=false, but observed ActiveBackend={info.ActiveBackend}, WgpuInitialized={info.WgpuInitialized}, RequestedMode={info.RequestedMode}.");
        }
    }

    /// <summary>
    /// Compares this host's laid-out <see cref="UiTreeSnapshot"/> against <paramref name="other"/> using
    /// <see cref="LayoutParityComparer.Compare"/> and throws <see cref="RaviaAssertionException"/> on any drift.
    /// </summary>
    public LayoutParityReport AssertLayoutMatches(RaviaTestHost other, float maxRectDriftPx = 0f)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(other);

        LayoutParityReport report = LayoutParityComparer.Compare(GetTree(), other.GetTree(), maxRectDriftPx);
        if (!report.Passed)
        {
            throw new RaviaAssertionException(report.Summary);
        }

        return report;
    }

    internal void EnsureRendererActivated(out bool newlyActivated)
    {
        _renderer.EnsureGpuRenderer(out newlyActivated);
        if (ApplyPendingAutoFallbackCapabilityDowngrade())
        {
            newlyActivated = true;
        }
    }

    internal bool ApplyPendingAutoFallbackCapabilityDowngrade()
    {
        if (_renderer.ConsumeAutoFallbackCapabilityDowngrade() && _options.InitialRenderCapabilities is null)
        {
            _ = _controller.SetRenderCapabilities(RenderCapabilities.None);
            return true;
        }

        return false;
    }

    internal bool TryGetImageCacheStats(out RaviaImageCacheStats stats)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return _renderer.TryGetImageCacheStats(out stats);
    }

    internal FrameStepResult DispatchTextInputUtf8Sync(ReadOnlySpan<byte> utf8)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            _ = _controller.HandleTextInput(utf8);
            _ = DrainUiQueue();
            return StepControllerWithMetrics();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    internal FrameStepResult DispatchKeyDownSync(KeyCode key, KeyModifiers modifiers = KeyModifiers.None)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            _ = _controller.HandleKeyDown(key, modifiers);
            _ = DrainUiQueue();
            return StepControllerWithMetrics();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    internal FrameStepResult DispatchWheelScrollSync(float x, float y, float deltaY)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            var ev = new PointerInputEvent(
                PointerEventKind.Scroll,
                x,
                y,
                scrollDeltaX: 0f,
                scrollDeltaY: deltaY,
                scrollPhase: ScrollPhase.None,
                precise: true,
                modality: InputModality.Pointer);
            _ = _controller.HandlePointerEvent(in ev);
            _ = DrainUiQueue();
            return StepControllerWithMetrics();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    internal FrameStepResult StepDirtyFrameSync()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        SynchronizationContext? previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(_syncContext);
        try
        {
            _ = DrainUiQueue();
            _controller.MarkDirty();
            return StepControllerWithMetrics();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }
}
