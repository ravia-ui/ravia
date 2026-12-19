using Ravia.Bridge;

namespace Ravia.Testing;

/// <summary>
/// Configuration options for <see cref="RaviaTestHost.Create{TRoot}"/>.
/// </summary>
public sealed class RaviaTestHostOptions
{
    /// <summary>Default test options (<c>800×600 @ 1x</c>, <see cref="InputModality.Pointer"/>, Dark theme, lazy GPU).</summary>
    public static RaviaTestHostOptions Default { get; } = new();

    /// <summary>Initial logical viewport width in points (default <c>800</c>).</summary>
    public float LogicalWidth { get; init; } = 800f;

    /// <summary>Initial logical viewport height in points (default <c>600</c>).</summary>
    public float LogicalHeight { get; init; } = 600f;

    /// <summary>Initial display DPI scale factor (default <c>1.0</c>).</summary>
    public float DpiScale { get; init; } = 1f;

    /// <summary>Initial input modality (<see cref="InputModality.Pointer"/> or <see cref="InputModality.Touch"/>).</summary>
    public InputModality InputModality { get; init; } = InputModality.Pointer;

    /// <summary>Initial OS safe-area and software-keyboard insets.</summary>
    public SafeAreaInsets SafeArea { get; init; }

    /// <summary>Initial GPU theme palette (defaults to <see cref="DarkPalette"/> or <see cref="ThemePalettes.Dark"/>).</summary>
    public ThemePalette? InitialPalette { get; init; }

    /// <summary>Optional custom Light <see cref="ThemePalette"/> (e.g., <c>RaviaThemeTokens.Light</c>) used by <see cref="IRaviaDriver.SetThemeAsync"/> and <see cref="KeyCode.T"/>.</summary>
    public ThemePalette? LightPalette { get; init; }

    /// <summary>Optional custom Dark <see cref="ThemePalette"/> (e.g., <c>RaviaThemeTokens.Dark</c>) used by <see cref="IRaviaDriver.SetThemeAsync"/> and <see cref="KeyCode.T"/>.</summary>
    public ThemePalette? DarkPalette { get; init; }

    /// <summary>Optional root <see cref="IServiceProvider"/> configured on <see cref="ComponentHost"/> before mounting the root component.</summary>
    public IServiceProvider? Services { get; init; }

    /// <summary>Optional child DI scope factory for <see cref="RaviaScopedAttribute"/> components.</summary>
    public Func<RaviaServiceScopeHandle>? ServiceScopeFactory { get; init; }

    /// <summary>Optional reactive <see cref="ILocalization"/> attached to <see cref="ComponentHost"/> before mounting the root component.</summary>
    public ILocalization? Localization { get; init; }

    /// <summary>Global focus-ring visibility policy (defaults to <see cref="FocusRingMode.Always"/>).</summary>
    public FocusRingMode FocusRingMode { get; init; } = FocusRingMode.Always;

    /// <summary>When <c>true</c> (default), pressing <see cref="KeyCode.T"/> swaps Dark/Light themes in O(1).</summary>
    public bool EnableThemeToggleKey { get; init; } = true;

    /// <summary>
    /// Controls whether the test host follows <see cref="AccessibilityPreferences.SystemColorScheme"/> automatically
    /// (<see cref="ThemeFollowMode.System"/>) or stays explicitly app-controlled (<see cref="ThemeFollowMode.Explicit"/>).
    /// </summary>
    public ThemeFollowMode ThemeFollowMode { get; init; } = ThemeFollowMode.Explicit;

    /// <summary>
    /// Optional initial OS <see cref="AccessibilityPreferences"/> synchronized into the scene <em>before</em> Frame 1
    /// (verifying zero Frame-1 theme/accessibility flash).
    /// </summary>
    public AccessibilityPreferences? InitialAccessibilityPreferences { get; init; }

