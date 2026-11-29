using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using Ravia.Gpu;
using Ravia.Host.Diagnostics;
using Ravia.Host.MacOS;

namespace Ravia.Host;

/// <summary>
/// Application host entrypoint coordinating native window creation, demand-driven 0% idle CPU
/// event pumping, and the deterministic <c>--smoke-check</c> telemetry gate.
/// </summary>
public static class RaviaApp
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
            Console.Error.WriteLine("Interactive M0 window host currently supports macOS arm64; use --smoke-check on headless platforms.");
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

        scene.AttachPlatformServices(context, OperatingSystem.IsMacOS() ? new MacOsClipboard() : null, imageManager);
        var renderer = new SurfaceFrameRenderer(context, surface);
        var controller = new FrameLoopController(scene, arena, renderer, initialMetrics);
        backend.SetImeTarget(controller);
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

        scene.AttachWakeup(backend.PostWakeup);
        try
        {
            _ = TryStepInteractiveFrame(backend, controller, out _);

            bool wasAnimating = controller.HasActiveAnimations;
            long lastAnimTicks = Stopwatch.GetTimestamp();

            while (!backend.ShouldClose)
            {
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
    private static int RunSmokeCheck(WindowOptions options, IRaviaScene scene)
    {
        bool hasGui = IsSupportedMacOsHost() && MacOsWindowBackend.IsGuiSessionAvailable();
        return hasGui
            ? RunGuiSmokeCheck(options, scene)
            : RunHeadlessSmokeCheck(options, scene);
    }

    [ExcludeFromCodeCoverage]
    private static int RunGuiSmokeCheck(WindowOptions options, IRaviaScene scene)
    {
        // Stage 1: Live Retina CAMetalLayer init & first presented frame (FifoVsync, zero reconfigure).
        long appKitStartTicks = Stopwatch.GetTimestamp();
        using var arena = new FrameArena();
        using var backend = new MacOsWindowBackend(options);
        double appKitIpcMs = Stopwatch.GetElapsedTime(appKitStartTicks).TotalMilliseconds;

        long engineStartTicks = Stopwatch.GetTimestamp();
        using var context = new RaviaGpuContext();
        ViewportMetrics metrics = backend.CurrentMetrics;
        var surfaceDesc = new RaviaSurfaceDesc
        {
            NativeHandlePrimary = backend.NativeSurfaceHandle,
            NativeHandleSecondary = 0,
            Kind = backend.SurfaceKind,
            PresentMode = RaviaPresentMode.FifoVsync,
            PhysicalWidth = metrics.PhysicalWidth,
            PhysicalHeight = metrics.PhysicalHeight,
            DpiScale = metrics.DpiScale,
            Reserved = 0,
        };

        RaviaGpuSurface surface;
        using (backend.EnterAutoreleasePool())
        {
            surface = new RaviaGpuSurface(in surfaceDesc);
        }

        using var surfaceScope = surface;
        surface.SetImageCacheBudget(options.MaxImageCacheBytes);
        double gpuSwapchainMs = Stopwatch.GetElapsedTime(engineStartTicks).TotalMilliseconds;

        using var imageManager = new ImageCacheManager(
            context,
            remoteFetcherFactory: options.ImageFetcherFactory);
        imageManager.SetTrimGpuCacheHandler(aggressive => surface.TrimImageCache(context, aggressive));

        var renderer = new SurfaceFrameRenderer(context, surface);
        scene.AttachPlatformServices(context, new InMemoryClipboard(), imageManager);
        scene.AttachWakeup(backend.PostWakeup);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        FrameStepResult firstStep;
        using (backend.EnterAutoreleasePool())
        {
            firstStep = controller.StepIfDirty();
        }

        double engineFirstFrameMs = Stopwatch.GetElapsedTime(engineStartTicks).TotalMilliseconds;

        SmokeCheckOptions? customSmoke = options.SmokeCheckOptions;
        if (customSmoke is { AwaitInitialImages: true })
        {
            long imgWaitStart = Stopwatch.GetTimestamp();
            while ((scene.PendingImageDecodeCount > 0 || controller.IsDirty) &&
                   Stopwatch.GetElapsedTime(imgWaitStart).TotalMilliseconds < 5000.0 &&
                   !backend.ShouldClose)
            {
                backend.WaitAndPumpEvents(0.01);
                if (controller.IsDirty)
                {
                    using (backend.EnterAutoreleasePool())
                    {
                        firstStep = controller.StepIfDirty();
                    }
                }
            }
        }

        // Stage 2: Live idle window (1200 ms >= 500 ms, allowing Metal's 1 s transient staging purge
        // timer to settle) verifying 0.0% idle CPU and < 35 MiB steady-state resident footprint.
        int framesBeforeIdle = controller.TotalPresentedFrames;
        long idleStart = Stopwatch.GetTimestamp();
        while (Stopwatch.GetElapsedTime(idleStart).TotalMilliseconds < GuiIdleObserveMs && !backend.ShouldClose)
        {
            backend.WaitAndPumpEvents(0.05);
            if (controller.IsDirty)
            {
                using (backend.EnterAutoreleasePool())
                {
                    _ = controller.StepIfDirty();
                }
            }
        }

        int idleFrames = controller.TotalPresentedFrames - framesBeforeIdle;
        if (backend.ShouldClose)
        {
            return 1;
        }

        ulong idleFootprintBytes = ProcessMetrics.GetPhysicalFootprintBytes();
        double idleFootprintMiB = idleFootprintBytes / (1024.0 * 1024.0);

        // Stage 3: Live window O(1) theme swap (zero relayout) & active double-buffered Retina footprint.
        int fullBeforeSwap = controller.FullRenderCount;
        int cachedBeforeSwap = controller.CachedRedrawCount;
        controller.HandleKeyDown(KeyCode.T);
        FrameStepResult swapStep;
        using (backend.EnterAutoreleasePool())
        {
            swapStep = controller.StepIfDirty();
        }
        bool themeSwapOk =
            swapStep.Kind == FrameStepKind.CachedThemeRedraw &&
            controller.FullRenderCount == fullBeforeSwap &&
            controller.CachedRedrawCount == cachedBeforeSwap + 1;

        ulong activeFootprintBytes = ProcessMetrics.GetPhysicalFootprintBytes();
        double activeFootprintMiB = activeFootprintBytes / (1024.0 * 1024.0);

        // Stage 4a: Live CAMetalLayer swapchain drawable cycling & PresentMode::Immediate gate (Fork 2A / Row 8),
        // cycling 8 live frames (4x the 2-drawable pool) inside autorelease pools with 0 B GC allocation.
        using (backend.EnterAutoreleasePool())
        {
            surface.SetPresentMode(RaviaPresentMode.Immediate);
        }

        int presentedBeforeCycle = controller.TotalPresentedFrames;
        long liveGcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < LiveSwapchainCycleCount; i++)
        {
            using (backend.EnterAutoreleasePool())
            {
                controller.MarkDirty();
                _ = controller.StepIfDirty();
            }
        }

        long liveGcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - liveGcBefore;
        int liveCycledFrames = controller.TotalPresentedFrames - presentedBeforeCycle;

        // Stage 4b: Unthrottled 120-frame Retina GPU throughput (< 8.33 ms) & 0-byte GC gate on the same
        // RaviaGpuContext at full physical Retina resolution (bypassing WindowServer's 16.67 ms 60 Hz cap).
        using var retinaBench = new RaviaHeadlessRenderer(metrics.PhysicalWidth, metrics.PhysicalHeight);
        retinaBench.SetImageCacheBudget(options.MaxImageCacheBytes);
        var benchRenderer = new HeadlessFrameRenderer(context, retinaBench);
        var benchController = new FrameLoopController(scene, arena, benchRenderer, metrics);

        if (customSmoke is { AwaitInitialImages: true })
        {
            // Prime renderer-switch eviction + re-decode on `retinaBench` so zero background decodes
            // race into the 120-frame 0-byte GC benchmark window.
            for (int p = 0; p < 2; p++)
            {
                benchController.MarkDirty();
                _ = benchController.StepIfDirty();
            }

            long benchImgWait = Stopwatch.GetTimestamp();
            while ((scene.PendingImageDecodeCount > 0 || benchController.IsDirty) &&
                   Stopwatch.GetElapsedTime(benchImgWait).TotalMilliseconds < 5000.0)
            {
                Thread.Sleep(5);
                if (benchController.IsDirty)
                {
                    _ = benchController.StepIfDirty();
                }
            }
        }

        for (int i = 0; i < WarmupFrameCount; i++)
        {
            benchController.MarkDirty();
            _ = benchController.StepIfDirty();
        }

        double[] frameMs = new double[BenchmarkFrameCount];
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < BenchmarkFrameCount; i++)
        {
            long fStart = Stopwatch.GetTimestamp();
            benchController.MarkDirty();
            _ = benchController.StepIfDirty();
            frameMs[i] = Stopwatch.GetElapsedTime(fStart).TotalMilliseconds;
        }

        long gcDeltaBytes = (GC.GetAllocatedBytesForCurrentThread() - gcBefore) + liveGcDeltaBytes;

        Array.Sort(frameMs);
        double sum = 0.0;
        for (int i = 0; i < frameMs.Length; i++)
        {
            sum += frameMs[i];
        }

        double meanMs = sum / frameMs.Length;
        double p95Ms = frameMs[(int)(frameMs.Length * 0.95)];

        uint maxDrawCalls = customSmoke?.MaxExpectedDrawCalls ?? 1u;
        double maxIdleMiB = customSmoke?.MaxIdleFootprintMiB ?? MaxIdleFootprintMiB;
        double maxActiveMiB = customSmoke?.MaxActiveFootprintMiB ?? MaxActiveRetinaFootprintMiB;
        RaviaImageCacheStats imgStatsBeforeTrim = surface.GetImageCacheStats();
        bool trimOk = true;
        if (customSmoke is { VerifyAggressiveImageTrim: true })
        {
            surface.TrimImageCache(context, aggressive: true);
            RaviaImageCacheStats imgStatsAfterTrim = surface.GetImageCacheStats();
            trimOk = imgStatsAfterTrim.ResidentBytes == 0;
        }

        scene.DetachWakeup();

        Console.WriteLine("[Ravia M0 SmokeCheck] Mode=MetalWindow");
        Console.WriteLine($"  OS AppKit IPC:         {appKitIpcMs:F2} ms (informational)");
        Console.WriteLine($"  GPU Swapchain Init:    {gpuSwapchainMs:F2} ms (gate < {MaxSwapchainInitMs:F2} ms)");
        Console.WriteLine($"  Engine First Frame:    {engineFirstFrameMs:F2} ms (draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount}, gate < {MaxFirstFrameMs:F2} ms)");
        Console.WriteLine($"  Live Idle Frames:      {idleFrames} over {GuiIdleObserveMs:F0} ms (gate == 0)");
        Console.WriteLine($"  Idle phys_footprint:   {idleFootprintMiB:F2} MiB ({idleFootprintBytes} B, gate < {maxIdleMiB:F0} MiB)");
        Console.WriteLine($"  O(1) ThemeSwap:        {(themeSwapOk ? "PASS" : "FAIL")} (active Retina phys_footprint={activeFootprintMiB:F2} MiB, gate < {maxActiveMiB:F0} MiB)");
        if (customSmoke.HasValue)
        {
            Console.WriteLine($"  GPU Image Cache:       {imgStatsBeforeTrim.ResidentBytes} B / {imgStatsBeforeTrim.BudgetBytes} B (atlas={imgStatsBeforeTrim.AtlasImageCount}, standalone={imgStatsBeforeTrim.StandaloneImageCount}, trim={(trimOk ? "PASS" : "FAIL")})");
        }
        Console.WriteLine($"  Live Drawable Cycle:   {liveCycledFrames}/{LiveSwapchainCycleCount} frames (Immediate, GC={liveGcDeltaBytes} B)");
        Console.WriteLine($"  120 Retina Frames:     mean={meanMs:F3} ms, p95={p95Ms:F3} ms at {metrics.PhysicalWidth}x{metrics.PhysicalHeight} (gate < {MaxWarmFrameMs:F2} ms)");
        Console.WriteLine($"  GC Bytes/120f:         {gcDeltaBytes} B (gate == 0 B)");

        bool passed = true;
        if (liveCycledFrames != LiveSwapchainCycleCount)
        {
            Console.Error.WriteLine($"FAIL: expected {LiveSwapchainCycleCount} live swapchain frames, observed {liveCycledFrames}");
            passed = false;
        }
        if (gpuSwapchainMs >= MaxSwapchainInitMs)
        {
            Console.Error.WriteLine($"FAIL: GPU swapchain init {gpuSwapchainMs:F2} ms >= {MaxSwapchainInitMs:F2} ms");
            passed = false;
        }

        if (engineFirstFrameMs >= MaxFirstFrameMs)
        {
            Console.Error.WriteLine($"FAIL: engine first frame {engineFirstFrameMs:F2} ms >= {MaxFirstFrameMs:F2} ms");
            passed = false;
        }

        if (firstStep.Stats.DrawCalls == 0 || firstStep.Stats.DrawCalls > maxDrawCalls)
        {
            Console.Error.WriteLine($"FAIL: expected 1..{maxDrawCalls} draw calls, observed {firstStep.Stats.DrawCalls}");
            passed = false;
        }

        if (idleFrames != 0)
        {
            Console.Error.WriteLine($"FAIL: observed {idleFrames} spurious idle frames over {GuiIdleObserveMs:F0} ms");
            passed = false;
        }

        if (idleFootprintBytes == 0 || idleFootprintMiB >= maxIdleMiB)
        {
            Console.Error.WriteLine($"FAIL: live idle phys_footprint {idleFootprintMiB:F2} MiB >= {maxIdleMiB:F0} MiB (or unavailable)");
            passed = false;
        }

        if (!themeSwapOk)
        {
            Console.Error.WriteLine("FAIL: O(1) theme swap did not take cached redraw path");
            passed = false;
        }

        if (activeFootprintBytes == 0 || activeFootprintMiB >= maxActiveMiB)
        {
            Console.Error.WriteLine($"FAIL: active double-buffered Retina phys_footprint {activeFootprintMiB:F2} MiB >= {maxActiveMiB:F0} MiB");
            passed = false;
        }

        if (imgStatsBeforeTrim.ResidentBytes > options.MaxImageCacheBytes)
        {
            Console.Error.WriteLine($"FAIL: GPU image cache resident {imgStatsBeforeTrim.ResidentBytes} B > budget {options.MaxImageCacheBytes} B");
            passed = false;
        }

        if (!trimOk)
        {
            Console.Error.WriteLine("FAIL: aggressive image cache trim did not release resident GPU bytes to 0");
            passed = false;
        }

        if (meanMs >= MaxWarmFrameMs || p95Ms >= MaxWarmFrameMs)
        {
            Console.Error.WriteLine($"FAIL: Retina frame latency mean={meanMs:F3} ms / p95={p95Ms:F3} ms >= {MaxWarmFrameMs:F2} ms");
            passed = false;
        }

        if (gcDeltaBytes != 0)
        {
            Console.Error.WriteLine($"FAIL: GC heap allocated {gcDeltaBytes} bytes during 120 warm frames");
            passed = false;
        }

        return passed ? 0 : 1;
    }

    [ExcludeFromCodeCoverage]
    private static int RunHeadlessSmokeCheck(WindowOptions options, IRaviaScene scene)
    {
        long startTicks = Stopwatch.GetTimestamp();
        ViewportMetrics metrics = ViewportMetrics.FromLogical(options.LogicalWidth, options.LogicalHeight, 1f);
        using var arena = new FrameArena();
        using var context = new RaviaGpuContext();
        using var headless = new RaviaHeadlessRenderer(metrics.PhysicalWidth, metrics.PhysicalHeight);
        headless.SetImageCacheBudget(options.MaxImageCacheBytes);
        double initMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

        using var imageManager = new ImageCacheManager(
            context,
            remoteFetcherFactory: options.ImageFetcherFactory);
        imageManager.SetTrimGpuCacheHandler(aggressive => headless.TrimImageCache(context, aggressive));

        var renderer = new HeadlessFrameRenderer(context, headless);
        scene.AttachPlatformServices(context, new InMemoryClipboard(), imageManager);
        var controller = new FrameLoopController(scene, arena, renderer, metrics);

        FrameStepResult firstStep = controller.StepIfDirty();
        double firstFrameMs = Stopwatch.GetElapsedTime(startTicks).TotalMilliseconds;

        SmokeCheckOptions? customSmoke = options.SmokeCheckOptions;
        if (customSmoke is { AwaitInitialImages: true })
        {
            long imgWaitStart = Stopwatch.GetTimestamp();
            while ((scene.PendingImageDecodeCount > 0 || controller.IsDirty) &&
                   Stopwatch.GetElapsedTime(imgWaitStart).TotalMilliseconds < 5000.0)
            {
                Thread.Sleep(10);
                if (controller.IsDirty)
                {
                    firstStep = controller.StepIfDirty();
                }
            }
        }

        for (int i = 0; i < WarmupFrameCount; i++)
        {
            controller.MarkDirty();
            _ = controller.StepIfDirty();
        }

        double[] frameMs = new double[BenchmarkFrameCount];
        long gcBefore = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < BenchmarkFrameCount; i++)
        {
            long fStart = Stopwatch.GetTimestamp();
            controller.MarkDirty();
            _ = controller.StepIfDirty();
            frameMs[i] = Stopwatch.GetElapsedTime(fStart).TotalMilliseconds;
        }

        long gcDeltaBytes = GC.GetAllocatedBytesForCurrentThread() - gcBefore;

        int fullBeforeSwap = controller.FullRenderCount;
        int cachedBeforeSwap = controller.CachedRedrawCount;
        controller.HandleKeyDown(KeyCode.T);
        FrameStepResult swapStep = controller.StepIfDirty();
        bool themeSwapOk =
            swapStep.Kind == FrameStepKind.CachedThemeRedraw &&
            controller.FullRenderCount == fullBeforeSwap &&
            controller.CachedRedrawCount == cachedBeforeSwap + 1;

        int framesBeforeIdle = controller.TotalPresentedFrames;
        for (int i = 0; i < 10; i++)
        {
            Thread.Sleep(50);
            _ = controller.StepIfDirty();
        }

        int idleFrames = controller.TotalPresentedFrames - framesBeforeIdle;

        Array.Sort(frameMs);
        double sum = 0.0;
        for (int i = 0; i < frameMs.Length; i++)
        {
            sum += frameMs[i];
        }

        double meanMs = sum / frameMs.Length;
        double p95Ms = frameMs[(int)(frameMs.Length * 0.95)];

        ulong footprintBytes = ProcessMetrics.GetPhysicalFootprintBytes();
        double footprintMiB = footprintBytes / (1024.0 * 1024.0);

        uint maxDrawCalls = customSmoke?.MaxExpectedDrawCalls ?? 1u;
        double maxIdleMiB = customSmoke?.MaxIdleFootprintMiB ?? MaxIdleFootprintMiB;
        RaviaImageCacheStats imgStatsBeforeTrim = headless.GetImageCacheStats();
        bool trimOk = true;
        if (customSmoke is { VerifyAggressiveImageTrim: true })
        {
            headless.TrimImageCache(context, aggressive: true);
            trimOk = headless.GetImageCacheStats().ResidentBytes == 0;
        }

        Console.WriteLine("[Ravia M0 SmokeCheck] Mode=HeadlessMetal");
        Console.WriteLine($"  GPU Init:              {initMs:F2} ms");
        Console.WriteLine($"  First Frame:           {firstFrameMs:F2} ms (draw_calls={firstStep.Stats.DrawCalls}, instances={firstStep.Stats.InstanceCount}, glyphs={firstStep.Stats.GlyphCount})");
        Console.WriteLine($"  120 Warm Frames:       mean={meanMs:F3} ms, p95={p95Ms:F3} ms (gate < {MaxWarmFrameMs:F2} ms)");
        Console.WriteLine($"  GC Bytes/120f:         {gcDeltaBytes} B (gate == 0 B)");
        Console.WriteLine($"  O(1) ThemeSwap:        {(themeSwapOk ? "PASS" : "FAIL")}");
        Console.WriteLine($"  Idle Frames:           {idleFrames} over 500 ms (gate == 0)");
        Console.WriteLine($"  phys_footprint:        {footprintMiB:F2} MiB ({footprintBytes} B, gate < {maxIdleMiB:F0} MiB)");

        bool passed = true;
        if (firstStep.Stats.DrawCalls == 0 || firstStep.Stats.DrawCalls > maxDrawCalls)
        {
            Console.Error.WriteLine($"FAIL: expected 1..{maxDrawCalls} draw calls, observed {firstStep.Stats.DrawCalls}");
            passed = false;
        }

        if (meanMs >= MaxWarmFrameMs || p95Ms >= MaxWarmFrameMs)
        {
            Console.Error.WriteLine($"FAIL: frame latency mean={meanMs:F3} ms / p95={p95Ms:F3} ms >= {MaxWarmFrameMs:F2} ms");
            passed = false;
        }

        if (gcDeltaBytes != 0)
        {
            Console.Error.WriteLine($"FAIL: GC heap allocated {gcDeltaBytes} bytes during 120 warm frames");
            passed = false;
        }

        if (!themeSwapOk)
        {
            Console.Error.WriteLine("FAIL: O(1) theme swap did not take cached redraw path");
            passed = false;
        }

        if (idleFrames != 0)
        {
            Console.Error.WriteLine($"FAIL: observed {idleFrames} spurious idle frames over 500 ms");
            passed = false;
        }

        if (footprintBytes == 0 || footprintMiB >= maxIdleMiB)
        {
            Console.Error.WriteLine($"FAIL: phys_footprint {footprintMiB:F2} MiB >= {maxIdleMiB:F0} MiB (or unavailable)");
            passed = false;
        }

        if (imgStatsBeforeTrim.ResidentBytes > options.MaxImageCacheBytes || !trimOk)
        {
            Console.Error.WriteLine($"FAIL: GPU image cache budget/trim check failed (resident={imgStatsBeforeTrim.ResidentBytes}, trimOk={trimOk})");
            passed = false;
        }

        return passed ? 0 : 1;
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
