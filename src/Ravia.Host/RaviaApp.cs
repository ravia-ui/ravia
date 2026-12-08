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
        if (options.FocusRingMode.HasValue)
        {
            scene.ConfigureFocusRingMode(options.FocusRingMode.Value);
        }

        if (options.SmokeCheckMode)
        {
            return RunSmokeCheck(options, scene, appConfig: null);
        }

        return RunInteractive(options, scene, appConfig: null);
    }

    /// <summary>
    /// Pre-warms the OS GPU shader binary cache (e.g., macOS <c>MTLCompilerService</c> on freshly
    /// linked Mach-O binaries) without opening a window, exiting immediately.
    /// </summary>
    /// <returns><c>0</c> on success.</returns>
    [ExcludeFromCodeCoverage]
    public static int WarmupShaderCache() => WarmupShaderCache(scene: null);

    /// <summary>
    /// Pre-warms the OS GPU shader binary cache for Ravia's built-in shaders and—when
    /// <paramref name="scene"/> is supplied—any custom <see cref="IGpuViewport"/> WGSL pipelines
    /// mounted by the scene, without opening a window.
    /// </summary>
    /// <returns><c>0</c> on success.</returns>
    [ExcludeFromCodeCoverage]
    public static int WarmupShaderCache(IRaviaScene? scene)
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

    [ExcludeFromCodeCoverage]
    private static int RunInteractive(WindowOptions options, IRaviaScene scene, RaviaAppConfiguration? appConfig)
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
        surface.SetViewportBudget(options.MaxViewportBytes);
        surface.SetVideoBudget(options.MaxVideoBytes);
        using var viewportManager = new GpuViewportManager(surface);

        ulong stagingCap = appConfig is { MaxExternalTextureStagingBytes: > 0 }
            ? appConfig.MaxExternalTextureStagingBytes
            : ExternalTextureHost.DefaultDesktopStagingBytes;
        using var externalTextures = new ExternalTextureHost(backend.TryPostMainThreadAction, stagingCap);
        backend.AttachExternalTextureHost(externalTextures);

        var pluginDisposables = new List<IDisposable>();
        IRaviaBridge? bridge = null;
        Func<IImageFetcher>? imageFetcherFactory = options.ImageFetcherFactory;
        Func<IVideoPlayerFactory>? videoPlayerFactory = options.VideoPlayerFactory;
        INativeHostBackend? nativeHostBackend = backend.NativeHostBackend;

        bool startupCompleted = false;
        try
        {
            if (appConfig is not null)
            {
                var bridgeServices = new RaviaBridgeServices();
                bridge = bridgeServices;
                bridgeServices.RegisterOrUpdateDefault<IClipboard>(static () => new MacOsClipboard());
                RaviaPluginContext pluginContext = appConfig.ApplyToHost(
                    backend.BridgeHostContext,
                    bridgeServices,
                    externalTextures,
                    pluginDisposables);
                imageFetcherFactory = pluginContext.ImageFetcherFactory;
                videoPlayerFactory = pluginContext.VideoPlayerFactory;
                if (pluginContext.NativeHostBackend is not null)
                {
                    nativeHostBackend = pluginContext.NativeHostBackend;
                }
            }
            else if (options.BridgeFactory is not null)
            {
                bridge = options.BridgeFactory(backend.BridgeHostContext);
                if (bridge is RaviaBridgeServices rbs)
                {
                    rbs.RegisterOrUpdateDefault<IExternalTextureHost>(externalTextures, ownsLifetime: false);
                }
            }
            else
            {
                RaviaBridgeServices fallbackBridge = RaviaBridgeServices.WithClipboard(new MacOsClipboard());
                fallbackBridge.RegisterOrUpdateDefault<IExternalTextureHost>(externalTextures, ownsLifetime: false);
                bridge = fallbackBridge;
            }

            IVideoPlayerFactory? videoFactory = videoPlayerFactory?.Invoke();
            using var videoManager = new VideoManager(surface, videoFactory);
            using var nativeHostManager = new NativeHostManager(nativeHostBackend);
            using var imageManager = new ImageCacheManager(
                context,
                remoteFetcherFactory: imageFetcherFactory);
            imageManager.SetTrimGpuCacheHandler(aggressive => surface.TrimImageCache(context, aggressive));

            scene.AttachBridge(bridge);
            scene.AttachPlatformServices(context, clipboard: null, imageManager);
            scene.AttachViewportManager(viewportManager);
            scene.AttachVideoManager(videoManager);
            scene.AttachNativeHostManager(nativeHostManager);
            ComponentSceneFactory.MountDeferredRootIfPending(scene);
            var renderer = new SurfaceFrameRenderer(context, surface);
            var controller = new FrameLoopController(scene, arena, renderer, initialMetrics);
            AccessibilityPreferences initialPrefs = backend.CurrentAccessibilityPreferences;
            _ = controller.UpdateAccessibilityPreferences(in initialPrefs, renderIfDirty: false);
            backend.SetImeTarget(controller);
            backend.SetAccessibilityTarget(controller);
            controller.SetDiscardImeHandler(backend.DiscardImeMarkedText);
            startupCompleted = true;

            return RunInteractiveLoop(options, scene, arena, backend, surface, controller, bridge, pluginDisposables);
        }
        finally
        {
            if (!startupCompleted)
            {
                scene.UnmountScene();
                scene.DetachWakeup();
                backend.SetAccessibilityTarget(null);
                backend.SetImeTarget(null);
                scene.AttachNativeHostManager(null);
                scene.AttachVideoManager(null);
                scene.AttachViewportManager(null);
                scene.AttachBridge(null);
                DisposePluginsReverse(pluginDisposables);
                (bridge as IDisposable)?.Dispose();
                backend.AttachExternalTextureHost(null);
            }
        }
    }

    [ExcludeFromCodeCoverage]
    private static int RunInteractiveLoop(
        WindowOptions options,
        IRaviaScene scene,
        FrameArena arena,
        MacOsWindowBackend backend,
        RaviaGpuSurface surface,
        FrameLoopController controller,
        IRaviaBridge? bridge,
        List<IDisposable> pluginDisposables)
    {
        // `MacOsWindowBackend.NotifyResizeFromAppKit` already wraps `_onResize` in an autorelease pool.
        // Advance any active non-FLIP animations during macOS modal live-resize tracking so animations
        // never stall while the user drags the window edge.
        long lastResizeAnimTicks = Stopwatch.GetTimestamp();
        backend.SetInteractiveCallbacks(
            onResize: metrics =>
            {
                long nowTicks = Stopwatch.GetTimestamp();
                if (controller.HasActiveAnimations)
                {
                    float dt = Math.Clamp((float)Stopwatch.GetElapsedTime(lastResizeAnimTicks, nowTicks).TotalSeconds, 0f, 0.05f);
                    _ = controller.TickAnimations(dt);
                    if (dt > 0f)
                    {
                        _ = controller.TickGestureTimers(dt);
                    }
                }

                lastResizeAnimTicks = nowTicks;
                _ = controller.HandleResize(metrics);
            },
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
        controller.SetCursorChangedHandler(backend.SetCursor);
        backend.SetAccessibilityPreferencesCallback(prefs => _ = controller.UpdateAccessibilityPreferences(in prefs));
        backend.SetExtendedInputCallbacks(
            onPinch: pinchEvent => _ = controller.HandlePinchEvent(in pinchEvent),
            onKeyUp: (key, modifiers) => _ = controller.HandleKeyUp(key, modifiers),
            onModifiersChanged: modifiers => _ = controller.HandleModifiersChanged(modifiers),
            onKeyDownWithRepeat: (key, modifiers, isRepeat) =>
            {
                bool handled = controller.HandleKeyDown(key, modifiers, isRepeat);
                if (!handled && !isRepeat && key == KeyCode.Escape && modifiers == KeyModifiers.None)
                {
                    backend.RequestClose();
                    return true;
                }

                return handled;
            },
            hasMatchingShortcut: (key, modifiers, isRepeat) => controller.HasMatchingShortcut(key, modifiers, isRepeat));

        SynchronizationContext? previousSyncContext = SynchronizationContext.Current;
        IRaviaDiagnosticsSession? diagnosticsSession = null;
        if (RaviaDiagnosticsRegistry.IsSupported)
        {
            diagnosticsSession = RaviaDiagnosticsRegistry.TryAttach(
                controller,
                new MacOsDiagnosticsDispatcher(backend),
                new RaviaDiagnosticsHostOptions(options.Title, options.DiagnosticsPort, options.DiagnosticsAuthToken));
        }

        var uiSyncContext = new RaviaUiSynchronizationContext(
            backend.TryPostMainThreadAction,
            () => backend.BridgeHostContext.IsMainThread,
            backend.BridgeHostContext.ShutdownToken,
            diagnosticsSession is null ? null : diagnosticsSession.RecordRuntimeError);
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
                    _ = controller.TickGestureTimers(dt);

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

                    float gestureDelay = controller.NextGestureTimerDelaySeconds;
                    long waitStartTicks = Stopwatch.GetTimestamp();
                    backend.WaitAndPumpEvents(timeoutSeconds: gestureDelay >= 0f ? gestureDelay : null);
                    if (backend.ShouldClose)
                    {
                        break;
                    }

                    if (gestureDelay >= 0f)
                    {
                        float waitedSec = (float)Stopwatch.GetElapsedTime(waitStartTicks).TotalSeconds;
                        _ = controller.TickGestureTimers(waitedSec);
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
            controller.ReleaseDiagnosticsResources();
            scene.UnmountScene();
            scene.DetachWakeup();
            backend.SetAccessibilityPreferencesCallback(null);
            backend.SetAccessibilityTarget(null);
            backend.SetImeTarget(null);
            scene.AttachNativeHostManager(null);
            scene.AttachVideoManager(null);
            scene.AttachViewportManager(null);
            scene.AttachBridge(null);
            SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            DisposePluginsReverse(pluginDisposables);
            (bridge as IDisposable)?.Dispose();
            backend.AttachExternalTextureHost(null);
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

    internal sealed class SurfaceFrameRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _context;
        private readonly IRaviaSurfaceRenderTarget _surface;
        private ThemePalette _activePalette;
        private bool _hasPalette;

        public SurfaceFrameRenderer(RaviaGpuContext context, IRaviaSurfaceRenderTarget surface)
        {
            _context = context;
            _surface = surface;
        }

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

    [ExcludeFromCodeCoverage]
    private sealed class MacOsDiagnosticsDispatcher(MacOsWindowBackend backend) : IDiagnosticsHostDispatcher
    {
        public bool IsLiveClockHost => true;
        public bool IsUiThread => backend.BridgeHostContext.IsMainThread;
        public bool CanResizeWindow => true;

        public bool TryPost(Action callback) =>
            backend.TryPostMainThreadAction(() =>
            {
                callback();
                backend.PostWakeup();
            });

        public void ResizeWindow(float logicalWidth, float logicalHeight) =>
            backend.SetContentSize(logicalWidth, logicalHeight);
    }

    internal sealed class HeadlessFrameRenderer : IFrameRenderer
    {
        private readonly RaviaGpuContext _context;
        private readonly RaviaHeadlessRenderer _headless;
        private readonly byte[]? _readbackBuffer;
        private ThemePalette _activePalette;
        private bool _hasPalette;

        public HeadlessFrameRenderer(RaviaGpuContext context, RaviaHeadlessRenderer headless, byte[]? readbackBuffer = null)
        {
            _context = context;
            _headless = headless;
            _readbackBuffer = readbackBuffer;
        }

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