    /// <summary>
    /// When <c>false</c> (default), runs fast layout-only <see cref="Ravia.Gpu.RaviaGpuContext"/> until
    /// <see cref="IRaviaDriver.CaptureScreenshotAsync"/> or <see cref="IRaviaDriver.CapturePngAsync"/> is invoked.
    /// Set <c>true</c> to initialize <see cref="Ravia.Gpu.RaviaHeadlessRenderer"/> eagerly on host creation.
    /// </summary>
    public bool EnableGpuRendering { get; init; }

    /// <summary>Default virtual frame step duration in seconds (default <c>1 / 60f</c>).</summary>
    public float VirtualFrameStepSeconds { get; init; } = 1f / 60f;

    /// <summary>Maximum GPU image cache budget in bytes (default <c>32 MiB</c>).</summary>
    public ulong MaxImageCacheBytes { get; init; } = 32UL * 1024UL * 1024UL;

    /// <summary>Maximum offscreen <c>&lt;GpuViewport&gt;</c> texture budget in bytes (default <c>32 MiB</c>).</summary>
    public ulong MaxViewportBytes { get; init; } = 32UL * 1024UL * 1024UL;

    /// <summary>Maximum <c>&lt;Video&gt;</c> texture budget in bytes (default <c>32 MiB</c>).</summary>
    public ulong MaxVideoBytes { get; init; } = 32UL * 1024UL * 1024UL;

    /// <summary>Optional custom <see cref="IRaviaBridge"/>; defaults to a fresh <see cref="InMemoryRaviaBridge"/>.</summary>
    public IRaviaBridge? Bridge { get; init; }

    /// <summary>Optional remote image fetcher factory passed to <see cref="ImageCacheManager"/>.</summary>
    public Func<IImageFetcher>? ImageFetcherFactory { get; init; }

    /// <summary>Optional <see cref="IVideoPlayerFactory"/> for testing <c>&lt;Video&gt;</c> playback.</summary>
    public IVideoPlayerFactory? VideoPlayerFactory { get; init; }

    /// <summary>Optional <see cref="INativeHostBackend"/> for testing <c>&lt;NativeHost&gt;</c> underlays.</summary>
    public INativeHostBackend? NativeHostBackend { get; init; }

    /// <summary>
    /// Optional <see cref="ISystemMaterialProvider"/> for testing behind-window <c>&lt;SystemMaterial&gt;</c>
    /// vibrancy underlays and verifying <c>ReducedTransparency</c> / <c>M14</c> capability-disabled degradation.
    /// </summary>
    public ISystemMaterialProvider? SystemMaterialProvider { get; init; }

    /// <summary>
    /// Optional initial <see cref="RenderCapabilities"/> mask applied to <see cref="FrameArena"/> <em>before</em>
    /// root mount and Frame 1 (enabling deterministic <c>M14</c> capability-disabled fixture tests).
    /// Defaults to <c>null</c> (<see cref="RenderCapabilities.None"/> when <see cref="RendererMode"/> is
    /// <see cref="RaviaRendererMode.SoftwareOnly"/>, otherwise <see cref="RenderCapabilities.AllGpu"/>).
    /// </summary>
    public RenderCapabilities? InitialRenderCapabilities { get; init; }

    /// <summary>
    /// Requested renderer selection mode for this test host (<c>M14</c> <c>SW1</c>; defaults to
    /// <see cref="RaviaRendererMode.Auto"/>). Setting <see cref="RaviaRendererMode.SoftwareOnly"/> guarantees
    /// zero <c>wgpu</c> initialization during screenshot captures.
    /// </summary>
    public RaviaRendererMode RendererMode { get; init; } = RaviaRendererMode.Auto;

    /// <summary>
    /// When <c>true</c> under <see cref="RaviaRendererMode.Auto"/>, requests a system software GPU adapter
    /// (<c>wgpu</c> fallback) first for testing (<c>M14</c> <c>SW1</c>).
    /// </summary>
    public bool ForceSystemSoftwareAdapter { get; init; }

    /// <summary>
    /// Optional injectable <c>RAVIA_RENDERER</c> environment override value (<c>M14</c> <c>SW1</c>) allowing
    /// deterministic policy-resolution tests without mutating process-wide environment variables.
    /// </summary>
    public string? RendererEnvironmentOverride { get; init; }

