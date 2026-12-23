using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Ravia.Bridge;
using Ravia.Gpu;
using Ravia.Host.MacOS;

namespace Ravia.Host;

/// <summary>
/// Application host entrypoint coordinating native window creation, demand-driven 0% idle CPU
/// event pumping, optional <see cref="IRaviaBridge"/> lifecycle, on-demand accessibility,
/// and the deterministic <c>--smoke-check</c> telemetry gate.
/// </summary>
public static partial class RaviaApp
{
    private const double MaxIdleFootprintMiB = 45.0;
    private const double MaxActiveRetinaFootprintMiB = 45.0;
    private const double MaxSwapchainInitMs = 50.0;
    private const double MaxFirstFrameMs = 100.0;
    private const double MaxWarmFrameMs = 8.33;
    private const double GuiIdleObserveMs = 1200.0;
    private const int LiveSwapchainCycleCount = 8;
    private const int BenchmarkFrameCount = 120;
    private const int WarmupFrameCount = 4;

    /// <summary>Runs <paramref name="scene"/> in interactive window mode or <c>--smoke-check</c> mode.</summary>
    /// <returns><c>0</c> on clean exit or passing smoke-check; non-zero on failure.</returns>
    [ExcludeFromCodeCoverage]
    public static int Run(WindowOptions options, IRaviaScene scene)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (options.FocusRingMode.HasValue)
        {
            scene.ConfigureFocusRingMode(options.FocusRingMode.Value);
        }

