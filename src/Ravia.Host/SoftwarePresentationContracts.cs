using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// Lane D native OS CPU bitmap presentation seam (<c>M14</c> <c>SW2</c>), implemented by macOS
/// CoreGraphics/<c>CALayer</c> presentation (<c>D7a</c>/<c>D7b</c>), Win32/Wayland/X11 presenters (<c>M9</c>),
/// and deterministic test doubles (<c>Ravia.Testing</c>).
/// </summary>
/// <remarks>
/// <see cref="Present"/> MUST copy or upload pixel bytes synchronously before returning so the caller can
/// release its <see cref="RaviaCpuPixelLease"/> immediately with zero dangling pointers.
/// </remarks>
public interface ICpuBitmapPresenter : IDisposable
{
    /// <summary>Physical pixel width of the most recently presented or configured backing surface.</summary>
    uint PresentedWidth { get; }

    /// <summary>Physical pixel height of the most recently presented or configured backing surface.</summary>
    uint PresentedHeight { get; }

    /// <summary>Most recently configured logical-to-physical DPI scale factor.</summary>
    float DpiScale { get; }

    /// <summary>Preferred native CPU pixel layout for zero-swizzle OS presentation.</summary>
    RaviaCpuPixelFormat PreferredPixelFormat { get; }

    /// <summary>
    /// Number of active CPU pixel backing buffers owned or retained by this presenter alongside the
    /// renderer's frame buffer (<c>M9.0</c> <c>D1</c>, defaults to <c>1</c>; double-buffered OS presenters override to <c>2</c>).
    /// </summary>
    int ActiveBufferCount => 1;

    /// <summary>
    /// Synchronously presents <paramref name="pixels"/> at <paramref name="dpiScale"/> onto the native
    /// window backing surface (0 B steady-state managed GC).
    /// </summary>
    RaviaStatus Present(in RaviaCpuPixelBufferView pixels, float dpiScale);

    /// <summary>Updates backing surface geometry after window resize or display DPI change.</summary>
    void Resize(uint physicalWidth, uint physicalHeight, float dpiScale);

    /// <summary>Marks the OS backing view dirty for expose / repaint without requiring a new CPU render.</summary>
    void Invalidate();

    /// <summary>Clears any displayed bitmap content (e.g., on teardown or hide).</summary>
    void Clear();
}

/// <summary>
/// Result of a single hardware, system-software, CPU renderer, or bitmap presenter startup probe attempt
/// (<c>M14</c> <c>SW1</c>).
/// </summary>
/// <param name="Succeeded">True when the probed backend or presenter initialized cleanly.</param>
/// <param name="BackendKind">Backend class probed.</param>
/// <param name="FailureStage">Failure stage on error, or <see cref="RaviaRendererFailureStage.None"/> on success.</param>
/// <param name="Status">Structured native/host status code.</param>
/// <param name="AdapterName">Optional cached adapter label on success.</param>
/// <param name="Detail">Optional diagnostic failure detail.</param>
/// <param name="IsFallbackAdapter">True when the probed adapter was a system software / fallback adapter.</param>
public readonly record struct RaviaStartupProbeOutcome(
    bool Succeeded,
    RaviaRendererBackendKind BackendKind,
    RaviaRendererFailureStage FailureStage,
    RaviaStatus Status,
    string? AdapterName = null,
    string? Detail = null,
    bool IsFallbackAdapter = false)
{
    /// <summary>Creates a successful startup probe outcome.</summary>
    public static RaviaStartupProbeOutcome Ok(
        RaviaRendererBackendKind backendKind,
        string? adapterName = null,
        bool isFallbackAdapter = false) =>
        new(
            Succeeded: true,
            BackendKind: backendKind,
            FailureStage: RaviaRendererFailureStage.None,
            Status: RaviaStatus.Ok,
            AdapterName: adapterName,
            Detail: null,
            IsFallbackAdapter: isFallbackAdapter);

    /// <summary>Creates a failed startup probe outcome.</summary>
    public static RaviaStartupProbeOutcome Fail(
        RaviaRendererBackendKind backendKind,
        RaviaRendererFailureStage failureStage,
        RaviaStatus status,
        string? detail = null,
        bool isFallbackAdapter = false) =>
        new(
            Succeeded: false,
            BackendKind: backendKind,
            FailureStage: failureStage,
            Status: status,
            AdapterName: null,
            Detail: detail,
            IsFallbackAdapter: isFallbackAdapter);
}

/// <summary>
/// Injectable startup-selection probe seam (<c>M14</c>) allowing <c>D7a</c>/<c>D7b</c> and
/// <c>Ravia.Testing</c> to exercise hardware retries, system-software adapters, built-in CPU
/// fallback, and terminal failures deterministically without mutating real OS graphics drivers.
/// </summary>
public interface IRendererStartupProbe
{
    /// <summary>True when Ravia's built-in CPU software renderer is compiled into the active native library.</summary>
    bool IsSoftwareCompiled { get; }

    /// <summary>Bounded maximum number of hardware adapter/device creation attempts (must be <c>&gt;= 1</c>).</summary>
    int MaxHardwareAttempts { get; }

    /// <summary>Attempts to initialize a hardware GPU surface/device for <paramref name="attemptIndex"/>.</summary>
    RaviaStartupProbeOutcome TryCreateHardware(int attemptIndex, bool disallowSystemSoftwareAdapter);

    /// <summary>Attempts to initialize a system software GPU adapter (e.g., WARP / Lavapipe via <c>wgpu</c>).</summary>
    RaviaStartupProbeOutcome TryCreateSystemSoftware();

    /// <summary>Attempts to initialize the built-in <c>tiny-skia</c> CPU renderer without touching <c>wgpu</c>.</summary>
    RaviaStartupProbeOutcome TryCreateBuiltInCpu(uint physicalWidth, uint physicalHeight, ulong maxImageCacheBytes);

    /// <summary>Attempts to initialize the OS native CPU bitmap presenter for the target window.</summary>
    RaviaStartupProbeOutcome TryCreateCpuPresenter(uint physicalWidth, uint physicalHeight, float dpiScale);
}
