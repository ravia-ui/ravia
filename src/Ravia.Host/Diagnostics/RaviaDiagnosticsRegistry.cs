using System.Diagnostics.CodeAnalysis;
using Ravia.Gpu;

namespace Ravia.Host;

/// <summary>
/// UI-thread dispatch and optional window-resize seam supplied by desktop, mobile, and test hosts
/// to an attached <see cref="IRaviaDiagnosticsSession"/>.
/// </summary>
public interface IDiagnosticsHostDispatcher
{
    /// <summary>
    /// <c>true</c> on live-vsync OS hosts (<c>RaviaApp</c>, <c>IosRaviaAppDelegate</c>, <c>AndroidRaviaActivity</c>)
    /// where gesture hold/drag steps pace via wall-clock delays and OS display links; <c>false</c> on manual-clock test harnesses.
    /// </summary>
    bool IsLiveClockHost { get; }

    /// <summary><c>true</c> when the caller is executing on the owning Ravia UI thread.</summary>
    bool IsUiThread { get; }

    /// <summary>
    /// Enqueues <paramref name="callback"/> onto the owning UI thread and schedules an immediate frame wakeup
    /// if the controller becomes dirty or has active animations. Returns <c>false</c> if the host has shut down.
    /// </summary>
    bool TryPost(Action callback);

    /// <summary><c>true</c> when the host supports programmatic logical viewport resizing (desktop &amp; test hosts).</summary>
    bool CanResizeWindow => false;

    /// <summary>Resizes the host window or viewport to (<paramref name="logicalWidth"/>, <paramref name="logicalHeight"/>) in logical points.</summary>
    void ResizeWindow(float logicalWidth, float logicalHeight)
    {
        _ = logicalWidth;
        _ = logicalHeight;
    }
}

/// <summary>
/// Cold-path startup selection summary forwarded from desktop hosts to <see cref="IRaviaDiagnosticsSession"/>
/// when <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is <c>true</c> (<c>0 B</c> in Release NativeAOT).
/// </summary>
/// <param name="TotalAttempts">Total startup probe attempts executed during primary window initialization.</param>
/// <param name="WgpuProbed"><c>true</c> when <c>wgpu</c> was probed at any point during startup selection.</param>
/// <param name="Attempts">Optional snapshot of individual startup probe attempts.</param>
public readonly record struct RaviaDiagnosticsRendererStartupSummary(
    int TotalAttempts,
    bool WgpuProbed,
    RaviaRendererAttemptRecord[]? Attempts = null);

/// <summary>
/// Options passed when attaching a <see cref="IRaviaDiagnosticsSession"/> to a running host.
/// </summary>
/// <param name="ApplicationTitle">Display name or bundle identifier of the hosted application.</param>
/// <param name="Port">Explicit loopback TCP port override, or <c>null</c> to use <c>RAVIA_DIAGNOSTICS_PORT</c> / default <c>5921</c>.</param>
/// <param name="AuthToken">Optional bearer token required on WebSocket HTTP Upgrade requests.</param>
/// <param name="RendererStartup">Optional startup backend-selection summary captured during host initialization.</param>
public readonly record struct RaviaDiagnosticsHostOptions(
    string ApplicationTitle,
    int? Port = null,
    string? AuthToken = null,
    RaviaDiagnosticsRendererStartupSummary? RendererStartup = null);

/// <summary>
/// Pluggable live diagnostics session attached to <see cref="FrameLoopController"/> when
/// <see cref="RaviaDiagnosticsRegistry.IsSupported"/> is <c>true</c>.
/// </summary>
public interface IRaviaDiagnosticsSession : IDisposable
{
    /// <summary>Bound loopback WebSocket endpoint (<c>ws://127.0.0.1:&lt;port&gt;/</c>), or <c>null</c> if unbound.</summary>
    Uri? BoundEndpoint { get; }

