using System.Diagnostics;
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
    private const double MaxIdleFootprintMiB = 35.0;
    private const double MaxActiveRetinaFootprintMiB = 45.0;
    private const double MaxSwapchainInitMs = 30.0;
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
        if (options.SmokeCheckMode)
        {
            return RunSmokeCheck(options, scene);
        }

        return RunInteractive(options, scene);
    }

    /// <summary>
    /// Pre-warms the OS GPU shader binary cache (e.g., macOS <c>MTLCompilerService</c> on freshly
    /// linked Mach-O binaries) without opening a window, exiting immediately.
    /// </summary>
    /// <returns><c>0</c> on success.</returns>
    [ExcludeFromCodeCoverage]
    public static int WarmupShaderCache()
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
                        Reserved = 0,
                    };
                    using var _ = new RaviaGpuSurface(in desc);
                }
            }
            finally
            {
                ObjCRuntime.AutoreleasePoolPop(pool);
            }
        }

        using var headless = new RaviaHeadlessRenderer(64, 64);
        return 0;
    }

    [ExcludeFromCodeCoverage]
    private static bool IsSupportedMacOsHost() =>
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    [ExcludeFromCodeCoverage]
    private static int RunInteractive(WindowOptions options, IRaviaScene scene)
    {
        if (!IsSupportedMacOsHost())
        {
            Console.Error.WriteLine("Interactive desktop window host currently supports macOS arm64; use --smoke-check on headless platforms.");
            return 1;
        }

        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var backend = new MacOsWindowBackend(options);
        ViewportMetrics initialMetrics = backend.CurrentMetrics;

        var surfaceDesc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = backend.NativeSurfaceHandle,
            NativeHandleSecondary = 0,
            Kind = backend.SurfaceKind,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = initialMetrics.PhysicalWidth,
            PhysicalHeight = initialMetrics.PhysicalHeight,
            DpiScale = initialMetrics.DpiScale,
            Reserved = 0,
        };

        RaviaGpuSurface surface;
        using (backend.EnterAutoreleasePool())
        {
            surface = new RaviaGpuSurface(in surfaceDesc);
        }

        using var surfaceScope = surface;
        surface.SetImageCacheBudget(options.MaxImageCacheBytes);
        using var imageManager = new ImageCacheManager(
            context,
            remoteFetcherFactory: options.ImageFetcherFactory);
        imageManager.SetTrimGpuCacheHandler(aggressive => surface.TrimImageCache(context, aggressive));

        IRaviaBridge bridge = options.BridgeFactory is not null
            ? options.BridgeFactory(backend.BridgeHostContext)
            : RaviaBridgeServices.WithClipboard(new MacOsClipboard());
        using var bridgeDispose = bridge as IDisposable;

        scene.AttachBridge(bridge);
        scene.AttachPlatformServices(context, clipboard: null, imageManager);
        var renderer = new SurfaceFrameRenderer(context, surface);
        var controller = new FrameLoopController(scene, arena, renderer, initialMetrics);
        backend.SetImeTarget(controller);
        backend.SetAccessibilityTarget(controller);
        controller.SetDiscardImeHandler(backend.DiscardImeMarkedText);

        // `MacOsWindowBackend.NotifyResizeFromAppKit` already wraps `_onResize` in an autorelease pool.
        backend.SetInteractiveCallbacks(
            onResize: metrics => _ = controller.HandleResize(metrics),
            onKeyDown: (key, modifiers) =>
            {
                bool handled = controller.HandleKeyDown(key, modifiers);
                if (!handled && key == KeyCode.Escape && modifiers == KeyModifiers.None)
                {
                    backend.RequestClose();
                    return true;
                }

                return handled;
            },
            onTextInput: utf8 => _ = controller.HandleTextInput(utf8),
            onPointer: pointerEvent => _ = controller.HandlePointerEvent(in pointerEvent),
            onWindowResignKey: () => controller.HandleWindowResignKey());

        SynchronizationContext? previousSyncContext = SynchronizationContext.Current;
        var uiSyncContext = new RaviaUiSynchronizationContext(
            backend.TryPostMainThreadAction,
            () => backend.BridgeHostContext.IsMainThread,
            backend.BridgeHostContext.ShutdownToken);
        SynchronizationContext.SetSynchronizationContext(uiSyncContext);

        scene.AttachWakeup(backend.PostWakeup);
        try
        {
            _ = TryStepInteractiveFrame(backend, controller, out _);

            bool wasAnimating = controller.HasActiveAnimations;
            long lastAnimTicks = Stopwatch.GetTimestamp();

            while (!backend.ShouldClose)
            {
                backend.DrainMainThreadActions();
                if (backend.ShouldClose)
                {
                    break;
                }

                if (controller.HasActiveAnimations)
                {
                    long nowTicks = Stopwatch.GetTimestamp();
                    float dt = wasAnimating
                        ? (float)Stopwatch.GetElapsedTime(lastAnimTicks, nowTicks).TotalSeconds
                        : 1f / 120f;
                    lastAnimTicks = nowTicks;
                    wasAnimating = true;

                    _ = controller.TickAnimations(dt);

                    double frameElapsedMs = 0.0;
                    bool renderSkipped = false;
                    if (controller.IsDirty)
                    {
                        renderSkipped = !TryStepInteractiveFrame(backend, controller, out frameElapsedMs);
                    }

                    // Under hardware FifoVsync, StepIfDirty blocks to display refresh (~8.33/16.67 ms).
                    // If occluded/minimized and unthrottled (< 2 ms or skipped), sleep ~8 ms to prevent 100% CPU spin.
                    double? animWait = renderSkipped || frameElapsedMs < 2.0 ? 0.008 : 0.0;
                    backend.WaitAndPumpEvents(timeoutSeconds: animWait);
                }
                else
                {
                    wasAnimating = false;
                    if (controller.IsDirty)
                    {
                        // Coalesce any queued scroll/pointer events before presenting a pending dirty frame.
                        backend.WaitAndPumpEvents(timeoutSeconds: 0.0);
                        if (backend.ShouldClose)
                        {
                            break;
                        }

                        if (!TryStepInteractiveFrame(backend, controller, out _))
                        {
                            // Minimized/occluded drawable timeout: sleep briefly instead of spinning while IsDirty stays true.
                            backend.WaitAndPumpEvents(timeoutSeconds: 0.05);
                        }

                        continue;
                    }

                    backend.WaitAndPumpEvents(timeoutSeconds: null);
                    if (backend.ShouldClose)
                    {
                        break;
                    }

                    if (controller.HasActiveAnimations)
                    {
                        lastAnimTicks = Stopwatch.GetTimestamp();
                        wasAnimating = true;
                    }

                    if (controller.IsDirty)
                    {
                        if (!TryStepInteractiveFrame(backend, controller, out _))
                        {
                            backend.WaitAndPumpEvents(timeoutSeconds: 0.05);
                        }
                    }
                }
            }
        }
        finally
        {
            scene.DetachWakeup();
            backend.SetAccessibilityTarget(null);
            backend.SetImeTarget(null);
            scene.AttachBridge(null);
            SynchronizationContext.SetSynchronizationContext(previousSyncContext);
        }

        return 0;
    }

    [ExcludeFromCodeCoverage]
    private static bool TryStepInteractiveFrame(
        MacOsWindowBackend backend,
        FrameLoopController controller,
        out double elapsedMs)
    {
        long frameStart = Stopwatch.GetTimestamp();
        try
        {
            using (backend.EnterAutoreleasePool())
            {
                _ = controller.StepIfDirty();
            }

            elapsedMs = Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds;
            return true;
        }
        catch (RaviaNativeException ex) when (ex.Status == RaviaStatus.RenderFailed)
        {
            elapsedMs = Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds;
            return false;
        }
    }

    [ExcludeFromCodeCoverage]
    private sealed class SurfaceFrameRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _context;
        private readonly RaviaGpuSurface _surface;

        public SurfaceFrameRenderer(RaviaGpuContext context, RaviaGpuSurface surface)
        {
            _context = context;
            _surface = surface;
        }

        public void Resize(uint physicalWidth, uint physicalHeight) =>
            _surface.Resize(physicalWidth, physicalHeight);

        public void SetTheme(in ThemePalette palette) => _surface.SetTheme(in palette);

        public RaviaRenderStats RenderFrame(FrameArena arena) => _surface.RenderFrame(_context, arena);

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _context.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached() => _surface.RedrawCached();

        public bool TryRedrawCached(out RaviaRenderStats stats) => _surface.TryRedrawCached(out stats);
    }

    [ExcludeFromCodeCoverage]
    private sealed class HeadlessFrameRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _context;
        private readonly RaviaHeadlessRenderer _headless;
        private ThemePalette _pendingPalette;
        private bool _hasPendingPalette;

        public HeadlessFrameRenderer(RaviaGpuContext context, RaviaHeadlessRenderer headless)
        {
            _context = context;
            _headless = headless;
        }

        public void Resize(uint physicalWidth, uint physicalHeight)
        {
            _ = physicalWidth;
            _ = physicalHeight;
        }

        public void SetTheme(in ThemePalette palette)
        {
            _pendingPalette = palette;
            _hasPendingPalette = true;
        }

        public RaviaRenderStats RenderFrame(FrameArena arena)
        {
            if (_hasPendingPalette)
            {
                _hasPendingPalette = false;
                return _headless.RenderFrame(_context, arena, in _pendingPalette);
            }

            return _headless.RenderFrame(_context, arena);
        }

        public bool ComputeLayoutOnly(FrameArena arena)
        {
            _context.ComputeLayout(arena);
            return true;
        }

        public RaviaRenderStats RedrawCached()
        {
            _hasPendingPalette = false;
            return _headless.SetThemeAndRedraw(in _pendingPalette);
        }

        public bool TryRedrawCached(out RaviaRenderStats stats)
        {
            _hasPendingPalette = false;
            return _headless.TrySetThemeAndRedraw(in _pendingPalette, out stats);
        }
    }
}
