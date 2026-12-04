using Ravia.Bridge;

namespace Ravia.Host;

/// <summary>
/// Opt-in telemetry overrides for image-populated <c>--smoke-check</c> showcases (e.g., <c>M2a.2</c>),
/// leaving default <c>M0</c>–<c>M2a</c> strict gates (<c>1</c> draw call, <c>&lt; 35 MiB</c>) untouched.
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
/// Left <c>null</c> by default so minimal apps avoid rooting optional OS bridge adapters and stay under the <c>35 MiB</c> NativeAOT budget.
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
    string? DiagnosticsAuthToken = null);