    /// <summary><c>true</c> while the in-engine GPU Box-Model, Memoization-Flash, Safe-Area, or HUD overlay is visible.</summary>
    bool IsOverlayActive { get; }

    /// <summary><c>true</c> while interactive Tap-to-Pick element selection mode is active.</summary>
    bool IsPickModeActive { get; }

    /// <summary>
    /// <c>true</c> while at least one diagnostics client or overlay is actively recording per-frame phase
    /// and memoization profiling telemetry (<c>false</c> when detached so zero extra layout passes run).
    /// </summary>
    bool IsProfilerRecording => false;

    /// <summary>
    /// <c>true</c> when the active diagnostics overlay requires laid-out app element bounding boxes
    /// before <see cref="AppendOverlay"/> executes (Box-Model, Tap-to-Pick, or Memoization-Flash).
    /// </summary>
    bool NeedsPreOverlayLayoutBoxes => IsOverlayActive;

    /// <summary>
    /// Intercepts host key-down events (e.g., <see cref="KeyCode.F12"/> to toggle overlay / Tap-to-Pick on desktop).
    /// </summary>
    bool HandleKeyDown(KeyCode key, KeyModifiers modifiers, FrameLoopController controller);

    /// <summary>
    /// Intercepts host key-down events with key-repeat awareness (e.g., ignoring key-repeat on <c>Cmd+Shift+D</c>).
    /// </summary>
    bool HandleKeyDown(KeyCode key, KeyModifiers modifiers, bool isRepeat, FrameLoopController controller) =>
        HandleKeyDown(key, modifiers, controller);

    /// <summary>
    /// Intercepts raw multi-touch events for on-device diagnostics gestures (e.g., 3-finger long-press Dev Menu, 0 B GC).
    /// Returns <c>true</c> when the diagnostics gesture triggered and active app touch gestures should reset.
    /// </summary>
    bool InterceptTouchEvent(in TouchInputEvent e, FrameLoopController controller)
    {
        _ = e;
        _ = controller;
        return false;
    }

    /// <summary>
    /// Advances any active demand-driven diagnostics gesture timer (e.g., 3-finger hold) by <paramref name="deltaTimeSeconds"/> (0 B GC).
    /// Returns <c>true</c> when the gesture fired and active app touch gestures should reset.
    /// </summary>
    bool TickDiagnosticsGesture(float deltaTimeSeconds, FrameLoopController controller)
    {
        _ = deltaTimeSeconds;
        _ = controller;
        return false;
    }

    /// <summary>Remaining seconds until the active diagnostics gesture timer fires, or <c>-1</c> when idle (0% idle CPU).</summary>
    float NextDiagnosticsGestureDelaySeconds => -1f;

    /// <summary>
    /// Intercepts pointer hover/click events while <see cref="IsPickModeActive"/> is <c>true</c> (0 B GC).
    /// </summary>
    bool InterceptPointerEvent(in PointerInputEvent e, FrameLoopController controller, FrameArena arena);

    /// <summary>Notifies the diagnostics session when host pointer interaction is cancelled so overlay latches reset (0 B GC).</summary>
    void OnPointerCancel() { }

    /// <summary>
    /// Appends the single-pass diagnostics <see cref="StyleFlags.OverlayPortal"/> into <paramref name="builder"/>
    /// immediately before <c>RenderFrame</c> (rolled back via <see cref="ArenaOverlayCheckpoint"/> right after submission; 0 B GC).
    /// </summary>
    void AppendOverlay(scoped ref FrameBuilder builder, FrameLoopController controller, FrameArena arena);

    /// <summary>
    /// Notifies the diagnostics session after a frame completes so frame telemetry and settle waiters update cleanly.
    /// </summary>
    void OnAfterFrame(FrameLoopController controller, in RaviaRenderStats stats, long frameAllocatedBytes = 0);

    /// <summary>Records an unhandled synchronous or asynchronous component/UI exception into the bounded ring buffer.</summary>
    void RecordRuntimeError(Exception exception, string source);
}