        return RunCore(options, scene, appConfig: null, explicitProvider: null);
    }

    /// <summary>
    /// Runs <paramref name="scene"/> using an explicit <see cref="IDesktopHostProvider"/> without mutating
    /// <see cref="RaviaDesktopHostRegistry"/> (<c>M9.0</c> <c>D1</c>).
    /// </summary>
    /// <returns><c>0</c> on clean exit or passing smoke-check; non-zero on failure.</returns>
    public static int Run(WindowOptions options, IRaviaScene scene, IDesktopHostProvider provider)
    {
        ArgumentNullException.ThrowIfNull(scene);
        ArgumentNullException.ThrowIfNull(provider);
        if (options.FocusRingMode.HasValue)
        {
            scene.ConfigureFocusRingMode(options.FocusRingMode.Value);
        }

        return RunCore(options, scene, appConfig: null, explicitProvider: provider);
    }

    internal static IDesktopHostProvider? ResolveDesktopHostProvider(
        IDesktopHostProvider? explicitProvider,
        RaviaAppConfiguration? appConfig)
    {
        if (explicitProvider is not null)
        {
            return explicitProvider;
        }

        if (appConfig.TryGetDesktopHostProvider(out IDesktopHostProvider? builderProvider))
        {
            return builderProvider;
        }

        return RaviaDesktopHostRegistry.TryGetDefaultProvider(out IDesktopHostProvider? registered)
            ? registered
            : null;
    }

    private static int RunCore(
        WindowOptions options,
        IRaviaScene scene,
        RaviaAppConfiguration? appConfig,
        IDesktopHostProvider? explicitProvider = null)
    {
        IDesktopHostProvider? activeProvider = ResolveDesktopHostProvider(explicitProvider, appConfig);
        try
        {
            return options.SmokeCheckMode
                ? RunSmokeCheck(options, scene, appConfig, activeProvider)
                : RunInteractive(options, scene, appConfig, activeProvider);
        }
        catch (RaviaRendererSelectionException ex)
        {
            // Non-manager fallback only (MacOsWindowManager.RunPrimary handles primary interactive
            // reporting directly with the full attempt trace and returns 1 without throwing).
            IRendererFailureReporter reporter = appConfig.ResolveFailureReporter(isInteractiveSession: false, activeProvider);
            RaviaRendererFailureInfo failure = ex.Failure;
            reporter.ReportTerminalFailure(
                in failure,
                ReadOnlySpan<RaviaRendererAttemptRecord>.Empty,
                isInteractiveSession: false);
            return 1;
        }
    }

    /// <summary>
    /// Pre-warms the OS GPU shader binary cache (e.g., macOS <c>MTLCompilerService</c> on freshly
    /// linked Mach-O binaries) without opening a window, exiting immediately.
    /// </summary>
    /// <returns><c>0</c> on success.</returns>
    [ExcludeFromCodeCoverage]
    public static int WarmupShaderCache() => WarmupShaderCache(scene: null, RaviaRendererMode.Auto);

    /// <summary>
    /// Pre-warms the OS GPU shader binary cache for Ravia's built-in shaders and—when
    /// <paramref name="scene"/> is supplied—any custom <see cref="IGpuViewport"/> WGSL pipelines
    /// mounted by the scene, without opening a window.
    /// </summary>
    /// <returns><c>0</c> on success.</returns>
    [ExcludeFromCodeCoverage]
    public static int WarmupShaderCache(IRaviaScene? scene) =>
        WarmupShaderCache(scene, RaviaRendererMode.Auto);

    /// <summary>
    /// Pre-warms the OS GPU shader binary cache respecting <paramref name="rendererMode"/>, CLI
    /// <c>--renderer=</c> flags, and <c>RAVIA_RENDERER</c> (<c>M14</c> <c>SW1</c>).
    /// Returns <c>0</c> immediately without touching <c>CAMetalLayer</c> or <c>wgpu</c> when the
    /// resolved effective mode is <see cref="RaviaRendererMode.SoftwareOnly"/>.
    /// </summary>
    /// <returns><c>0</c> on success.</returns>
    [ExcludeFromCodeCoverage]
    public static int WarmupShaderCache(IRaviaScene? scene, RaviaRendererMode rendererMode) =>
        WarmupShaderCache(scene, rendererMode, provider: null);

    /// <summary>
    /// Pre-warms the OS GPU shader binary cache via <paramref name="provider"/> (or the registered default
    /// <see cref="IDesktopHostProvider"/> when <c>null</c>), respecting <paramref name="rendererMode"/>,
    /// CLI <c>--renderer=</c> flags, and <c>RAVIA_RENDERER</c> (<c>M9.0</c> <c>D1</c>).
    /// </summary>
    /// <returns><c>0</c> on success.</returns>
    public static int WarmupShaderCache(
        IRaviaScene? scene,
        RaviaRendererMode rendererMode,
        IDesktopHostProvider? provider)
    {
        if (ShouldSkipShaderWarmup(
            rendererMode,
            Environment.GetCommandLineArgs(),
            Environment.GetEnvironmentVariable(RaviaRendererPolicyResolver.EnvironmentVariableName)))
        {
            return 0;
        }

        IDesktopHostProvider? activeProvider = ResolveDesktopHostProvider(provider, appConfig: null);
        if (activeProvider is not null)
        {
            activeProvider.WarmupNativeSurface(scene, backend => WarmupSceneViewports(scene, backend));
            return 0;
        }

        return WarmupShaderCacheBuiltIn(scene);
    }

    [ExcludeFromCodeCoverage]
    private static int WarmupShaderCacheBuiltIn(IRaviaScene? scene)
    {
        if (IsSupportedMacOsHost())
        {
            ObjCRuntime.EnsureFrameworksLoaded();
            nint pool = ObjCRuntime.AutoreleasePoolPush();
            try
            {
                nint layerCls = ObjCRuntime.GetClass("CAMetalLayer");
                nint layer = ObjCRuntime.MsgSend_IntPtr(layerCls, ObjCRuntime.RegisterSelector("layer"));
                if (layer != 0)
                {
                    var desc = new RaviaSurfaceDesc
                    {
                        NativeHandlePrimary = layer,
                        NativeHandleSecondary = 0,
                        Kind = RaviaSurfaceKind.CoreAnimationLayer,
                        PresentMode = RaviaPresentMode.FifoVsync,
                        PhysicalWidth = 64,
                        PhysicalHeight = 64,
                        DpiScale = 1f,
                        Flags = RaviaSurfaceFlags.None,
                    };
                    using var surface = new RaviaGpuSurface(in desc);
                    WarmupSceneViewports(scene, surface);
                }
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }

        using var headless = new RaviaHeadlessRenderer(64, 64);
        WarmupSceneViewports(scene, headless);
        return 0;
    }

    internal static bool ShouldSkipShaderWarmup(
        RaviaRendererMode rendererMode,
        ReadOnlySpan<string> commandLineArgs,
        string? environmentValue) =>
        RaviaRendererCli.ResolvePolicy(rendererMode, commandLineArgs, environmentValue).EffectiveMode ==
        RaviaRendererMode.SoftwareOnly;

    [ExcludeFromCodeCoverage]
    private static void WarmupSceneViewports(IRaviaScene? scene, IGpuViewportBackend backend)
    {
        if (scene is null)
        {
            return;
        }

        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var vpManager = new GpuViewportManager(backend);
        scene.AttachViewportManager(vpManager);
        try
        {
            ViewportMetrics metrics = ViewportMetrics.FromLogical(64f, 64f, 1f);
            FrameBuilder builder = arena.BeginFrame(metrics.LogicalWidth, metrics.LogicalHeight, metrics.DpiScale);
            scene.Render(ref builder, metrics);
            if (scene.HasGpuViewports)
            {
                context.ComputeLayout(arena);
                scene.PrepareGpuViewports(arena);
            }
        }
        finally
        {
            scene.AttachViewportManager(null);
        }
    }

    [ExcludeFromCodeCoverage]
    private static bool IsSupportedMacOsHost() =>
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    private static int RunInteractive(
        WindowOptions options,
        IRaviaScene scene,
        RaviaAppConfiguration? appConfig,
        IDesktopHostProvider? provider)
    {
        if (provider is not null)
        {
            return provider.RunInteractive(new DesktopHostRunContext(options, scene, appConfig));
        }

        return RunInteractiveBuiltInMacOs(options, scene, appConfig);
    }

    [ExcludeFromCodeCoverage]
    private static int RunInteractiveBuiltInMacOs(WindowOptions options, IRaviaScene scene, RaviaAppConfiguration? appConfig)
    {
        if (!IsSupportedMacOsHost())
        {
            Console.Error.WriteLine("Interactive desktop window host currently supports macOS arm64; use --smoke-check on headless platforms.");
            return 1;
        }

        using var windowManager = new MacOsWindowManager(options, appConfig);
        return windowManager.RunPrimary(scene);
    }

    internal sealed class SurfaceFrameRenderer : IFrameRenderer, ISurfaceFramePresenter
    {
        private readonly RaviaGpuContext _context;
        private readonly IRaviaSurfaceRenderTarget _surface;
        private readonly RaviaRendererInfo _rendererInfo;
        private ThemePalette _activePalette;
        private bool _hasPalette;

        public HostSubmission Present(FrameArena arena, in ThemePalette palette, in HostDeadline deadline,
            out long generation, out RaviaRenderStats stats)
        {
            _activePalette = palette;
            _hasPalette = true;
            return SurfacePresenter.Full(_surface, _context, arena, in palette, in deadline, out generation, out stats);
        }

        public HostSubmission PresentCached(long generation, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _activePalette = palette;
            _hasPalette = true;
            return SurfacePresenter.Cached(_surface, generation, in palette, out stats);
        }

        public SurfaceFrameRenderer(
            RaviaGpuContext context,
            IRaviaSurfaceRenderTarget surface,
            RaviaRendererInfo? rendererInfo = null)
        {
            _context = context;
            _surface = surface;
            _rendererInfo = rendererInfo ?? RaviaRendererInfo.DefaultHardware;
        }

        public RaviaRendererInfo RendererInfo => _rendererInfo;

        public void Resize(uint physicalWidth, uint physicalHeight) =>
            _surface.Resize(physicalWidth, physicalHeight);

        public void SetTheme(in ThemePalette palette)
        {
            _activePalette = palette;
            _hasPalette = true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
        {
            if (_hasPalette)
            {
                return _surface.RenderFrame(_context, arena, in _activePalette, out cachedFrameGeneration);
            }

            return _surface.RenderFrame(_context, arena, out cachedFrameGeneration);
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _activePalette = palette;
            _hasPalette = true;
            return _surface.RenderFrame(_context, arena, in palette, out cachedFrameGeneration);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _context.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached()
        {
            if (_hasPalette)
            {
                _surface.SetTheme(in _activePalette);
            }

            return _surface.RedrawCached();
        }

        public bool TryRedrawCached(out RaviaRenderStats stats) => _surface.TryRedrawCached(out stats);

        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats)
        {
            if (_hasPalette)
            {
                return _surface.TrySetThemeAndRedraw(in _activePalette, expectedFrameGeneration, out stats);
            }

            return _surface.TryRedrawCached(expectedFrameGeneration, out stats);
        }

        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _activePalette = palette;
            _hasPalette = true;
            return _surface.TrySetThemeAndRedraw(in palette, expectedFrameGeneration, out stats);
        }

        public bool SetTransparentSwapchain(bool enabled) => _surface.SetTransparentSwapchain(enabled);

        public void GetConfiguredDimensions(out uint physicalWidth, out uint physicalHeight) =>
            _surface.GetConfiguredDimensions(out physicalWidth, out physicalHeight);

        public RaviaStatus TryCaptureRgba8(
            Span<byte> rgbaOutput,
            out uint physicalWidth,
            out uint physicalHeight,
            out RaviaRenderStats stats) =>
            _surface.TryCaptureRgba8(rgbaOutput, out physicalWidth, out physicalHeight, out stats);
    }

    internal sealed class HeadlessFrameRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _context;
        private readonly RaviaHeadlessRenderer _headless;
        private readonly byte[]? _readbackBuffer;
        private readonly RaviaRendererInfo _rendererInfo;
        private ThemePalette _activePalette;
        private bool _hasPalette;

        public HeadlessFrameRenderer(
            RaviaGpuContext context,
            RaviaHeadlessRenderer headless,
            byte[]? readbackBuffer = null,
            RaviaRendererInfo? rendererInfo = null)
        {
            _context = context;
            _headless = headless;
            _readbackBuffer = readbackBuffer;
            _rendererInfo = rendererInfo ?? RaviaRendererInfo.DefaultHardware;
        }

        public RaviaRendererInfo RendererInfo => _rendererInfo;

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
            _ = physicalWidth;
            _ = physicalHeight;
        }

        public void SetTheme(in ThemePalette palette)
        {
            _activePalette = palette;
            _hasPalette = true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena) => RenderFrame(arena, out _);

        public RaviaRenderStats RenderFrame(FrameArena arena, out long cachedFrameGeneration)
        {
            Span<byte> output = _readbackBuffer is null ? default : _readbackBuffer.AsSpan();
            if (_hasPalette)
            {
                return _headless.RenderFrame(_context, arena, in _activePalette, out cachedFrameGeneration, output);
            }

            return _headless.RenderFrame(_context, arena, out cachedFrameGeneration, output);
        }

        public RaviaRenderStats RenderFrame(FrameArena arena, in ThemePalette palette, out long cachedFrameGeneration)
        {
            _activePalette = palette;
            _hasPalette = true;
            Span<byte> output = _readbackBuffer is null ? default : _readbackBuffer.AsSpan();
            return _headless.RenderFrame(_context, arena, in palette, out cachedFrameGeneration, output);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _context.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached()
        {
            Span<byte> output = _readbackBuffer is null ? default : _readbackBuffer.AsSpan();
            return _headless.SetThemeAndRedraw(in _activePalette, output);
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            Span<byte> output = _readbackBuffer is null ? default : _readbackBuffer.AsSpan();
            return _headless.TrySetThemeAndRedraw(in _activePalette, out stats, output);
        }

        public bool TryRedrawCached(long expectedFrameGeneration, out RaviaRenderStats stats)
        {
            Span<byte> output = _readbackBuffer is null ? default : _readbackBuffer.AsSpan();
            return _headless.TrySetThemeAndRedraw(in _activePalette, expectedFrameGeneration, out stats, output);
        }

        public bool TryRedrawCached(long expectedFrameGeneration, in ThemePalette palette, out RaviaRenderStats stats)
        {
            _activePalette = palette;
            _hasPalette = true;
            Span<byte> output = _readbackBuffer is null ? default : _readbackBuffer.AsSpan();
            return _headless.TrySetThemeAndRedraw(in palette, expectedFrameGeneration, out stats, output);
        }
    }
}