    /// <summary>
    /// Optional factory creating an <see cref="Ravia.Gpu.ICpuPixelProducer"/> for <see cref="RaviaRendererMode.SoftwareOnly"/>
    /// tests (used by <c>E7a</c> and deterministic fixtures before native <c>tiny-skia</c> integration).
    /// The test host owns and disposes the produced instance.
    /// </summary>
    public Func<uint, uint, Ravia.Gpu.ICpuPixelProducer>? CpuPixelProducerFactory { get; init; }

    /// <summary>
    /// Creates options configured for forced <see cref="RaviaRendererMode.SoftwareOnly"/> execution with
    /// zero <c>wgpu</c> initialization and bounded <c>48 MiB</c> CPU image cache budget (<c>M14</c> <c>E7a</c>).
    /// </summary>
    public static RaviaTestHostOptions ForSoftwareOnly(
        float logicalWidth = 960f,
        float logicalHeight = 620f,
        float dpiScale = 1f,
        Func<uint, uint, Ravia.Gpu.ICpuPixelProducer>? cpuPixelProducerFactory = null,
        bool useDeterministicTestFont = true,
        bool eagerActivate = true) =>
        new()
        {
            LogicalWidth = logicalWidth,
            LogicalHeight = logicalHeight,
            DpiScale = dpiScale,
            RendererMode = RaviaRendererMode.SoftwareOnly,
            EnableGpuRendering = eagerActivate,
            MaxImageCacheBytes = CpuPixelBufferBounds.DefaultImageCacheBytes,
            CpuPixelProducerFactory = cpuPixelProducerFactory,
            UseDeterministicTestFont = useDeterministicTestFont,
        };

    /// <summary>
    /// Creates options configured for forced <see cref="RaviaRendererMode.HardwareOnly"/> GPU execution
    /// (<c>M14</c> <c>E7a</c>).
    /// </summary>
    public static RaviaTestHostOptions ForHardwareOnly(
        float logicalWidth = 960f,
        float logicalHeight = 620f,
        float dpiScale = 1f,
        bool useDeterministicTestFont = true,
        bool eagerActivate = true) =>
        new()
        {
            LogicalWidth = logicalWidth,
            LogicalHeight = logicalHeight,
            DpiScale = dpiScale,
            RendererMode = RaviaRendererMode.HardwareOnly,
            EnableGpuRendering = eagerActivate,
            UseDeterministicTestFont = useDeterministicTestFont,
        };

    /// <summary>
    /// When <c>false</c> (default), uncaught exceptions during render/input dispatch rethrow immediately with
    /// full stack traces for unit tests. When <c>true</c>, exceptions are recorded into
    /// <see cref="IRaviaDriver.GetRuntimeErrorsAsync"/> so E2E driver assertions can inspect them.
    /// </summary>
    public bool CaptureExceptions { get; init; }

    /// <summary>
    /// Optional override for the platform primary shortcut modifier (<see cref="KeyModifiers.Meta"/> on macOS,
    /// <see cref="KeyModifiers.Control"/> on Windows/Linux/Android) for deterministic cross-platform shortcut tests.
    /// </summary>
    public KeyModifiers? PlatformPrimaryModifier { get; init; }

    /// <summary>
    /// When <c>true</c> (default), <see cref="RaviaTestHost"/> registers and applies the bundled first-party
    /// Apache-2.0 <see cref="RaviaGoldenFont"/> (<c>"RaviaGoldenSans"</c> Regular <c>400</c> &amp; Bold <c>700</c>)
    /// to text nodes that do not specify an explicit custom font family or <c>sans-serif</c> system override,
    /// guaranteeing identical glyph metrics and golden PNGs across macOS, Linux, and Windows CI runners.
    /// Set <c>false</c> to test against native OS system sans-serif fonts.
    /// </summary>
    public bool UseDeterministicTestFont { get; init; } = true;
}