/// <summary>
/// Trim-friendly registration seam allowing <c>Ravia.Diagnostics</c> to auto-attach in <c>Debug</c>
/// (and <c>EnableRaviaDiagnostics=true</c> builds) while keeping <c>Ravia.Host</c> 100% free of
/// <c>Ravia.Diagnostics</c> references and compiling away to 0 B in standard <c>Release</c> NativeAOT builds.
/// </summary>
public static class RaviaDiagnosticsRegistry
{
    private static readonly bool s_isSupported =
        !AppContext.TryGetSwitch("Ravia.Diagnostics.IsSupported", out bool isEnabled) || isEnabled;

    private static Func<FrameLoopController, IDiagnosticsHostDispatcher, RaviaDiagnosticsHostOptions, IRaviaDiagnosticsSession?>? s_factory;
    private static Func<HttpMessageHandler, HttpMessageHandler>? s_httpHandlerWrapper;

    /// <summary>
    /// Compile-time trimmable feature switch (<c>Ravia.Diagnostics.IsSupported</c>). Defaults to <c>true</c> in
    /// <c>Debug</c> and <c>EnableRaviaDiagnostics=true</c> builds; constant-folded to <c>false</c> in standard <c>Release</c> builds.
    /// </summary>
    [FeatureSwitchDefinition("Ravia.Diagnostics.IsSupported")]
    public static bool IsSupported => s_isSupported;

    /// <summary>Registers the session factory invoked when hosts start up.</summary>
    public static void RegisterFactory(
        Func<FrameLoopController, IDiagnosticsHostDispatcher, RaviaDiagnosticsHostOptions, IRaviaDiagnosticsSession?>? factory)
    {
        Volatile.Write(ref s_factory, factory);
    }

    /// <summary>
    /// Registers the optional HTTP inspector handler wrapper supplied by <c>Ravia.Diagnostics</c> in
    /// <c>Debug</c> / <c>EnableRaviaDiagnostics=true</c> builds.
    /// </summary>
    public static void RegisterHttpHandlerWrapper(Func<HttpMessageHandler, HttpMessageHandler>? wrapper)
    {
        Volatile.Write(ref s_httpHandlerWrapper, wrapper);
    }

    /// <summary>
    /// Wraps <paramref name="inner"/> with the active debug HTTP network inspector handler when
    /// <see cref="IsSupported"/> is <c>true</c> and a wrapper is registered; constant-folds to
    /// <c>return inner;</c> with <c>0 B</c> overhead in Release NativeAOT builds.
    /// </summary>
    public static HttpMessageHandler WrapHttpHandler(HttpMessageHandler inner)
    {
        ArgumentNullException.ThrowIfNull(inner);
        if (!IsSupported)
        {
            return inner;
        }

        Func<HttpMessageHandler, HttpMessageHandler>? wrapper = Volatile.Read(ref s_httpHandlerWrapper);
        return wrapper is null ? inner : wrapper(inner);
    }

    /// <summary>
    /// Attempts to create and attach an <see cref="IRaviaDiagnosticsSession"/> onto <paramref name="controller"/>
    /// when <see cref="IsSupported"/> is <c>true</c> and a factory has been registered.
    /// </summary>
    public static IRaviaDiagnosticsSession? TryAttach(
        FrameLoopController controller,
        IDiagnosticsHostDispatcher dispatcher,
        RaviaDiagnosticsHostOptions options)
    {
        ArgumentNullException.ThrowIfNull(controller);
        ArgumentNullException.ThrowIfNull(dispatcher);
        if (!IsSupported)
        {
            return null;
        }

        var factory = Volatile.Read(ref s_factory);
        if (factory is null)
        {
            return null;
        }

        IRaviaDiagnosticsSession? session = factory(controller, dispatcher, options);
        if (session is not null)
        {
            controller.AttachDiagnosticsSession(session);
        }

        return session;
    }
}
