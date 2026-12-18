using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Opt-in telemetry overrides for image-populated <c>--smoke-check</c> showcases (e.g., <c>M2a.2</c>),
/// leaving default <c>M0</c>–<c>M2a</c> strict gates (<c>1</c> draw call, <c>&lt; 45 MiB</c>) untouched.
/// </summary>
public readonly record struct SmokeCheckOptions(
    bool AwaitInitialImages = true,
    uint MaxExpectedDrawCalls = 4,
    double MaxIdleFootprintMiB = 72.0,
    double MaxActiveFootprintMiB = 80.0,
    bool VerifyAggressiveImageTrim = true);

/// <summary>
/// Configuration options for launching a Ravia UI native window or deterministic smoke check.
/// </summary>
/// <param name="Title">Initial window title.</param>
/// <param name="LogicalWidth">Initial logical width in points.</param>
/// <param name="LogicalHeight">Initial logical height in points.</param>
/// <param name="SmokeCheckMode">When <c>true</c>, runs the deterministic NativeAOT telemetry gate and exits.</param>
/// <param name="MaxImageCacheBytes">Configured GPU image cache byte budget (defaults to <c>48 MiB</c>).</param>
/// <param name="SmokeCheckOptions">Optional overrides for image-populated smoke checks.</param>
/// <param name="ImageFetcherFactory">
/// Optional lazy factory for remote HTTP(S) image fetching (e.g., <see cref="HttpImageFetcher.CreateDefault"/>).
/// Left <c>null</c> by default so local-only apps avoid linking <c>System.Net.Http</c> / TLS frameworks into NativeAOT binaries.
/// </param>
/// <param name="BridgeFactory">
/// Optional factory wiring platform <see cref="IRaviaBridge"/> capabilities (e.g., <see cref="MacOsBridge.CreateDefault"/>).
/// Left <c>null</c> by default so minimal apps avoid rooting optional OS bridge adapters and stay under the <c>45 MiB</c> NativeAOT budget.
/// </param>
/// <param name="MaxViewportBytes">Configured offscreen <c>&lt;GpuViewport&gt;</c> VRAM byte budget (defaults to <c>64 MiB</c> on desktop).</param>
/// <param name="MaxVideoBytes">Configured <c>&lt;Video&gt;</c> GPU YUV texture VRAM byte budget (defaults to <c>64 MiB</c> on desktop).</param>
/// <param name="VideoPlayerFactory">
/// Optional factory creating an <see cref="IVideoPlayerFactory"/> (e.g., <c>RaviaVideo.CreateDefaultFactory</c>).
/// Left <c>null</c> by default so non-video apps avoid rooting <c>Ravia.Video</c> and AVFoundation bindings.
/// </param>
/// <param name="FocusRingMode">
/// Optional global override for automatic default focus rings (<see cref="Ravia.FocusRingMode.Always"/>,
/// <see cref="Ravia.FocusRingMode.KeyboardOnly"/>, or <see cref="Ravia.FocusRingMode.ExplicitOnly"/>).
/// Left <c>null</c> by default to preserve the scene's configured <see cref="ComponentHost.FocusRingMode"/>.
/// </param>
/// <param name="DiagnosticsPort">
/// Optional loopback TCP port override for <c>Ravia.Diagnostics</c> when supported (<c>null</c> uses <c>RAVIA_DIAGNOSTICS_PORT</c> or default <c>5921</c>).
/// </param>
/// <param name="DiagnosticsAuthToken">
/// Optional bearer token required on <c>Ravia.Diagnostics</c> HTTP Upgrade handshakes.
/// </param>
/// <param name="MinLogicalWidth">Optional minimum logical content width in points (<c>&lt;= 0</c> = unconstrained).</param>
/// <param name="MinLogicalHeight">Optional minimum logical content height in points (<c>&lt;= 0</c> = unconstrained).</param>
/// <param name="MaxLogicalWidth">Optional maximum logical content width in points (<c>&lt;= 0</c> = unconstrained).</param>
/// <param name="MaxLogicalHeight">Optional maximum logical content height in points (<c>&lt;= 0</c> = unconstrained).</param>
/// <param name="InitialX">Optional initial logical X screen coordinate (<c>null</c> centers the window).</param>
/// <param name="InitialY">Optional initial logical Y screen coordinate (<c>null</c> centers the window).</param>
/// <param name="InitialState">Initial window presentation state (Normal/Minimized/Maximized/Fullscreen).</param>
/// <param name="TitleBarStyle">Window titlebar chrome style (<see cref="WindowTitleBarStyle.Default"/>, <see cref="WindowTitleBarStyle.InsetCustom"/>, or <see cref="WindowTitleBarStyle.Borderless"/>).</param>
/// <param name="Resizable">Whether the user can resize the window interactively (defaults to <c>true</c>).</param>
/// <param name="EnableFileDrop">Whether OS Finder / Explorer file drag-and-drop events are enabled on this window.</param>
/// <param name="CloseGuard">Optional close guard evaluated across all user close paths (close button, Escape, CloseAsync, Cmd+Q).</param>
/// <param name="ShutdownMode">Application shutdown policy when windows close in multi-window sessions (defaults to <see cref="WindowShutdownMode.OnLastWindowClose"/>).</param>
/// <param name="CloseOnUnhandledEscape">When <c>true</c> (default for primary windows), an unhandled Escape key press requests a guarded close.</param>
/// <param name="Material">Optional OS-native window backdrop vibrancy material (defaults to <see cref="WindowMaterial.None"/>).</param>
/// <param name="EnableEdr">Opt-in Extended Dynamic Range (<c>Rgba16Float</c> / HDR headroom) swapchain mode when supported by the OS and display.</param>
/// <param name="RendererMode">Requested desktop renderer selection policy (<c>M14</c> <c>SW1</c>; defaults to <see cref="RaviaRendererMode.Auto"/>).</param>
public readonly record struct WindowOptions(
    string Title,
    float LogicalWidth = 960f,
    float LogicalHeight = 620f,
    bool SmokeCheckMode = false,
    ulong MaxImageCacheBytes = 48UL * 1024 * 1024,
    SmokeCheckOptions? SmokeCheckOptions = null,
    Func<IImageFetcher>? ImageFetcherFactory = null,
    Func<IBridgeHostContext, IRaviaBridge>? BridgeFactory = null,
    ulong MaxViewportBytes = 64UL * 1024 * 1024,
    ulong MaxVideoBytes = 64UL * 1024 * 1024,
    Func<IVideoPlayerFactory>? VideoPlayerFactory = null,
    FocusRingMode? FocusRingMode = null,
    int? DiagnosticsPort = null,
    string? DiagnosticsAuthToken = null,
    float MinLogicalWidth = 0f,
    float MinLogicalHeight = 0f,
    float MaxLogicalWidth = 0f,
    float MaxLogicalHeight = 0f,
    float? InitialX = null,
    float? InitialY = null,
    WindowState InitialState = WindowState.Normal,
    WindowTitleBarStyle TitleBarStyle = WindowTitleBarStyle.Default,
    bool Resizable = true,
    bool EnableFileDrop = false,
    IWindowCloseGuard? CloseGuard = null,
    WindowShutdownMode ShutdownMode = WindowShutdownMode.OnLastWindowClose,
    bool CloseOnUnhandledEscape = true,
    WindowMaterial Material = WindowMaterial.None,
    bool EnableEdr = false,
    RaviaRendererMode RendererMode = RaviaRendererMode.Auto)
{
    /// <summary>Projects logical min/max size bounds as a <see cref="WindowConstraints"/> value.</summary>
    public WindowConstraints Constraints => new(MinLogicalWidth, MinLogicalHeight, MaxLogicalWidth, MaxLogicalHeight);
}
